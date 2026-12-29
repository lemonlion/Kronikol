using Microsoft.Playwright;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// Chromium on Linux can stop drawing a page for ever while the machine is busy, and the suite launches it so that it does not
/// (<see cref="SuiteChromium.DisableBestEffortTasks"/>, which says how it comes about). On 2026-12-29 it held a lane of CI for an
/// hour, until that was cancelled.
/// </summary>
[Collection(PlaywrightCollections.Alone)]
public class FullThreadPoolTests
{
    [Fact]
    public void On_Linux_every_Chromium_of_the_suite_leaves_the_work_it_can_lose_undone()
    {
        Assert.Equal(OperatingSystem.IsLinux(), SuiteChromium.Arguments().Contains("--disable-best-effort-tasks"));
        Assert.Equal(OperatingSystem.IsLinux(), SuiteChromium.Arguments("--js-flags=--jitless").Contains("--disable-best-effort-tasks"));
    }

    /// <summary>
    /// The real thing: four pages scroll through drawings that take long to paint, while each keeps its browser's threads busy with
    /// WebAssembly, as the drawing engine does. Without the switch a page stood still in one run of this in three (4 of 12, on four
    /// processors as CI's machines have), so a newer Chromium that no longer knows it shows here within a few runs.
    /// </summary>
    [Fact]
    public async Task Pages_go_on_drawing_while_the_browsers_threads_are_all_busy()
    {
        const int pages = 4, readMs = 15000;
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await SuiteChromium.LaunchAsync(playwright, "--js-flags=--no-wasm-lazy-compilation");
        // a browser context each, so that each page has a process, and with it threads, of its own
        var opened = await Task.WhenAll(Enumerable.Range(0, pages).Select(async _ =>
        {
            var page = await PlaywrightTestBase.OpenPageAsync(browser, new BrowserNewPageOptions { ViewportSize = new() { Width = 1280, Height = 700 } });
            await page.SetContentAsync(SlowToPaint);
            return page;
        }));

        var reads = await Task.WhenAll(opened.Select(page => PlaywrightTestBase.WithinAsync(page.EvaluateAsync<int[]>("ms => read(ms)", readMs), readMs + 45000,
            "A page stood still: Chromium lost the wake-up of a thread that paints it (SuiteChromium.DisableBestEffortTasks).")));

        Assert.All(reads, read =>
        {
            Assert.True(read[0] > 20, $"premise: the page drew as it scrolled ({read[0]} frames)");
            Assert.True(read[1] > 20, $"premise: the browser's threads had modules to compile ({read[1]} compiled)");
        });
    }

    private const string SlowToPaint = """
        <!DOCTYPE html><html><body style="margin:0"><div id="all"></div><script>
        const words = 'order payment basket customer invoice stock ledger courier'.split(' ');
        let drawings = '';
        for (let b = 0; b < 120; b++) {
            drawings += '<svg width="1200" height="600" style="display:block">';
            for (let i = 0; i < 260; i++) {
                const x = (i * 97 + b * 13) % 1150, y = (i * 53) % 590;
                drawings += `<path d="M${x},${y} q40,60 90,-20 t70,30" fill="none" stroke="#${(i * 7919 % 4096).toString(16).padStart(3, '0')}" stroke-width="2" stroke-dasharray="5 3"/><text x="${x}" y="${y}" font-size="${9 + i % 9}">${words[i % 8]} ${i}</text>`;
            }
            drawings += '</svg>';
        }
        all.innerHTML = drawings;

        // a WebAssembly module of many functions, another at every salt, so that none comes from a cache
        const leb = n => { const o = []; do { let c = n & 127; n >>>= 7; if (n) c |= 128; o.push(c); } while (n); return o; };
        const section = (id, body) => [id, ...leb(body.length), ...body];
        const moduleOf = (functions, steps, salt) => {
            const code = [0, 0x20, 0];
            for (let i = 0; i < steps; i++) code.push(0x41, (i + salt) & 63, 0x6a, 0x20, 0, 0x6c);
            code.push(0x0b);
            const one = [...leb(code.length), ...code];
            let bodies = leb(functions);
            for (let i = 0; i < functions; i++) bodies = bodies.concat(one);
            return new Uint8Array([0, 0x61, 0x73, 0x6d, 1, 0, 0, 0, ...section(1, [1, 0x60, 1, 0x7f, 1, 0x7f]), ...section(3, [...leb(functions), ...new Array(functions).fill(0)]), ...section(10, bodies)]);
        };

        window.read = async ms => {
            const end = performance.now() + ms;
            let compiled = 0, frames = 0, down = 1;
            const busy = async lane => { for (let i = 0; performance.now() < end; i++) { await WebAssembly.compile(moduleOf(60, 400, lane + 3 * i)); compiled++; await new Promise(r => setTimeout(r, 1)); } };
            const lanes = [0, 1, 2].map(busy);
            // The next step is taken right after a frame, while the browser is still handing it over: where that never ends, scrollBy does not return.
            const painted = () => new Promise(r => requestAnimationFrame(() => { const c = new MessageChannel(); c.port1.onmessage = r; c.port2.postMessage(0); }));
            while (performance.now() < end) {
                scrollBy(0, down * innerHeight * 0.5);
                if (scrollY + innerHeight >= document.documentElement.scrollHeight - 2) down = -1;
                if (scrollY <= 0) down = 1;
                await painted();
                frames++;
            }
            await Promise.all(lanes);
            return [frames, compiled];
        };
        </script></body></html>
        """;
}
