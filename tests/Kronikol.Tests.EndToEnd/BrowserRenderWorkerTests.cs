using System.Text.Json;
using Kronikol.Reports;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// Browser rendering off the main thread (BROWSER_RENDER_WORKER_PLAN.md): the engine runs in Web
/// Workers, the page stays interactive, fragments render in parallel and identical fragments come from
/// a cache. These tests measure the large-report fixture (see <see cref="LargeReportFixture"/>) and
/// pin the behaviour the design guarantees. Structural/relative assertions must hold on every run;
/// the absolute time budgets are capability checks whose enforcement scales with the machine's
/// measured contention (a probe worker spins a fixed reference loop throughout the run — see
/// <see cref="ContentionScale"/>), with retries on top for contention spikes. All numbers are
/// written to the test output for the record.
/// </summary>
[Collection(PlaywrightCollections.Diagrams)]
public class BrowserRenderWorkerTests : PlaywrightTestBase
{
    private readonly ITestOutputHelper _output;

    public BrowserRenderWorkerTests(PlaywrightFixture fixture, ITestOutputHelper output) : base(fixture)
    {
        _output = output;
    }

    /// <summary>
    /// Installed before any page script: stamps when <c>body.plantuml-ready</c> appears and records every
    /// main-thread long task (PerformanceObserver 'longtask', ≥ 50 ms by definition).
    /// </summary>
    internal const string BenchInitScript = """
        (function () {
            window.__bench = { readyAt: null, longTasks: [] };
            function markReady() {
                if (window.__bench.readyAt === null && document.body && document.body.classList.contains('plantuml-ready'))
                    window.__bench.readyAt = performance.now();
            }
            // The page adds plantuml-ready in a DOMContentLoaded listener on document; a window listener
            // runs in the bubble phase after every document listener, i.e. right after the class is added.
            window.addEventListener('DOMContentLoaded', markReady);
            var poll = setInterval(function () { markReady(); if (window.__bench.readyAt !== null) clearInterval(poll); }, 4);
            try {
                new PerformanceObserver(function (list) {
                    list.getEntries().forEach(function (e) { window.__bench.longTasks.push({ start: e.startTime, duration: e.duration }); });
                }).observe({ type: 'longtask', buffered: true });
            } catch (e) { }
            // Contention probe: a worker spins a fixed CPU loop every 250 ms for the whole run; its
            // durations tell the test how stretched CPU time actually was (see ContentionScale).
            window.__bench.probe = [];
            try {
                var probe = new Worker(URL.createObjectURL(new Blob([__PROBE__], { type: 'text/javascript' })));
                probe.onmessage = function (e) { window.__bench.probe.push(e.data); };
            } catch (e) { }
        })();
        """;

    /// <summary>The init script with the probe worker's source spliced in.</summary>
    internal static readonly string BenchInitWithProbe =
        BenchInitScript.Replace("__PROBE__", System.Text.Json.JsonSerializer.Serialize(ContentionScale.ProbeWorkerJs));

    /// <summary>Every diagram container and every fragment has finished (an svg, or the engine's failure text).</summary>
    internal const string AllRenderedJs = """
        () => {
            var els = document.querySelectorAll('.plantuml-browser');
            if (!els.length) return false;
            for (var i = 0; i < els.length; i++) {
                var el = els[i];
                if (el.dataset.rendered !== '1') return false;
                var frags = el.querySelectorAll('.puml-fragment');
                if (frags.length) {
                    for (var f = 0; f < frags.length; f++) {
                        if (frags[f].dataset.rendered !== '1') return false;
                        if (!frags[f].querySelector('svg') && !(frags[f].textContent || '').trim()) return false;
                    }
                } else if (!el.querySelector('svg') && !(el.textContent || '').trim()) return false;
            }
            return true;
        }
        """;

    private sealed record Metrics(double ReadyMs, double EngineReadyMs, double AllMs, double BlockedMs, double WorstTaskMs, int LongTasks,
        double ToggleMs, double ToggleBlockedMs, double ToggleWorstTaskMs, int ToggleRenders, int Fragments,
        string Mode, int Workers, int ExpectedWorkers, int MaxInFlight, int Renders, int CacheHits, double WorkerMs, double InjectMs,
        double EngineFetchMs, double PerRenderMs, double ArrowHeavyMs,
        double DeepQueryMs, int DeepVerified,
        double[] ProbeMs, double Stretch);

    private bool _benchInitInstalled;

    private async Task<Metrics> MeasureLargeReport(string fileName, int workers = Constants.TrackingDefaults.BrowserRenderWorkers,
        int diagrams = LargeReportFixture.DefaultDiagrams, int stepsPerDiagram = LargeReportFixture.DefaultStepsPerDiagram,
        int fragmentMaxHeight = Constants.TrackingDefaults.BrowserFragmentMaxHeight)
    {
        // Register the bench init script once per page — a second registration
        // would run twice on each navigation and double-count long tasks.
        if (!_benchInitInstalled)
        {
            await Page.AddInitScriptAsync(BenchInitWithProbe);
            _benchInitInstalled = true;
        }
        await Page.GotoReportAsync(LargeReportFixture.Generate(TempDir, OutputDir, fileName, diagrams, stepsPerDiagram,
            browserRenderWorkers: workers, browserFragmentMaxHeight: fragmentMaxHeight));
        await Page.WaitForFunctionAsync("() => window.__bench && window.__bench.readyAt !== null", null,
            new() { Timeout = 120000, PollingInterval = 200 });
        var readyAt = await Page.EvaluateAsync<double>("() => window.__bench.readyAt");

        await ExpandFirstScenarioWithDiagram();

        // Force every diagram (the IntersectionObserver only covers what is on screen) and time it.
        var t0 = await Page.EvaluateAsync<double>(
            "() => { var t = performance.now(); window._renderDiagramsInContainer(document.body); return t; }");
        await Page.WaitForFunctionAsync(AllRenderedJs, null, new() { Timeout = 300000, PollingInterval = 200 });
        var t1 = await Page.EvaluateAsync<double>("() => performance.now()");
        var (blocked, worst, count) = await LongTasksBetween(t0, t1);

        // Toggle: expand the first collapsed note of the diagram with the most fragments.
        var toggle = await Page.EvaluateAsync<JsonElement>("""
            () => {
                var best = null, bestFrags = -1;
                document.querySelectorAll('.plantuml-browser').forEach(function (el) {
                    var n = el.querySelectorAll('.puml-fragment').length;
                    if (n > bestFrags && el.querySelector('.note-toggle-icon')) { best = el; bestFrags = n; }
                });
                if (!best) return { ok: false, reason: 'no diagram with note toggles' };
                var icons = best.querySelectorAll('.note-toggle-icon');
                var icon = null;
                for (var i = 0; i < icons.length; i++) if (icons[i].getAttribute('data-note-btn') === 'plus') { icon = icons[i]; break; }
                if (!icon) icon = icons[0];
                var rect = icon.querySelector('rect');
                if (!rect) return { ok: false, reason: 'icon without rect' };
                var before = Array.prototype.slice.call(best.querySelectorAll('svg'));
                var stats = window.__kronikolRender || {};
                window.__toggle = { t0: 0, t1: null, rendersBefore: stats.renders || 0 };
                var mo = new MutationObserver(function () {
                    if (window.__toggle.t1 !== null) return;
                    if (best._noteRendering || window._plantumlRendering) return;
                    if (best.querySelector('.puml-fragment-new')) return;
                    var cur = Array.prototype.slice.call(best.querySelectorAll('svg'));
                    if (!cur.length) return;
                    for (var c = 0; c < cur.length; c++) if (before.indexOf(cur[c]) < 0) { window.__toggle.t1 = performance.now(); mo.disconnect(); return; }
                });
                mo.observe(best, { childList: true, subtree: true });
                window.__toggle.t0 = performance.now();
                rect.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true }));
                return { ok: true, fragments: bestFrags, id: best.id };
            }
            """);
        Assert.True(toggle.GetProperty("ok").GetBoolean(), toggle.ToString());
        await Page.WaitForFunctionAsync("() => window.__toggle && window.__toggle.t1 !== null", null,
            new() { Timeout = 120000, PollingInterval = 200 });
        var tt0 = await Page.EvaluateAsync<double>("() => window.__toggle.t0");
        var tt1 = await Page.EvaluateAsync<double>("() => window.__toggle.t1");
        var (tBlocked, tWorst, _) = await LongTasksBetween(tt0, tt1);
        var rendersBefore = await Page.EvaluateAsync<int>("() => window.__toggle.rendersBefore");
        var t = await Page.EvaluateAsync<JsonElement>("""
            () => {
                var r = window.__kronikolRender || {};
                return {
                    mode: r.mode || 'legacy', workers: r.workers || 0, renders: r.renders || 0, cacheHits: r.cacheHits || 0,
                    maxInFlight: r.maxInFlight || 0, workerMs: r.workerMs || 0, injectMs: r.injectMs || 0,
                    engineReadyAt: r.engineReadyAt || 0, engineFetchMs: r.engineFetchMs || 0,
                    expectedWorkers: Math.max(1, Math.min(r.workersRequested || 0, navigator.hardwareConcurrency || 2))
                };
            }
            """);

        // Deep search: COLD worst-case broad query (SEARCH_INDEX_PLAN §9.4 / measurement M2).
        // "order" hits every JSON body in the fixture, so this is index load + worker spawn +
        // decompress-all + normalize + verify over the whole corpus, first use.
        await Page.EvaluateAsync("() => { document.getElementById('searchbar').value = 'order'; run_search_scenarios(); }");
        await Page.WaitForFunctionAsync(
            "() => window.__kronikolSearch && window.__kronikolSearch.lastQuery !== null",
            null, new() { Timeout = 120000, PollingInterval = 200 });
        var deep = await Page.EvaluateAsync<JsonElement>("() => window.__kronikolSearch.lastQuery");
        await Page.EvaluateAsync("() => { document.getElementById('searchbar').value = ''; run_search_scenarios(); }");

        // Arrow-heavy: the fixture's notes make text measurement its cost, so an engine that got slower at
        // layout (the Teoz regressions of 1.2026.6 and 1.2026.7) would not show in it. The ladder's gen-200
        // shape, timed from the render call to the SVG's insertion: a warm-up, then the faster of two renders,
        // since a render can land on a worker the warm-up did not warm (measured 293 to 633 ms per stretch on
        // one render). The three differ by a comment, so none is a cache hit (plans/ENGINE_PIN_PLAN.md S4).
        var arrowHeavy = LargeReportFixture.BuildArrowHeavyDiagram(200);
        var arrowMs = await Page.EvaluateAsync<double[]>("""
            (sources) => new Promise(function (resolve, reject) {
                var times = [];
                // A promise that never settles hangs the whole test run (EvaluateAsync has no timeout).
                setTimeout(function () { reject(new Error('the arrow-heavy renders did not finish within 120 s')); }, 120000);
                function renderOne(i) {
                    if (i >= sources.length) { resolve(times); return; }
                    var el = document.createElement('div'); el.id = 'arrow-heavy-' + i; document.body.appendChild(el);
                    var t0 = 0;
                    new MutationObserver(function (m, mo) {
                        if (!el.querySelector('svg')) return;
                        mo.disconnect();
                        times.push(performance.now() - t0);
                        el.remove();
                        renderOne(i + 1);
                    }).observe(el, { childList: true, subtree: true });
                    t0 = performance.now();
                    window.plantuml.render(sources[i].split('\n'), el.id,
                        { onError: function (message) { reject(new Error('the arrow-heavy render failed: ' + message)); return true; } });
                }
                renderOne(0);
            })
            """, new[] { arrowHeavy.Replace("@startuml\n", "@startuml\n' warm-up\n"), arrowHeavy, arrowHeavy.Replace("@startuml\n", "@startuml\n' again\n") });

        var probeMs = await Page.EvaluateAsync<double[]>("() => window.__bench.probe || []");
        var m = new Metrics(readyAt, t.GetProperty("engineReadyAt").GetDouble(), t1 - t0, blocked, worst, count, tt1 - tt0, tBlocked, tWorst,
            t.GetProperty("renders").GetInt32() - rendersBefore, toggle.GetProperty("fragments").GetInt32(),
            t.GetProperty("mode").GetString()!, t.GetProperty("workers").GetInt32(), t.GetProperty("expectedWorkers").GetInt32(),
            t.GetProperty("maxInFlight").GetInt32(), t.GetProperty("renders").GetInt32(), t.GetProperty("cacheHits").GetInt32(),
            t.GetProperty("workerMs").GetDouble(), t.GetProperty("injectMs").GetDouble(), t.GetProperty("engineFetchMs").GetDouble(),
            t.GetProperty("workerMs").GetDouble() / Math.Max(1, t.GetProperty("renders").GetInt32()), arrowMs.Skip(1).Min(),
            deep.GetProperty("ms").GetDouble(), deep.GetProperty("verified").GetInt32(),
            probeMs, ContentionScale.Stretch(probeMs));
        _output.WriteLine("render-bench " + fileName + ": " + JsonSerializer.Serialize(m));
        File.AppendAllText(Path.Combine(OutputDir, "render-bench-results.txt"),
            $"{DateTime.UtcNow:O} {fileName} {JsonSerializer.Serialize(m)}{Environment.NewLine}");
        return m;
    }

    private async Task<(double Blocked, double Worst, int Count)> LongTasksBetween(double from, double to)
    {
        var r = await Page.EvaluateAsync<JsonElement>("""
            (w) => {
                var blocked = 0, worst = 0, n = 0;
                (window.__bench.longTasks || []).forEach(function (t) {
                    if (t.start + t.duration < w[0] || t.start > w[1]) return;
                    blocked += t.duration; n++; if (t.duration > worst) worst = t.duration;
                });
                return { blocked: blocked, worst: worst, n: n };
            }
            """, new[] { from, to });
        return (r.GetProperty("blocked").GetDouble(), r.GetProperty("worst").GetDouble(), r.GetProperty("n").GetInt32());
    }

    // ═══════════════════════════════════════════════════════════
    // Large report: interactive at once, parallel render, no freezes, fast toggles
    // ═══════════════════════════════════════════════════════════

    [Fact]
    public async Task Large_report_renders_off_the_main_thread_within_budget()
    {
        // Two kinds of guarantee, treated differently. The STRUCTURAL/RELATIVE ones (worker mode,
        // worker count, ready-never-waits-for-the-engine, parallel in-flight renders, toggle
        // re-renders only its own fragments) are load-independent and must hold on every attempt.
        // The ABSOLUTE budgets are capability checks that CPU contention inflates: raising them
        // chased the load and lost (2500→4500 ReadyMs then 7208 measured under a 51-project local
        // suite; 500 WorstTaskMs then 582 on a saturated 2-core CI runner), and retrying lost too
        // (510-667 WorstTaskMs on all 3 attempts of a fully saturated Remainder run, blocked 10-24 s
        // per attempt). So each attempt now measures its own contention - the init script's probe
        // worker spins a fixed reference loop throughout the run - and the budgets scale by exactly
        // how stretched CPU time actually was (ContentionScale: floor 1, cap 5). A real regression
        // stretches with the load too, so it breaches the scaled budget on a quiet and a saturated
        // machine alike; retries remain for contention spikes the median probe misses.
        const int attempts = 3;
        string budgetFailure = "";
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            var m = await MeasureLargeReport($"LargeRenderBench{(attempt == 1 ? "" : "-retry" + attempt)}.html");

            Assert.True(m.Mode == "worker", "expected worker mode, got " + m.Mode);
            Assert.Equal(m.ExpectedWorkers, m.Workers);
            Assert.True(m.ReadyMs < m.EngineReadyMs, $"plantuml-ready ({m.ReadyMs:F0} ms) must not wait for the engine ({m.EngineReadyMs:F0} ms)");
            // Phase 3: several fragments in flight at once (the first worker renders alone until its
            // first result; the rest of the fixture fans out over the remaining workers).
            Assert.True(m.MaxInFlight >= Math.Min(2, m.ExpectedWorkers), $"expected parallel renders, max in flight was {m.MaxInFlight}");
            // Phase 4: the toggle re-renders only what changed (prefetch + cache).
            Assert.True(m.ToggleRenders <= m.Fragments + 2, $"toggle re-rendered {m.ToggleRenders} fragments of {m.Fragments}");
            // Deep search verified matches on the heavy corpus (structural — the timing is budgeted below).
            Assert.True(m.DeepVerified >= 1, $"deep search verified {m.DeepVerified} matches on the large fixture");

            // Absolute budgets — isolated runs measure well under half of each of these. What stays
            // on the main thread is innerHTML injection of multi-MB SVGs and the post-render hooks.
            // Each budget is scaled by this attempt's measured contention stretch (1 when quiet).
            var stretch = m.Stretch;
            budgetFailure =
                m.ReadyMs >= 4500 * stretch ? $"page should be interactive long before the engine is loaded; plantuml-ready at {m.ReadyMs:F0} ms (budget 4500 x {stretch:F2})" :
                m.WorstTaskMs >= 500 * stretch ? $"worst main-thread long task during the full render was {m.WorstTaskMs:F0} ms (blocked {m.BlockedMs:F0} ms of {m.AllMs:F0} ms; budget 500 x {stretch:F2})" :
                m.AllMs >= 60000 * stretch ? $"full render of the fixture took {m.AllMs:F0} ms (budget 60000 x {stretch:F2})" :
                m.ToggleMs >= 5000 * stretch ? $"note toggle on the largest diagram took {m.ToggleMs:F0} ms (budget 5000 x {stretch:F2})" :
                m.ToggleWorstTaskMs >= 800 * stretch ? $"note toggle blocked the main thread for a {m.ToggleWorstTaskMs:F0} ms task (budget 800 x {stretch:F2})" :
                m.DeepQueryMs >= 2000 * stretch ? $"cold worst-case deep search took {m.DeepQueryMs:F0} ms (verified {m.DeepVerified}; budget 2000 x {stretch:F2})" :
                // Engine speed (plans/ENGINE_PIN_PLAN.md S4): the budgets above are page-responsiveness checks,
                // and none of them moved when an engine release got 4 to 8 times slower on arrow-heavy diagrams.
                m.PerRenderMs >= 600 * stretch ? $"a fragment render took {m.PerRenderMs:F0} ms on average in the workers ({m.Renders} renders; budget 600 x {stretch:F2})" :
                m.ArrowHeavyMs >= 1500 * stretch ? $"a warm render of the 200-step arrow-heavy diagram took {m.ArrowHeavyMs:F0} ms (budget 1500 x {stretch:F2})" :
                "";
            if (budgetFailure.Length == 0) return;
            _output.WriteLine($"attempt {attempt}/{attempts} breached a contention-scaled budget: {budgetFailure}");
        }
        Assert.Fail($"contention-scaled budgets breached on all {attempts} attempts — sustained even after scaling for measured load; last: {budgetFailure}");
    }

    [Fact]
    public async Task Bench_contention_probe_records_spin_durations()
    {
        // The scaled budgets are only as good as the probe: if it silently dies (worker or blob URL
        // refused), the budgets silently fall back to false-failing under load. Pin that the probe
        // produces positive samples on a real report page.
        await Page.AddInitScriptAsync(BenchInitWithProbe);
        await Page.GotoReportAsync(LargeReportFixture.Generate(TempDir, OutputDir, "ProbeCheck.html", diagrams: 2, stepsPerDiagram: 2));
        await Page.WaitForFunctionAsync("() => window.__bench && window.__bench.probe.length >= 3", null,
            new() { Timeout = 60000, PollingInterval = 200 });

        var samples = await Page.EvaluateAsync<double[]>("() => window.__bench.probe");
        Assert.All(samples, d => Assert.True(d > 0, $"probe sample {d} ms"));
        _output.WriteLine($"probe samples: [{string.Join(", ", samples.Select(d => d.ToString("F1")))}] -> stretch {ContentionScale.Stretch(samples):F2}");
    }

    [Fact(Explicit = true)]
    [Trait("Category", "Bench")]
    public async Task Bench_fragment_height_against_render_and_toggle_time()
    {
        // plans/ENGINE_PIN_PLAN.md S5. The wiki's "4,000 to 6,000 px renders about 20 % faster" came from the
        // 1.2026.6 engine on a real 20-diagram report that no longer exists. Re-measured on the pinned engine at
        // the default fixture (6 x 40) and at 20 x 80, the closest stand-in for that report; every time is divided
        // by the run's contention stretch. No default moves on these numbers (roadmap 12.1). Explicit, so it runs
        // only by name: dotnet test --filter "FullyQualifiedName~Bench_fragment_height" -- xUnit.Explicit=on
        foreach (var (diagrams, steps) in new[] { (LargeReportFixture.DefaultDiagrams, LargeReportFixture.DefaultStepsPerDiagram), (20, 80) })
        foreach (var height in new[] { 4000, 6000, 8000, 12000 })
        for (var run = 1; run <= 3; run++)
        {
            var m = await MeasureLargeReport($"FragmentBench-{diagrams}x{steps}-{height}-{run}.html",
                diagrams: diagrams, stepsPerDiagram: steps, fragmentMaxHeight: height);
            var seams = await Page.EvaluateAsync<int>("() => document.querySelectorAll('.puml-fragment').length");
            var line = $"fragment-bench {diagrams}x{steps} height={height} run={run} fragments={seams} " +
                       $"all={m.AllMs / m.Stretch:F0} toggle={m.ToggleMs / m.Stretch:F0} perRender={m.PerRenderMs / m.Stretch:F0} " +
                       $"toggleRenders={m.ToggleRenders} renders={m.Renders} stretch={m.Stretch:F2}";
            _output.WriteLine(line);
            File.AppendAllText(Path.Combine(OutputDir, "fragment-bench-results.txt"), $"{DateTime.UtcNow:O} {line}{Environment.NewLine}");
        }
    }

    [Fact]
    public async Task Zero_workers_option_renders_on_the_main_thread()
    {
        await Page.GotoReportAsync(LargeReportFixture.Generate(TempDir, OutputDir, "ZeroWorkers.html", diagrams: 2, stepsPerDiagram: 2, browserRenderWorkers: 0));
        await Page.WaitForFunctionAsync("() => document.body.classList.contains('plantuml-ready')", null, new() { Timeout = 60000, PollingInterval = 200 });
        await ExpandFirstScenarioWithDiagram();
        await WaitForDiagramSvg(60000);
        var r = await Page.EvaluateAsync<JsonElement>("() => window.__kronikolRender");
        Assert.Equal("main-thread", r.GetProperty("mode").GetString());
        Assert.Equal(0, r.GetProperty("workers").GetInt32());
        Assert.Contains("BrowserRenderWorkers = 0", r.GetProperty("fallbackReason").GetString());
        Assert.True(r.GetProperty("renders").GetInt32() >= 1);
    }

    // ═══════════════════════════════════════════════════════════
    // Phase 2: worker mode from file://, fallback, failure markup
    // ═══════════════════════════════════════════════════════════

    [Fact]
    public async Task Diagram_renders_in_a_worker_from_a_file_url()
    {
        var url = GenerateReport("WorkerFileUrl.html");
        Assert.StartsWith("file:", url);
        await Page.GotoReportAsync(url);
        await Page.WaitForFunctionAsync("() => document.body.classList.contains('plantuml-ready')", null, new() { Timeout = 60000, PollingInterval = 200 });
        await ExpandFirstScenarioWithDiagram();
        await WaitForDiagramSvg(60000);
        var r = await Page.EvaluateAsync<JsonElement>("() => window.__kronikolRender");
        Assert.Equal("worker", r.GetProperty("mode").GetString());
        Assert.True(r.GetProperty("workers").GetInt32() >= 1);
        Assert.True(r.GetProperty("renders").GetInt32() >= 1);
        Assert.True(r.GetProperty("engineFetchMs").GetDouble() > 0);
        // The engine never ran on the main thread: no <script src=…plantuml.js> was injected.
        var engineScripts = await Page.EvaluateAsync<int>("() => document.querySelectorAll('script[src*=\"plantuml.js\"]').length");
        Assert.Equal(0, engineScripts);
    }

    [Fact]
    public async Task Falls_back_to_the_main_thread_engine_when_workers_are_unavailable()
    {
        await Page.AddInitScriptAsync("window.Worker = undefined;");
        await Page.GotoReportAsync(GenerateReport("WorkerFallback.html"));
        await Page.WaitForFunctionAsync("() => document.body.classList.contains('plantuml-ready')", null, new() { Timeout = 60000, PollingInterval = 200 });
        await ExpandFirstScenarioWithDiagram();
        await WaitForDiagramSvg(90000);
        var r = await Page.EvaluateAsync<JsonElement>("() => window.__kronikolRender");
        Assert.Equal("main-thread", r.GetProperty("mode").GetString());
        Assert.Contains("Worker unavailable", r.GetProperty("fallbackReason").GetString());
        var engineScripts = await Page.EvaluateAsync<int>("() => document.querySelectorAll('script[src*=\"plantuml.js\"]').length");
        Assert.Equal(1, engineScripts);
        // The module tag carried the engine's known hash, and the browser checked it (plans/ENGINE_PIN_PLAN.md S2).
        Assert.Equal("verified", r.GetProperty("engineIntegrity").GetString());
        // And the post-render hooks still ran (notes are interactive on the fallback path too).
        await WaitForNoteElements();
    }

    // ═══════════════════════════════════════════════════════════
    // The known-hash check (plans/ENGINE_PIN_PLAN.md S2)
    // ═══════════════════════════════════════════════════════════

    internal const string WrongHash = "sha256-AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";

    /// <summary>
    /// Replaces one known hash in a written report's render script. The browser then sees what a proxy's rewrite
    /// of that file would show it: bytes that do not match. The script sits in the page as plain text, and no
    /// request is touched.
    /// </summary>
    internal static string WithWrongHash(string reportUrl, string rightHash)
    {
        var path = new Uri(reportUrl).LocalPath;
        ReportFileText.Edit(path, html =>
        {
            var quoted = $"'{rightHash}'";
            var at = html.IndexOf(quoted, StringComparison.Ordinal);
            Assert.True(at >= 0 && html.IndexOf(quoted, at + 1, StringComparison.Ordinal) < 0, "the render script should carry the hash exactly once");
            return html.Replace(quoted, $"'{WrongHash}'");
        });
        return reportUrl;
    }

    private async Task<string[]> RenderEveryDiagramAndReadIt()
    {
        await Page.WaitForFunctionAsync("() => document.body.classList.contains('plantuml-ready')", null, new() { Timeout = 60000, PollingInterval = 200 });
        await ExpandFirstScenarioWithDiagram();
        await Page.EvaluateAsync("() => window._renderDiagramsInContainer(document.body)");
        await Page.WaitForFunctionAsync(AllRenderedJs, null, new() { Timeout = 120000, PollingInterval = 200 });
        return await Page.EvaluateAsync<string[]>("() => Array.from(document.querySelectorAll('.plantuml-browser')).map(el => el.textContent)");
    }

    /// <summary>Every console error the page logs from now on.</summary>
    private List<string> ConsoleErrors()
    {
        var errors = new List<string>();
        Page.Console += (_, m) => { if (m.Type == "error") lock (errors) errors.Add(m.Text); };
        return errors;
    }

    /// <summary>
    /// The engine file the render workers fetch in the suite's Chromium, which runs Wasm GC: from 5.0.0 the Wasm engine
    /// (plans/WASM_ENGINE_PLAN.md). The main thread fetches plantuml.js.
    /// </summary>
    internal const string WorkerEngineFile = "plantuml-wasm-bundle.js";

    internal static void AssertTheConsoleNamesTheRefusedEngine(List<string> errors, string engineFile)
    {
        lock (errors)
            Assert.Contains(errors, e => e.StartsWith($"Kronikol: PlantUML engine unavailable: engine integrity check failed: {engineFile} from "
                                                      + $"{Constants.TrackingDefaults.PlantUmlJsCdnBase}/{engineFile} does not match {WrongHash}", StringComparison.Ordinal));
    }

    internal static void AssertEveryDiagramNamesTheRefusedEngine(string[] diagrams, string engineFile)
    {
        Assert.NotEmpty(diagrams);
        Assert.All(diagrams, text =>
        {
            Assert.Contains($"engine integrity check failed: {engineFile} from {Constants.TrackingDefaults.PlantUmlJsCdnBase}/{engineFile}", text);
            Assert.Contains($"does not match {WrongHash}", text);
        });
    }

    [Fact]
    public async Task Engine_with_a_wrong_expected_hash_is_refused_and_says_so()
    {
        // A proxy's rewrite, a captive portal's login page or a damaged cache entry used to be evaluated as the
        // engine, usually failing as a syntax error, and the fallback then fetched the same bytes. Now the browser
        // refuses them, the engine is never evaluated, and every diagram says which file failed: here the Wasm engine the
        // workers fetch, which gives way to no other engine, since the same mirror serves both.
        var errors = ConsoleErrors();
        await Page.GotoReportAsync(WithWrongHash(GenerateReport("EngineWrongHash.html"), Constants.TrackingDefaults.PlantUmlWasmEngineIntegrity));

        var diagrams = await RenderEveryDiagramAndReadIt();

        AssertEveryDiagramNamesTheRefusedEngine(diagrams, WorkerEngineFile);
        AssertTheConsoleNamesTheRefusedEngine(errors, WorkerEngineFile);
        var r = await Page.EvaluateAsync<JsonElement>("() => window.__kronikolRender");
        Assert.Equal("mismatch", r.GetProperty("engineIntegrity").GetString());
        Assert.Equal(0, r.GetProperty("workers").GetInt32());
        Assert.Equal(0, r.GetProperty("renders").GetInt32());
        Assert.Equal(0, await Page.Locator(".plantuml-browser svg").CountAsync());
        // No fallback either: its tags would fetch the same bytes and fail the same check. The telemetry reads as the wiki
        // documents it: mode stays 'starting', and fallbackReason carries the refusal.
        Assert.Equal("starting", r.GetProperty("mode").GetString());
        Assert.Contains($"engine integrity check failed: {WorkerEngineFile}", r.GetProperty("fallbackReason").GetString());
        Assert.Equal(0, await Page.EvaluateAsync<int>("() => document.querySelectorAll('script[src*=\"plantuml\"]').length"));
    }

    /// <summary>
    /// Points a written report's engine URLs (Graphviz, and both engines from 5.0.0) at <paramref name="engineBase"/>, as
    /// a mirror or a proxy in jsDelivr's place would serve them. The render script sits in the page as plain text, and no
    /// request is touched.
    /// </summary>
    internal static string WithEngineBase(string reportUrl, string engineBase)
    {
        var path = new Uri(reportUrl).LocalPath;
        ReportFileText.Edit(path, html =>
        {
            foreach (var file in new[] { "viz-global.js", "plantuml.js", WorkerEngineFile })
            {
                var quoted = $"'{Constants.TrackingDefaults.PlantUmlJsCdnBase}/{file}'";
                var at = html.IndexOf(quoted, StringComparison.Ordinal);
                Assert.True(at >= 0 && html.IndexOf(quoted, at + 1, StringComparison.Ordinal) < 0, $"the render script should carry {quoted} exactly once");
                html = html.Replace(quoted, $"'{engineBase}/{file}'");
            }
            return html;
        });
        return reportUrl;
    }

    /// <summary>
    /// What a page shows when the engine could not be fetched at all: the fallback was tried, every diagram says the file
    /// did not load, and nothing calls it a failed integrity check, since no file was there to check.
    /// </summary>
    private async Task AssertTheEngineCouldNotBeLoaded(string[] diagrams, List<string> errors, string engineUrl)
    {
        Assert.NotEmpty(diagrams);
        Assert.All(diagrams, text =>
        {
            Assert.Contains($"PlantUML engine unavailable: failed to load {engineUrl}", text);
            Assert.DoesNotContain("integrity", text);
        });
        lock (errors)
        {
            Assert.Contains(errors, e => e.StartsWith($"Kronikol: PlantUML engine unavailable: failed to load {engineUrl}", StringComparison.Ordinal));
            Assert.DoesNotContain(errors, e => e.Contains("integrity check failed", StringComparison.Ordinal));
        }
        // A test that fails on such a page says so, by what its base class heard.
        Assert.StartsWith($"Kronikol: PlantUML engine unavailable: failed to load {engineUrl}", EngineOutage, StringComparison.Ordinal);
        var r = await Page.EvaluateAsync<JsonElement>("() => window.__kronikolRender");
        Assert.Equal("main-thread", r.GetProperty("mode").GetString());
        Assert.StartsWith("engine fetch failed: ", r.GetProperty("fallbackReason").GetString());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("engineIntegrity").ValueKind);
        Assert.Equal(JsonValueKind.Null, r.GetProperty("vizIntegrity").ValueKind);
        Assert.Equal(0, await Page.Locator(".plantuml-browser svg").CountAsync());
    }

    [Fact]
    public async Task An_engine_host_that_refuses_the_connection_is_a_network_failure_not_a_refusal()
    {
        // A refused fetch fails with the same generic TypeError whether the hash was wrong or the network was, so the shim
        // asks again without the hash (plans/ENGINE_PIN_PLAN.md §3.2). Here that fetch fails too: the page takes the
        // main-thread fallback as it always did for an engine it cannot fetch (offline, a proxy that blocks the CDN), the
        // fallback fails the same way, and no diagram blames the engine's hash.
        using var closed = new ClosedPort();
        var engineBase = $"http://127.0.0.1:{closed.Port}/npm/engine";
        var errors = ConsoleErrors();
        await Page.GotoReportAsync(WithEngineBase(GenerateReport("EngineUnreachable.html"), engineBase));

        var diagrams = await RenderEveryDiagramAndReadIt();

        await AssertTheEngineCouldNotBeLoaded(diagrams, errors, $"{engineBase}/plantuml.js");
    }

    [Fact]
    public async Task An_engine_url_that_answers_404_is_a_network_failure_not_a_refusal()
    {
        // A mirror that does not hold the file answers, but not with it: a response that is not OK means the file is not
        // served (§10.2), where a 200 whose bytes fail the check means a proxy rewrote it. The report and the missing
        // engine come from one loopback server, so the 404 reaches the page as a 404 and not as a CORS failure.
        var file = new Uri(GenerateReport("EngineNotFound.html")).LocalPath;
        await using var server = LoopbackFileServer.Start(Path.GetDirectoryName(file)!);
        var engineBase = server.UrlOf("no-engine-here");
        WithEngineBase(new Uri(file).AbsoluteUri, engineBase);
        var errors = ConsoleErrors();
        await Page.GotoReportAsync(server.UrlOf(Path.GetFileName(file)));

        var diagrams = await RenderEveryDiagramAndReadIt();

        await AssertTheEngineCouldNotBeLoaded(diagrams, errors, $"{engineBase}/plantuml.js");
    }

    [Fact]
    public async Task Engine_with_a_wrong_expected_hash_is_refused_on_the_main_thread_path()
    {
        // The fallback loads the engine by a module tag carrying the hash, then import()s the record the tag
        // verified: a refused tag leaves a failed entry, and the diagrams say so exactly as on the worker path.
        var url = LargeReportFixture.Generate(TempDir, OutputDir, "EngineWrongHashMainThread.html", diagrams: 2, stepsPerDiagram: 2, browserRenderWorkers: 0);
        var errors = ConsoleErrors();
        await Page.GotoReportAsync(WithWrongHash(url, Constants.TrackingDefaults.PlantUmlJsIntegrity));

        var diagrams = await RenderEveryDiagramAndReadIt();

        // the main thread draws with plantuml.js
        AssertEveryDiagramNamesTheRefusedEngine(diagrams, "plantuml.js");
        AssertTheConsoleNamesTheRefusedEngine(errors, "plantuml.js");
        var r = await Page.EvaluateAsync<JsonElement>("() => window.__kronikolRender");
        Assert.Equal("main-thread", r.GetProperty("mode").GetString());
        Assert.Equal("mismatch", r.GetProperty("engineIntegrity").GetString());
        Assert.Equal(0, await Page.Locator(".plantuml-browser svg").CountAsync());
    }

    [Fact]
    public async Task Viz_with_a_wrong_expected_hash_drops_graphviz_only()
    {
        // Graphviz is only used for non-sequence diagrams: a refused viz-global.js must not take the sequence
        // diagrams down with it (plans/ENGINE_PIN_PLAN.md Q7).
        var errors = ConsoleErrors();
        await Page.GotoReportAsync(WithWrongHash(GenerateReport("VizWrongHash.html"), Constants.TrackingDefaults.VizGlobalJsIntegrity));
        await Page.WaitForFunctionAsync("() => document.body.classList.contains('plantuml-ready')", null, new() { Timeout = 60000, PollingInterval = 200 });
        await ExpandFirstScenarioWithDiagram();

        await WaitForDiagramSvg(90000);

        var r = await Page.EvaluateAsync<JsonElement>("() => window.__kronikolRender");
        Assert.Equal("worker", r.GetProperty("mode").GetString());
        Assert.Equal("mismatch", r.GetProperty("vizIntegrity").GetString());
        Assert.Equal("verified", r.GetProperty("engineIntegrity").GetString());
        Assert.True(r.GetProperty("renders").GetInt32() >= 1);
        AssertTheConsoleNamesTheRefusedViz(errors);
        await AssertAGraphvizDiagramStillDraws();
    }

    [Fact]
    public async Task Viz_with_a_wrong_expected_hash_drops_graphviz_only_on_the_main_thread_path()
    {
        // The fallback's viz tag carries the hash too. Refused there, the tag leaves Viz undefined, the engine lays a
        // component diagram out with Smetana, and the console says so, as on the worker path.
        var url = LargeReportFixture.Generate(TempDir, OutputDir, "VizWrongHashMainThread.html", diagrams: 2, stepsPerDiagram: 2, browserRenderWorkers: 0);
        var errors = ConsoleErrors();
        await Page.GotoReportAsync(WithWrongHash(url, Constants.TrackingDefaults.VizGlobalJsIntegrity));
        await Page.WaitForFunctionAsync("() => document.body.classList.contains('plantuml-ready')", null, new() { Timeout = 60000, PollingInterval = 200 });
        await ExpandFirstScenarioWithDiagram();

        await WaitForDiagramSvg(90000);
        await Page.WaitForFunctionAsync("() => window.__kronikolRender.vizIntegrity !== null", null, new() { Timeout = 30000, PollingInterval = 200 });

        var r = await Page.EvaluateAsync<JsonElement>("() => window.__kronikolRender");
        Assert.Equal("main-thread", r.GetProperty("mode").GetString());
        Assert.Equal("mismatch", r.GetProperty("vizIntegrity").GetString());
        Assert.Equal("verified", r.GetProperty("engineIntegrity").GetString());
        AssertTheConsoleNamesTheRefusedViz(errors);
        await AssertAGraphvizDiagramStillDraws();
    }

    private static void AssertTheConsoleNamesTheRefusedViz(List<string> errors)
    {
        lock (errors)
            Assert.Contains(errors, e => e.StartsWith("Kronikol: engine integrity check failed: viz-global.js from "
                                                      + $"{Constants.TrackingDefaults.PlantUmlJsCdnBase}/viz-global.js does not match {WrongHash}", StringComparison.Ordinal)
                                         && e.Contains("Graphviz is not loaded: the engine lays out what it can with its Smetana port instead", StringComparison.Ordinal));
    }

    /// <summary>
    /// A diagram Graphviz would lay out still draws with Graphviz refused: without it the engine uses its Smetana port,
    /// and says so on the console ("viz-global.js is not loaded, falling back to the Smetana layout engine").
    /// </summary>
    private async Task AssertAGraphvizDiagramStillDraws()
    {
        var graphviz = await Page.EvaluateAsync<JsonElement>("""
            () => new Promise(function (resolve) {
                var el = document.createElement('div'); el.id = 'needs-graphviz'; document.body.appendChild(el);
                var settle = function (outcome) { mo.disconnect(); resolve(outcome); };
                // A promise that never settles hangs the whole test run (EvaluateAsync has no timeout).
                setTimeout(function () { settle({ timedOut: true, text: (el.textContent || '').slice(0, 300) }); }, 60000);
                var mo = new MutationObserver(function () {
                    settle({ svg: !!el.querySelector('svg'), text: (el.textContent || '').slice(0, 300) });
                });
                mo.observe(el, { childList: true, subtree: true, characterData: true });
                window.plantuml.render(['@startuml', 'component Alpha', 'component Beta', 'Alpha --> Beta', '@enduml'], el.id,
                    { onError: function (message) { settle({ error: String(message).slice(0, 300) }); return true; } });
            })
            """);
        _output.WriteLine("graphviz diagram with viz refused: " + graphviz);
        Assert.True(graphviz.TryGetProperty("svg", out var drawn) && drawn.GetBoolean(), graphviz.ToString());
        // The engine's error picture is an SVG too ("dot/GraphViz has crashed").
        Assert.DoesNotContain("has crashed", graphviz.GetProperty("text").GetString());
        Assert.Contains("Alpha", graphviz.GetProperty("text").GetString());
        Assert.Contains("Beta", graphviz.GetProperty("text").GetString());
    }

    [Fact]
    public async Task Engine_integrity_is_verified_before_the_worker_starts()
    {
        // The positive case every other worker test exercises without saying so: both files match their known
        // hashes on the real CDN, and the worker runs what was checked.
        await Page.GotoReportAsync(GenerateReport("EngineIntegrityVerified.html"));
        await Page.WaitForFunctionAsync("() => document.body.classList.contains('plantuml-ready')", null, new() { Timeout = 60000, PollingInterval = 200 });
        await ExpandFirstScenarioWithDiagram();

        await WaitForDiagramSvg(60000);

        var r = await Page.EvaluateAsync<JsonElement>("() => window.__kronikolRender");
        Assert.Equal("worker", r.GetProperty("mode").GetString());
        Assert.Equal("verified", r.GetProperty("engineIntegrity").GetString());
        Assert.Equal("verified", r.GetProperty("vizIntegrity").GetString());
    }

    [Fact]
    public async Task A_report_served_over_http_renders_in_workers_with_both_engine_files_verified()
    {
        // Every other fact opens its report from file://. A hosted report is on an http(s) origin, where the page's
        // fetches go out with a real Origin: the plan's acceptance names it (ENGINE_PIN_PLAN §5), measured by a probe.
        var file = new Uri(GenerateReport("ServedOverHttp.html")).LocalPath;
        await using var server = LoopbackFileServer.Start(Path.GetDirectoryName(file)!);
        await Page.GotoReportAsync(server.UrlOf(Path.GetFileName(file)));
        await Page.WaitForFunctionAsync("() => document.body.classList.contains('plantuml-ready')", null, new() { Timeout = 60000, PollingInterval = 200 });
        await ExpandFirstScenarioWithDiagram();

        await WaitForDiagramSvg(60000);

        Assert.Equal("http:", await Page.EvaluateAsync<string>("() => location.protocol"));
        Assert.True(server.Served >= 1);
        var r = await Page.EvaluateAsync<JsonElement>("() => window.__kronikolRender");
        Assert.Equal("worker", r.GetProperty("mode").GetString());
        Assert.Equal("verified", r.GetProperty("engineIntegrity").GetString());
        Assert.Equal("verified", r.GetProperty("vizIntegrity").GetString());
    }

    [Fact]
    public async Task A_report_served_over_http_refuses_an_engine_that_fails_its_hash()
    {
        // The refusal is told from a network failure by a plain fetch of the same URL; on an http origin that fetch
        // is a real cross-origin request, and it must still find the file.
        var file = new Uri(WithWrongHash(GenerateReport("ServedOverHttpWrongHash.html"), Constants.TrackingDefaults.PlantUmlWasmEngineIntegrity)).LocalPath;
        await using var server = LoopbackFileServer.Start(Path.GetDirectoryName(file)!);
        var errors = ConsoleErrors();
        await Page.GotoReportAsync(server.UrlOf(Path.GetFileName(file)));

        var diagrams = await RenderEveryDiagramAndReadIt();

        Assert.Equal("http:", await Page.EvaluateAsync<string>("() => location.protocol"));
        AssertEveryDiagramNamesTheRefusedEngine(diagrams, WorkerEngineFile);
        AssertTheConsoleNamesTheRefusedEngine(errors, WorkerEngineFile);
        Assert.Equal("mismatch", (await Page.EvaluateAsync<JsonElement>("() => window.__kronikolRender")).GetProperty("engineIntegrity").GetString());
    }

    [Fact]
    public async Task Engine_failure_in_a_worker_surfaces_the_raw_plantuml_block()
    {
        // A note with one 60,000-character unbreakable line is wider than the engine's canvas: it
        // answers with text ("Diagram too large for browser rendering…") instead of an <svg>. Through
        // the worker that text must still become the legible block with the collapsed raw source.
        var source = "@startuml\nAlice -> Bob: Hello\nnote right\n" + new string('x', 60000) + "\nend note\n@enduml";
        var encoded = System.Net.WebUtility.HtmlEncode(source);
        var html = $$"""
            <!DOCTYPE html><html><head><title>too large</title>
            <style>{{DiagramContextMenu.GetInlineSvgStyles()}}</style>
            {{DiagramContextMenu.GetPlantUmlBrowserRenderScript()}}
            </head><body><div class="scenario">
            <div class="plantuml-browser" id="puml-1" data-plantuml="{{encoded}}" data-diagram-type="plantuml"></div>
            </div></body></html>
            """;
        await Page.GotoReportAsync(ServePage(html));
        await Page.Locator("[data-engine-failure='too-large']").WaitForAsync(new() { Timeout = 120000 });
        var text = await Page.Locator("#puml-1").InnerTextAsync();
        Assert.Contains("Diagram too large for client-side rendering", text);
        Assert.Contains("Raw PlantUML", text);
        Assert.Equal("1", await Page.Locator("#puml-1").GetAttributeAsync("data-rendered"));
        var r = await Page.EvaluateAsync<JsonElement>("() => window.__kronikolRender");
        Assert.Equal("worker", r.GetProperty("mode").GetString());
        // A failure is never cached as a result.
        Assert.Equal(0, r.GetProperty("cacheEntries").GetInt32());
    }

    [Fact]
    public async Task A_diagram_past_the_stock_engine_default_size_still_renders()
    {
        // The CDN engine is a stock build whose default size limit (8192px) sits far below real
        // Kronikol reports — a tall report fragment or a wide note overruns it easily. The render
        // call sites must raise it to 98304px via the maxSvgSize render option; if that wiring is
        // lost, this in-between diagram (wider than the stock default, well under 98304px) comes
        // back as "Diagram too large" instead of an <svg>.
        var source = "@startuml\nAlice -> Bob: Hello\nnote right\n" + new string('x', 6000) + "\nend note\n@enduml";
        var encoded = System.Net.WebUtility.HtmlEncode(source);
        var html = $$"""
            <!DOCTYPE html><html><head><title>past stock default</title>
            <style>{{DiagramContextMenu.GetInlineSvgStyles()}}</style>
            {{DiagramContextMenu.GetPlantUmlBrowserRenderScript()}}
            </head><body><div class="scenario">
            <div class="plantuml-browser" id="puml-1" data-plantuml="{{encoded}}" data-diagram-type="plantuml"></div>
            </div></body></html>
            """;
        await Page.GotoReportAsync(ServePage(html));
        await Page.Locator("#puml-1 svg").WaitForAsync(new() { Timeout = 120000 });
        var width = await Page.EvaluateAsync<double>(
            "() => Number(document.querySelector('#puml-1 svg').getAttribute('width'))");
        Assert.True(width > 8192, $"the probe diagram must overrun the stock 8192px default to prove the option is honoured (got {width}px)");
        Assert.Equal("1", await Page.Locator("#puml-1").GetAttributeAsync("data-rendered"));
    }

    // ═══════════════════════════════════════════════════════════
    // Phase 1: fidelity — worker output equals main-thread output
    // ═══════════════════════════════════════════════════════════

    [Fact]
    public async Task Worker_output_matches_main_thread_output()
    {
        string[] sources =
        [
            "@startuml\nparticipant Alice\nparticipant Bob\nAlice -> Bob: Hello\nBob --> Alice: Hi\n@enduml",
            "@startuml\nparticipant \"AuthenticationService\" as a1\nparticipant \"OrderProcessingUnit\" as a4\nparticipant \"InventoryTracker\" as a5\n" +
            "a1 -> a4 : processOrder\nnote left\nOrder payload\n{\"item\":\"Widget\",\"qty\":2}\nend note\na4 -> a5 : checkInventory\na5 --> a1 : complete\n@enduml",
            LargeReportFixture.BuildDiagram(0, 3)
        ];
        await Page.GotoReportAsync(GenerateReport("WorkerFidelity.html"));
        await Page.WaitForFunctionAsync("() => document.body.classList.contains('plantuml-ready')", null, new() { Timeout = 60000, PollingInterval = 200 });

        // Worker side: through the shim, raw (no post-render hooks), into fresh divs.
        var worker = await Page.EvaluateAsync<JsonElement>("""
            (sources) => new Promise(function (resolve) {
                var left = sources.length, out = [];
                sources.forEach(function (src, i) {
                    var el = document.createElement('div'); el.id = 'fid-wk-' + i; document.body.appendChild(el);
                    new MutationObserver(function (m, mo) {
                        var svg = el.querySelector('svg'); if (!svg) return; mo.disconnect();
                        out[i] = { width: svg.getAttribute('width'), height: svg.getAttribute('height'), viewBox: svg.getAttribute('viewBox'),
                                   texts: svg.querySelectorAll('text').length, elements: svg.querySelectorAll('*').length };
                        if (--left === 0) resolve(out);
                    }).observe(el, { childList: true, subtree: true });
                    window.plantuml.render(src.split('\n'), el.id);
                });
            })
            """, sources);
        var mode = await Page.EvaluateAsync<string>("() => window.__kronikolRender.mode");
        Assert.Equal("worker", mode);

        // Main-thread side: load the real engine into the page and render the same sources with it.
        var main = await Page.EvaluateAsync<JsonElement>("""
            (args) => new Promise(function (resolve, reject) {
                var cdn = args[0], sources = args[1], engineIntegrity = args[2], vizIntegrity = args[3];
                var shim = window.plantuml; window.plantuml = undefined;
                // A promise that never settles hangs the whole test run (EvaluateAsync has no timeout).
                setTimeout(function () { reject(new Error('main-thread engine did not render within 180 s')); }, 180000);
                function add(src, integrity, type) { return new Promise(function (res, rej) { var s = document.createElement('script'); if (type) s.type = type; s.integrity = integrity; s.crossOrigin = 'anonymous'; s.src = src; s.async = false; s.onload = res; s.onerror = function () { rej(new Error('load ' + src)); }; document.head.appendChild(s); }); }
                add(cdn + '/viz-global.js', vizIntegrity).catch(function () {});
                // A module tag carrying the known hash, then import() of the record it verified, exactly as
                // the shim's own main-thread fallback loads the engine.
                add(cdn + '/plantuml.js', engineIntegrity, 'module').then(function () {
                    return import(cdn + '/plantuml.js');
                }).then(function (mod) {
                    if (!mod || typeof mod.render !== 'function') throw new Error('the engine module has no render export');
                    window.plantuml = shim;
                    // Same maxSvgSize the shim passes — the stock build's 8192px default refuses
                    // the large fixture diagram outright.
                    return function (lines, id) { mod.render(lines, id, { maxSvgSize: 98304 }); };
                }).then(function (render) {
                    var left = sources.length, out = [];
                    function renderNext(i) {
                        if (i >= sources.length) return;
                        var el = document.createElement('div'); el.id = 'fid-mt-' + i; document.body.appendChild(el);
                        new MutationObserver(function (m, mo) {
                            var svg = el.querySelector('svg'); if (!svg) return; mo.disconnect();
                            out[i] = { width: svg.getAttribute('width'), height: svg.getAttribute('height'), viewBox: svg.getAttribute('viewBox'),
                                       texts: svg.querySelectorAll('text').length, elements: svg.querySelectorAll('*').length };
                            if (--left === 0) resolve(out); else renderNext(i + 1);
                        }).observe(el, { childList: true, subtree: true });
                        render(sources[i].split('\n'), el.id);
                    }
                    renderNext(0);
                }).catch(reject);
            })
            """, new object[] { Constants.TrackingDefaults.PlantUmlJsCdnBase, sources,
                Constants.TrackingDefaults.PlantUmlJsIntegrity, Constants.TrackingDefaults.VizGlobalJsIntegrity });

        for (var i = 0; i < sources.Length; i++)
        {
            var w = worker[i]; var m = main[i];
            _output.WriteLine($"fidelity[{i}] worker={w} main={m}");
            Assert.Equal(m.GetProperty("width").GetString(), w.GetProperty("width").GetString());
            Assert.Equal(m.GetProperty("height").GetString(), w.GetProperty("height").GetString());
            Assert.Equal(m.GetProperty("viewBox").GetString(), w.GetProperty("viewBox").GetString());
            Assert.Equal(m.GetProperty("texts").GetInt32(), w.GetProperty("texts").GetInt32());
            Assert.Equal(m.GetProperty("elements").GetInt32(), w.GetProperty("elements").GetInt32());
        }
    }

    // ═══════════════════════════════════════════════════════════
    // Phase 4: cache — hits are synchronous, observers still fire, the byte bound holds
    // ═══════════════════════════════════════════════════════════

    [Fact]
    public async Task Second_render_of_an_identical_source_is_a_synchronous_cache_hit_that_still_fires_the_observer()
    {
        await Page.GotoReportAsync(GenerateReport("WorkerCacheHit.html"));
        await Page.WaitForFunctionAsync("() => document.body.classList.contains('plantuml-ready')", null, new() { Timeout = 60000, PollingInterval = 200 });
        // Let the page's own (first-scenario) diagram land first, so its cache entry cannot interleave.
        await ExpandFirstScenarioWithDiagram();
        await WaitForDiagramSvg(60000);
        await Page.WaitForFunctionAsync("() => !window._plantumlRendering && window.__kronikolRender.inFlight === 0", null, new() { Timeout = 60000, PollingInterval = 200 });
        var r = await Page.EvaluateAsync<JsonElement>("""
            () => new Promise(function (resolve) {
                var src = '@startuml\nA -> B: cache me\nB --> A: ok\n@enduml'.split('\n');
                var a = document.createElement('div'); a.id = 'cache-a'; document.body.appendChild(a);
                new MutationObserver(function (m, mo) {
                    if (!a.querySelector('svg')) return; mo.disconnect();
                    var hitsBefore = window.__kronikolRender.cacheHits, rendersBefore = window.__kronikolRender.renders;
                    var b = document.createElement('div'); b.id = 'cache-b'; document.body.appendChild(b);
                    var observerFired = false;
                    new MutationObserver(function (m2, mo2) { if (b.querySelector('svg')) { observerFired = true; mo2.disconnect(); } }).observe(b, { childList: true, subtree: true });
                    window.plantuml.render(src, 'cache-b');
                    var syncSvg = !!b.querySelector('svg');
                    setTimeout(function () {
                        resolve({ syncSvg: syncSvg, observerFired: observerFired,
                                  hits: window.__kronikolRender.cacheHits - hitsBefore,
                                  renders: window.__kronikolRender.renders - rendersBefore,
                                  same: a.innerHTML === b.innerHTML });
                    }, 50);
                }).observe(a, { childList: true, subtree: true });
                window.plantuml.render(src, 'cache-a');
            })
            """);
        Assert.True(r.GetProperty("syncSvg").GetBoolean(), "cache hit should be injected synchronously");
        Assert.True(r.GetProperty("observerFired").GetBoolean(), "the caller's MutationObserver must still fire on a cache hit");
        Assert.Equal(1, r.GetProperty("hits").GetInt32());
        Assert.Equal(0, r.GetProperty("renders").GetInt32());
        Assert.True(r.GetProperty("same").GetBoolean());
    }

    [Fact]
    public async Task Cache_eviction_respects_the_byte_bound()
    {
        await Page.GotoReportAsync(GenerateReport("WorkerCacheBound.html"));
        await Page.WaitForFunctionAsync("() => document.body.classList.contains('plantuml-ready')", null, new() { Timeout = 60000, PollingInterval = 200 });
        // Let the page's own (first-scenario) diagram land first, so its cache entry cannot interleave.
        await ExpandFirstScenarioWithDiagram();
        await WaitForDiagramSvg(60000);
        await Page.WaitForFunctionAsync("() => !window._plantumlRendering && window.__kronikolRender.inFlight === 0", null, new() { Timeout = 60000, PollingInterval = 200 });
        var r = await Page.EvaluateAsync<JsonElement>("""
            () => new Promise(function (resolve) {
                function render(id, src) {
                    return new Promise(function (res) {
                        var el = document.createElement('div'); el.id = id; document.body.appendChild(el);
                        new MutationObserver(function (m, mo) { if (el.querySelector('svg') || (el.textContent || '').trim()) { mo.disconnect(); res(); } }).observe(el, { childList: true, subtree: true });
                        window.plantuml.render(src.split('\n'), id);
                    });
                }
                window.plantuml.clearCache();
                render('bound-1', '@startuml\nA -> B: first\n@enduml').then(function () {
                    var s1 = window.plantuml.cacheStats();
                    return render('bound-2', '@startuml\nA -> B: second, a bit longer label here\n@enduml').then(function () {
                        var both = window.plantuml.cacheStats();
                        // Room for the newer (second) entry only: the older one must be evicted.
                        window.plantuml.setCacheLimit(both.bytes - s1.bytes + 64);
                        var s2 = window.plantuml.cacheStats();
                        var hitsBefore = s2.hits;
                        // The first source is gone (a miss), the second is present (a hit).
                        var c = document.createElement('div'); c.id = 'bound-3'; document.body.appendChild(c);
                        window.plantuml.render('@startuml\nA -> B: second, a bit longer label here\n@enduml'.split('\n'), 'bound-3');
                        var secondHit = window.plantuml.cacheStats().hits - hitsBefore;
                        resolve({ entries1: s1.entries, bytes1: s1.bytes, entriesBoth: both.entries, entries2: s2.entries, bytes2: s2.bytes, limit: s2.limit, secondHit: secondHit, thirdSync: !!c.querySelector('svg') });
                    });
                });
            })
            """);
        Assert.Equal(1, r.GetProperty("entries1").GetInt32());
        Assert.Equal(2, r.GetProperty("entriesBoth").GetInt32());
        Assert.Equal(1, r.GetProperty("entries2").GetInt32());
        Assert.True(r.GetProperty("bytes2").GetDouble() <= r.GetProperty("limit").GetDouble());
        Assert.Equal(1, r.GetProperty("secondHit").GetInt32());
        Assert.True(r.GetProperty("thirdSync").GetBoolean());
    }
}
