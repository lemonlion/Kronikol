using System.Globalization;
using System.Text.RegularExpressions;
using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tracking;
using static Kronikol.Tests.Ingestion.IngestedReport;

namespace Kronikol.Tests.Ingestion;

/// <summary>
/// #240 (plans/INGEST_STEP_TREE_PLAN.md 6.1 to 6.3): where a step of the tests file begins and ends, to the millisecond, and so
/// which step a call, a sub-step or an assertion belongs to. Each case here is one the first build of the rule got wrong, or one
/// that keeps a rule from being taken too far. <see cref="StepWalkTests"/> has the plan's probe cases.
/// <para>
/// A case is written in one line. Steps, in the file's order: <c>P 100+500; .A 100+101</c> is a name, its start and its
/// <c>durationMs</c>, a dot before the name per level, no <c>+</c> for no <c>durationMs</c>, and <c>A -</c> for no time;
/// <c>Given:basket</c> has a keyword, <c>~basket</c> is a Background step, <c>basket*</c> was skipped, and <c>?holds 150</c> is an assertion. Calls: <c>a 150</c> takes 5 ms, <c>a 150+0</c> none, and <c>a 150!</c> was
/// never answered. What the calls read is <see cref="IngestedReport.Reads"/>'s line, without the scenario.
/// </para>
/// </summary>
[Collection("DiagramsFetcher")]
public class IngestStepTreeTests : IDisposable
{
    private const string TestId = "t";
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kronikol-step-tree-" + Guid.NewGuid().ToString("N"));

    public IngestStepTreeTests()
    {
        Directory.CreateDirectory(_dir);
        RequestResponseLogger.Redaction = null;
    }

    public void Dispose()
    {
        RequestResponseLogger.Redaction = null;
        DefaultDiagramsFetcher.Reset();
        try { Directory.Delete(_dir, true); } catch (IOException) { /* best effort */ }
    }

    // ─── Runs whose every step and call has a known place ───────────

    [Theory]
    // Real Playwright 1.62.1 through the reference reporter: what a step does last, an expect or a quick sub-step, often begins in
    // the millisecond the step ends in and the next one begins in (F43). Playwright's own tree is the truth.
    [InlineData("known/playwright-edges", true)]
    // Two real Playwright tests that timed out inside a step, whose open steps are written with a durationMs of -1 (F40).
    [InlineData("known/playwright-stuck", true)]
    // Simulated runs (round-4/sim/sim.py), written as each kind of producer writes steps and each kind of capture stamps calls:
    // Playwright's steps and a capture in whole milliseconds (F33); steps written more finely than the capture (F35); a duration
    // rounded apart from its start (F29); and steps written as they end (F6, F29).
    [InlineData("known/sim-playwright-js-tap", true)]
    [InlineData("known/sim-net-steps-js-tap", true)]
    [InlineData("known/sim-stopwatch-net-tap", true)]
    [InlineData("known/sim-as-they-end-js-tap", true)]
    // Nested steps with no durationMs (F34): a call may read a step around its own. Under Promise.all it may also read none, where
    // top-level steps ran at once. Never another.
    [InlineData("known/sim-no-duration-net-tap", false)]
    [InlineData("known/sim-playwright-promise-all", false, true)]
    public void Every_step_and_call_of_a_run_is_where_it_ran(string name, bool everyCallIsExact, bool aCallMayReadNone = false)
    {
        var (result, reports) = Ingest(name);
        var addresses = Items(["scenarios", reports]).ToDictionary(s => s.GetProperty("id").GetString()!, AddressOf);
        var truth = File.ReadAllLines(Path.Combine(Fixture(name), "truth.txt")).Select(line => line.Split(" | "))
            .ToLookup(parts => Plain(parts[0]), parts => (What: parts[1], In: parts[2] == "-" ? [] : parts[2].Split(" < ")));
        var wrong = new List<string>();
        var checkedHere = 0;

        foreach (var scenario in result.Features.SelectMany(f => f.Scenarios))
        {
            var rows = RowsOf(scenario);
            var textOf = rows.ToDictionary(row => row.Key, row => Plain(row.Value.Text));
            var reads = Items(["interactions", reports, addresses[scenario.Id]]).GroupBy(call => new Uri(call.GetProperty("uri").GetString()!).Segments[^1])
                .ToDictionary(calls => "/" + calls.Key, calls => StepOf(calls.First()));
            foreach (var (what, around) in truth[Plain(scenario.DisplayName)])
            {
                checkedHere++;
                string? address, step;
                bool exact;
                if (what.StartsWith('/'))
                {
                    address = reads[what];
                    step = address is null ? null : textOf[address];
                    exact = everyCallIsExact;
                }
                else
                {
                    address = textOf.First(row => row.Value == what).Key;
                    step = address.Contains('.') ? textOf[address[..address.LastIndexOf('.')]] : null;
                    // An expect in a nested step goes no deeper than the step around both where its instant is shared (6.1).
                    exact = !rows[address].Text!.StartsWith('✓') && !rows[address].Text!.StartsWith('✗');
                }

                var right = around.Length == 0 ? step is null
                    : exact ? step == around[0]
                    : step is null ? aCallMayReadNone && what.StartsWith('/') : around.Contains(step);
                if (!right)
                    wrong.Add($"{scenario.DisplayName}: {what} ran in {(around.Length == 0 ? "no step" : string.Join(" < ", around))}, and is under {step ?? "none"} ({address ?? "-"})");
            }
        }

        Assert.Equal(truth.Sum(test => test.Count()), checkedHere);
        Assert.True(checkedHere > 10, $"{checkedHere} checked");
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {checkedHere} in the wrong place:\n" + string.Join("\n", wrong));
    }

    // ─── A step's end (6.3) ───────────

    [Theory]
    // A step's time and its duration are rounded apart, so a step can seem to run up to 1 ms past the start of the one after it.
    // That is the next step's start, not two steps running at once (F29).
    [InlineData("A 100+101; B 200+100", "a 150; first 200; half 200.5; later 250", "/a=0 /first=1 /half=1 /later=1")]
    [InlineData("P 100+500; .A 100+101; .B 200+100", "a 150; half 200.5; later 250", "/a=0.0 /half=0.1 /later=0.1")]
    [InlineData("A 100+100.6; B 200+100.2", "a 150; b 200.3; later 250", "/a=0 /b=1 /later=1")]
    [InlineData("A 100+101; B 200+101; C 300+50", "a 150; b 200; c 300; later 320", "/a=0 /b=1 /c=2 /later=2")]
    // Written as they end: the child that starts in that millisecond is B's, which is written after it.
    [InlineData("A 100+101; ..D 210+10; .C 200+40; B 200+100", "a 150; d 212; c 230; b 270", "/a=0 /d=1.0.0 /c=1.0 /b=1")]
    public void A_duration_rounded_past_the_next_steps_start_is_no_overlap(string steps, string calls, string reads)
    {
        var (result, reports) = Run(steps, calls);

        Assert.Equal(reads, ReadsOfTheTest(reports));
        Assert.Empty(result.TestsWithStepsAtOnce);
    }

    [Theory]
    // More than a millisecond is no rounding: the two ran at once, as under Promise.all, and a call made while both ran reads the
    // step they ran under, or none at the top level (Q12).
    [InlineData("P 100+300; .A 100+80; .B 120+100", "alone 110; both 150; b 210; p 300", "/alone=0.0 /both=0 /b=0.1 /p=0")]
    [InlineData("A 100+101.1; B 200+100", "a 150; both 200.5; b 250", "/a=0 /both=- /b=1")]
    // A's rounded end runs into D's start, and A runs on past B as well: only the first is rounding.
    [InlineData("P 50+400; .A 100+101; .B 120+30; .D 200+50", "both 130; a 180; d 200.5", "/both=0 /a=0.0 /d=0.2")]
    // A sub-step that began while two branches ran is listed by the file's order alone, so no call is read into it, nor into what is
    // under it, when only its branch runs on (F23).
    [InlineData("P 100+300; .A 100+250; ..X 150+200; ...Y 300+20; .B 120+100", "both 160; a 305; later 330", "/both=0 /a=0.0 /later=0.0")]
    // One that ran on past a step of 0 ms ran at once with the one after that.
    [InlineData("F 100+400; Z 200+0; C 300+50", "f 150; both 320; f2 400", "/f=0 /both=- /f2=0")]
    // A step nobody awaits runs on under the ones after it, the second of which does not touch the first (F39, F38).
    [InlineData("F 100+400; B 101+129; C 230+119; D 500+50", "f 100.5; b 200; c 330; f2 470; d 510", "/f=0 /b=- /c=- /f2=0 /d=3")]
    public void Steps_that_overlap_by_more_than_a_millisecond_ran_at_once(string steps, string calls, string reads)
    {
        var (result, reports) = Run(steps, calls);

        Assert.Equal(reads, ReadsOfTheTest(reports));
        Assert.Equal([TestId], result.TestsWithStepsAtOnce);
    }

    [Fact]
    public void A_step_of_no_duration_holds_only_what_was_answered_in_its_instant()
    {
        // A step awaits its calls, so one answered after the step's instant was made by the step around it (F33). A request nobody
        // answered may be the instant's.
        var (_, reports) = Run("P 1000+4000; .I 2000+0; N 6000+1000", "in 2000+0; around 2000+50; open 2000!; after 2500+50; next 6500");

        Assert.Equal("/in=0.0 /around=0 /open=0.0 /after=0 /next=1", ReadsOfTheTest(reports));
    }

    [Theory]
    // A nested step with no durationMs may have ended before anything that follows it, so what its window would hold until the next
    // step at its level reads the step above it (F34, Q16). A child of its own that says when it ended still holds its calls.
    [InlineData("P 100; .A 110; .B 150; N 300", "a 120; b 160; late 280; n 310", "/a=0 /b=0 /late=0 /n=1", "P[A B] N")]
    [InlineData("P 100+400; .A 110; ..X 120+20; N 600+50", "x 130; after 150; n 610", "/x=0.0.0 /after=0 /n=1", "P[A[X]] N")]
    [InlineData("P 100+400; .A 110; ?holds 150; N 600+50", "a 120; n 610", "/a=0 /n=1", "P[A ✓ Holds] N")]
    public void A_nested_step_with_no_duration_leaves_what_follows_to_the_step_above_it(string steps, string calls, string reads, string rows)
    {
        var (result, reports) = Run(steps, calls);

        Assert.Equal(reads, ReadsOfTheTest(reports));
        Assert.Equal(rows, Shape(result.Features[0].Scenarios[0].Steps));
    }

    [Theory]
    // A capture in whole milliseconds writes a call down to its millisecond, so before the step it was made in where the steps are
    // written more finely: the steps' edges are cut to the millisecond for it (F35). One written finely is compared as written.
    [InlineData("A 100.1+9.9; B 110.4+50", "a 105+2; b 110+5", "/a=0 /b=1")]
    [InlineData("A 100.1+9.9; B 110.4+50", "a 105.2+2; still 110.2+5", "/a=0 /still=0")]
    [InlineData("P 100.1+60; .A 100.3+9.2; .B 109.8+20.1", "a 105+2; b 109+5", "/a=0.0 /b=0.1")]
    // The first step of all, where nothing ran before it.
    [InlineData("A 100.4+50", "a 100+5", "/a=0")]
    // A step over within the call's millisecond holds only what was answered in it, as one of 0 ms does.
    [InlineData("P 100.1+60; .A 110.2+0.5; .B 120.3+20", "a 110+0; around 110+5", "/a=0.0 /around=0")]
    public void A_call_written_in_whole_milliseconds_is_compared_in_them(string steps, string calls, string reads)
    {
        var (_, reports) = Run(steps, calls);

        Assert.Equal(reads, ReadsOfTheTest(reports));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_call_written_before_its_own_steps_bar_is_drawn_below_it(bool callTreeOrder)
    {
        // The call was made at 110.6 and written as 110, B began at 110.4: the call reads B, so B's bar comes first.
        var (_, reports) = Run("A 100.1+9.9; B 110.4+50", "a 105+2; b 110+5", callTreeOrder: callTreeOrder);

        var lines = Diagram(reports, "s0");
        var bar = Bar(lines, "B");
        Assert.True(bar >= 0 && Line(lines, "GET: /b") > bar && Line(lines, "GET: /a") is >= 0 and var first && first < bar, string.Join("\n", lines));
    }

    [Theory]
    // Playwright leaves -1 in a step the test timed out in, which the page then said took 1 ms.
    [InlineData("-1")]
    // Below any time span, and above any: the second is .NET's own TimeSpan.MaxValue.
    [InlineData("-1E+300")]
    [InlineData("922337203685477.6")]
    [InlineData("1E+300")]
    public void A_step_whose_duration_measures_nothing_has_none(string ms)
    {
        var (result, reports) = Run($"A 100+{ms}; .C 110+{ms}; B 200+50", "a 105; b 210");

        var steps = result.Features[0].Scenarios[0].Steps!;
        Assert.Equal([null, null, TimeSpan.FromMilliseconds(50)], new[] { steps[0].Duration, steps[0].SubSteps![0].Duration, steps[1].Duration });
        Assert.DoesNotContain(result.Diagnostics, entry => entry.Kind == DiagnosticKind.OutputFailure);
        // It runs to the next step, as one with no duration does, and not on beside it.
        Assert.Equal("/a=0 /b=1", ReadsOfTheTest(reports));
    }

    [Theory]
    // A producer's own idea of "no limit": past the calendar's last day, and past the longest time span there is.
    [InlineData("3E+14")]
    [InlineData("1E+300")]
    public void A_duration_past_the_calendars_end_is_no_end(string ms)
    {
        // Adding it to the step's start threw, and no report was written (F45).
        var (_, reports) = Run($"Given:a 100+50; When:b 200+{ms}", "a 110; b 210", phaseFromSteps: true);

        Assert.Equal("/a=0 /b=1", ReadsOfTheTest(reports));
        Assert.Equal("/b", InPhase(reports, "Action"));
    }

    [Fact]
    public void Of_the_steps_running_the_one_that_started_last_is_the_calls()
    {
        // C is deeper, and nothing says when the untimed step around it ended, so it still runs when N begins.
        var (_, reports) = Run("G 100+100; .U -; ..C 150+100; N 200+100", "c 160; n 220");

        Assert.Equal("/c=0.0.0 /n=1", ReadsOfTheTest(reports));
    }

    [Fact]
    public void A_call_between_two_steps_reads_the_last_top_level_step_before_it()
    {
        // As an in-process call made with nothing open does, a Background step included (Q9). Before the first step there is none.
        var (_, reports) = Run("~Bg 100+50; A 200+50; .Sub 210+10; B 300+50", "before 90; background 170; between 270; after 400");

        Assert.Equal("/before=- /background=b0 /between=0 /after=1", ReadsOfTheTest(reports));
    }

    [Theory]
    // A step with no time says nothing of when it ran, a skipped one never did, and neither takes the call from the step before. After a
    // Background step the call may be the untimed step's, the scenario's first (position/Z8).
    [InlineData("P 100+90; .U -; Q 300+90", "a 110; gap 250", "/a=0 /gap=0")]
    [InlineData("B 150+50; C -", "after 230", "/after=0")]
    [InlineData("U -; A 100+50; B 300+50", "after 230", "/after=1")]
    [InlineData("~Bg 100+50; U -", "after 230", "/after=-")]
    [InlineData("~Bg 100+50; .U -; A 300+50", "after 230", "/after=b0")]
    [InlineData("~Bg 100+50; A 200+50; U -; B 400+50", "after 170", "/after=b0")]
    public void An_untimed_step_takes_no_call_from_the_step_before_it(string steps, string calls, string reads)
    {
        var (_, reports) = Run(steps, calls);

        Assert.Equal(reads, ReadsOfTheTest(reports));
    }

    [Fact]
    public void A_user_action_that_outlasts_a_step_of_no_duration_is_the_step_around_its()
    {
        // A lone record says when it was answered by its durationMs.
        var (_, reports) = Run("P 100+300; .Z 200+0", "a 110", [Action("click 200+80")]);

        Assert.Equal("/a=0 /click=0", ReadsOfTheTest(reports));
    }

    [Theory]
    // The response's time alone: when it was asked is not known, and the request's durationMs, a time from then, ends nothing.
    [InlineData(false, "/c=0.0")]
    // The request's alone: its durationMs says that it was answered after Z's instant.
    [InlineData(true, "/c=0")]
    public void A_pair_with_one_time_is_judged_at_it(bool theRequests, string reads)
    {
        InteractionRecord Half(string type, bool timed) => new()
        {
            Type = type, Method = "GET", Uri = "http://svc/c", ServiceName = "svc", CallerName = "caller", TestId = TestId, RequestResponseId = "c",
            Timestamp = timed ? At(200) : null, DurationMs = type == "Request" ? 80 : null, StatusCode = type == "Response" ? "200" : null,
        };

        var (_, reports) = Run("P 100+300; .Z 200+0", "a 110", [Half("Request", theRequests), Half("Response", !theRequests)]);

        Assert.Contains(reads, ReadsOfTheTest(reports).Split(' '));
    }

    [Theory]
    [InlineData(1E+300)]
    [InlineData(-1E+300)]
    [InlineData(-1)]
    public void A_calls_duration_that_measures_nothing_is_none_either(double ms)
    {
        // The report then has the time between the call's two records, 7 ms.
        InteractionRecord Half(string type, double at) => new()
        {
            Type = type, Method = "GET", Uri = "http://svc/c", ServiceName = "svc", CallerName = "caller", TestId = TestId, RequestResponseId = "c",
            Timestamp = At(at), DurationMs = ms, StatusCode = type == "Response" ? "200" : null,
        };

        var (result, reports) = Run("A 100+50; B 200+50", "a 110; b 210", [Half("Request", 120), Half("Response", 127)]);

        Assert.DoesNotContain(result.Diagnostics, entry => entry.Kind == DiagnosticKind.OutputFailure);
        Assert.Equal("/a=0 /c=0 /b=1", ReadsOfTheTest(reports));
        Assert.Equal(7, Items(["interactions", reports, "s0"]).First(call => call.GetProperty("uri").GetString()!.EndsWith("/c", StringComparison.Ordinal)).GetProperty("durationMs").GetDouble());
    }

    // ─── The tree (6.1) ───────────

    [Theory]
    // What a step does in its last millisecond, which the next step shares, is its own: an assertion, or a sub-step written before
    // the next step (F43). In a nested step an assertion there goes under the step around both, as either could have made it.
    [InlineData("A 100+50; ?holds 150; B 150+50", "A[✓ Holds] B")]
    [InlineData("A 100+50; .C 150+0; B 150+50", "A[C] B")]
    [InlineData("P 100+200; .A 100+50; ..C 150+0; .B 150+50", "P[A[C] B]")]
    // Also where the step's duration was rounded down, so that it is written as over a millisecond before.
    [InlineData("A 100+50; .C 151+0; B 151+50", "A[C] B")]
    [InlineData("P 100+200; .A 100+50; ..C 151+0; .B 151+50", "P[A[C] B]")]
    // Even one that nobody awaits, and so runs on under the next step.
    [InlineData("A 100+101; .C 200+40; B 200+100", "A[C] B")]
    // A's end is as written here, not the next step's start: rounding can put it on either side of the true one.
    [InlineData("A 100+101; .C 202+40; B 200+100", "A[C] B")]
    [InlineData("P 100+200; .A 100+50; ?holds 150; .B 150+50", "P[A ✓ Holds B]")]
    // Its end is the next step's start, where rounding put it past that (F29).
    [InlineData("A 100+101; ?holds 200; B 200+100", "A[✓ Holds] B")]
    // The same for a quick branch of a Promise.all, whose sub-step begins in the branch's last millisecond.
    [InlineData("P 100+200; .A 100+1; ..C 101+0; .B 100+150", "P[A[C] B]")]
    // Beside a branch that ran on it could be either's: under the step around them.
    [InlineData("P 100+300; .A 100+50; .F 110+200; ?holds 150", "P[A F ✓ Holds]")]
    // A step of a millisecond or less that the next one follows keeps its sub-steps (F44).
    [InlineData("A 100+0.7; .One 100+0.2; .Two 100+0.3; B 100+50.2", "A[One Two] B")]
    // Where steps are written as they end, a step's parent is written after it, so a step of 0 ms does not take the sub-step of the one
    // that begins as it ends (F42), however short that is.
    [InlineData(".Z 200+0; ..R 200+40; .Q 200+50; P 100+300", "P[Z Q[R]]")]
    [InlineData(".Z 200+0; ..R 200+0; .Q 200+50; P 100+300", "P[Z Q[R]]")]
    public void What_a_step_does_in_its_last_millisecond_is_its_own(string steps, string rows)
    {
        var (result, _) = Run(steps, "a 120");

        Assert.Equal(rows, Shape(result.Features[0].Scenarios[0].Steps));
    }

    [Theory]
    // In the instant one step ends and the next begins, the file's order says whose an assertion is where the file writes assertions as
    // they are made. One written before a step of its own instant, and after another, shows that it does (w). One after the step that
    // began then is that step's.
    [InlineData("A 100+50; B 150+50; ?x 150", "A B[✓ X]")]
    [InlineData("P 100+200; .A 100+50; ?w 150; .B 150+50; ?x 150; N 400+50", "P[A ✓ W B[✓ X]] N")]
    // Where nothing shows it, the order says nothing of a nested one: a file sorted by time can put every step before the assertions of
    // its instant.
    [InlineData("P 100+200; .A 100+50; .B 150+50; ?x 150", "P[A B ✓ X]")]
    [InlineData("P 100+200; .A 100+50; .B 150+50; ?x 150; N 400+50", "P[A B ✓ X] N")]
    // Written after the steps, as one after a step that began later than it shows (x): each goes to the step that ended, as one written
    // before them does.
    [InlineData("A 100+50; B 150+50; C 200+50; ?x 150; ?y 200; ?z 250", "A[✓ X] B[✓ Y] C[✓ Z]")]
    [InlineData("P 100+300; .A 100+50; .B 150+50; .C 200+50; ?x 150; ?y 200", "P[A B ✓ X C ✓ Y]")]
    // The reference reporter writes a test's assertions before its steps, which says nothing: the one that ended, or the step around both.
    [InlineData("?x 150; A 100+50; B 150+50", "A[✓ X] B")]
    [InlineData("?x 150; P 100+200; .A 100+50; .B 150+50", "P[A ✓ X B]")]
    // Steps written as they end: one written before the assertion had ended, and one written after it had not.
    [InlineData("..D 105+2; .C 101+8; A 100+50; ?x 150; B 150+50", "A[C[D]] B[✓ X]")]
    [InlineData("..D 105+2; .C 101+8; ?x 150; A 100+50; B 150+50", "A[C[D] ✓ X] B")]
    [InlineData("..D 105+2; .C 101+8; A 100+50; ?x 160; Q 160+0; ?y 160; B 160+50", "A[C[D]] Q[✓ X] B[✓ Y]")]
    // Steps that share one instant, with a durationMs of 0 and with none.
    [InlineData("A 100+0; ?x 100; B 100+0; ?y 100; C 100+0; ?z 100", "A[✓ X] B[✓ Y] C[✓ Z]")]
    [InlineData("A 100; ?x 100; B 100; ?y 100; C 100; ?z 100", "A[✓ X] B[✓ Y] C[✓ Z]")]
    // In a nested step's first instant: under it, or beside it where it does not say when it ended.
    [InlineData("P 100+50; .A 110+20; ?x 110; ?w 150; N 150+50", "P[A[✓ X] ✓ W] N")]
    [InlineData("P 100+50; .A 110; ?x 110; ?w 150; N 150+50", "P[A ✓ X ✓ W] N")]
    // Made just before a sub-step began, which is written after it, or whose file says nothing of it.
    [InlineData("P 100+50; ?x 110; .A 110+20; N 400+50", "P[✓ X A] N")]
    [InlineData("P 100+50; ?x 110; .A 110+20; ..C 110+0; N 400+50", "P[✓ X A[C]] N")]
    [InlineData("?x 110; P 100+50; .A 110+20; N 400+50", "P[✓ X A] N")]
    [InlineData("A 100+49; ?x 150; B 150+50", "A[✓ X] B")]
    // Written apart, it is the step's that ended also where its start alone was cut to the millisecond, so that it is written as over
    // up to one before. A whole millisecond before, the step that began then is its by the time.
    [InlineData("?x 150; A 100+49.6; B 150+50", "A[✓ X] B")]
    [InlineData("?x 150; A 100+49; B 150+50", "A B[✓ X]")]
    [InlineData("?x 150; P 100+200; .A 100+49.6; .B 150+50", "P[A ✓ X B]")]
    [InlineData("?x 150; A 100+49.2; Z 149+0.5; B 150+50", "A Z[✓ X] B")]
    // Of two that ran at once, the last to end; and with nothing begun then, neither the branch nor what ended in it is said to have ended.
    [InlineData("?x 150; A 100+49.3; B 120+29.2; C 150+50", "A[✓ X] B C")]
    [InlineData("P 100+300; .A 100+200; ..C 110+39.6; .B 100+180; ?x 150; N 600+50", "P[A[C] B ✓ X] N")]
    [InlineData(".A1 110+10; ?x 150; A 100+49.6; B 150+50", "A[A1 ✓ X] B")]
    // One written in whole milliseconds beside steps written more finely is compared in them.
    [InlineData("A 100.2+50.1; ?x 150; B 150.4+50", "A[✓ X] B")]
    [InlineData("A 100.2+50.1; ?w 150; B 150.4+50; ?x 150", "A[✓ W] B[✓ X]")]
    // Two branches that began at once could both have made it.
    [InlineData("P 100+200; .A 100+50; .B 100+80; ?x 100", "P[A B ✓ X]")]
    // Also as the step before them ended, which it is not: it is written after they began. At the top level the last one written before it.
    [InlineData("P 100+300; .A 100+50; .B 150+80; .C 150+60; ?x 150; N 500+50", "P[A B C ✓ X] N")]
    [InlineData("P 100+300; .A 100+50; .B 150+80; .C 150+60; ?x 150; ?w 400; N 400+50", "P[A B C ✓ X ✓ W] N")]
    [InlineData("A 100+50; B 150+80; C 150+60; ?x 150", "A B C[✓ X]")]
    [InlineData("A 100+50; B 150+80; ?x 150; C 150+60", "A B[✓ X] C")]
    [InlineData("A 100+50; B 150+80; .D 150+20; ?x 150; C 150+60", "A B[D ✓ X] C")]
    [InlineData("A 100+0; B 100+80; .D 100+20; ?x 100; C 100+60", "A B[D ✓ X] C")]
    [InlineData("A 100+50; B 150+80; .D 150+20; C 150+60; .E 150+10; ?x 150; F 150+30", "A B[D] C[E ✓ X] F")]
    // As one of two that ran at once ended, or both did: the last top-level step, below whose bar its note is drawn.
    [InlineData("A 100+50; B 120+60; ?x 150", "A B[✓ X]")]
    [InlineData("A 100+50; B 120+30; ?x 150", "A B[✓ X]")]
    // Under a step with no time, which may be running still.
    [InlineData("P -; .A 100+50; ?x 150", "P[A ✓ X]")]
    // As a sub-step of one branch ended it is most often that one's, so under the branch, and as one of each did under the step around both.
    [InlineData("P 100+300; .A 100+200; ..C 110+40; .B 100+180; ?x 150; N 600+50", "P[A[C ✓ X] B] N")]
    [InlineData("P 100+300; .A 100+200; ..C 110+40; .B 100+180; ..D 120+30; ?x 150; N 600+50", "P[A[C] B[D] ✓ X] N")]
    // The step that ended is the one before it also where rounding wrote that end past the next one's start.
    [InlineData("?x 200; A 100+101; B 200+100", "A[✓ X] B")]
    // A step over as it began is not the one a later one of the instant was made in, though it is the deeper.
    [InlineData("Z 100+0; .Y 100+0; A 100+50; ?x 100; B 100+50", "Z[Y] A[✓ X] B")]
    [InlineData("Z 100+0; .Y 100+0; A 100+50; B 100+50; ?x 100", "Z[Y] A B[✓ X]")]
    [InlineData("Z 100+0; .Y 100+0; A 100+80; .D 100+20; ?x 100; B 100+60", "Z[Y] A[D ✓ X] B")]
    // Beside a branch, whose step is written after it, though that branch had begun: its place says it is not the branch's.
    [InlineData("P 100+60; .A 110+1; ?x 111; .B 110+40", "P[A B ✓ X]")]
    [InlineData("P 100+60; .A 110+20; ?x 131; .B 120+40", "P[A B ✓ X]")]
    [InlineData("P 100+60; .A 110+30; ?x 130; .B 120+40", "P[A[✓ X] B]")]
    // Nor does that branch leave it open which one this was, where a sub-step of a third, whose own step has no time, ran too.
    [InlineData("S 100+100; .U -; ..V 100+10; .A 100+20; ?x 100; .B 100+30; ?w 200; N 200+50", "S[U[V] A[✓ X] B ✓ W] N")]
    // Once both were over, it goes under the one it is written after.
    [InlineData("A 100+50; .A1 110+10; ?x 160; B 120+30; ?w 200; C 200+50", "A[A1 ✓ X] B[✓ W] C")]
    // In a flat file each step may be written as it ends, after its assertions, so there the time decides.
    [InlineData("?x 120; A 100+50; ?y 170; B 150+50", "A[✓ X] B[✓ Y]")]
    [InlineData("B 120+10; ?y 150; A 100+100", "A[✓ Y] B")]
    // Steps of 0 ms in one instant do not make a file newest first, which would put these among the steps.
    [InlineData("?x 100; ?w 150; A 100+50; B 150+0; C 150+0; D 150+0", "A[✓ X ✓ W] B C D")]
    // With none running it goes under the last step that began, and a skipped one never did.
    [InlineData("A 100+50; B 150+49; C* -; ?x 200", "A B[✓ X] C")]
    [InlineData("?x 200; A 100+50; B 150+49; C* -; D* -", "A B[✓ X] C D")]
    // One that ran and has no time was running when no other was, unless the assertion is written before it, among the steps.
    [InlineData("A 100+50; U -; ?x 190; C 200+50", "A U[✓ X] C")]
    [InlineData("?x 190; A 100+50; U -; C 200+50", "A U[✓ X] C")]
    [InlineData("A 100+50; ?x 190; U -; C 200+50", "A[✓ X] U C")]
    [InlineData("U -; ?x 100; A 200+50", "U[✓ X] A")]
    // A sub-step of less than a millisecond is over within the instant it began in: under the step around it, as one of 0 ms is.
    [InlineData("P 100+50; .A 110+0.4; ?x 110; ?w 150; N 150+50", "P[A ✓ X ✓ W] N")]
    [InlineData("P 100+50; .A 110+0; ?x 110; ?w 150; N 150+50", "P[A ✓ X ✓ W] N")]
    // One whose parent was over as it began did not end then, but by its own duration: x goes under what ran, and y under the step around C,
    // whose end was rounded down.
    [InlineData("P 100+50; .A 110+20; ..B 110+5; ...C 120+3; ?x 120; ?w 150; N 150+50", "P[A[B[C] ✓ X] ✓ W] N")]
    [InlineData("P 100+50; .A 110+9; ..C 120+0; ?y 120; ?w 150; N 150+50", "P[A[C ✓ Y] ✓ W] N")]
    // With no duration it is over as the next one begins, in its own instant too.
    [InlineData("?x 100; A 100; B 100+50", "A[✓ X] B")]
    public void An_assertion_in_an_instant_steps_share_goes_by_the_files_order(string steps, string rows)
    {
        var (result, _) = Run(steps, "a 120");

        Assert.Equal(rows, Shape(result.Features[0].Scenarios[0].Steps));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void What_an_earlier_step_did_is_drawn_before_the_bar_of_a_later_one_at_the_same_instant(bool callTreeOrder, bool listAssertions)
    {
        // The reply lands and x is made in B's first instant, and C and its note share theirs. All were drawn after the bars of their
        // instant, the reply under B's in the chronological order alone.
        var options = StepCollector.Options;
        StepCollector.Options = new StepTrackingOptions { IncludeTrackedAssertionsInStepList = listAssertions };
        try
        {
            var (_, reports) = Run("A 100+50; ?in-a 150; B 150+50; C 200+0; ?in-c 200; D 200+50", "a 110+40; b 160", callTreeOrder: callTreeOrder);

            var lines = Diagram(reports, "s0");
            var called = Line(lines, "GET: /a");
            int[] order = [Bar(lines, "A"), called, Array.FindIndex(lines, called + 1, line => line.Contains("OK", StringComparison.Ordinal)), Line(lines, "in-a"),
                Bar(lines, "B"), Line(lines, "GET: /b"), Bar(lines, "C"), Line(lines, "in-c"), Bar(lines, "D")];
            Assert.True(order.All(at => at >= 0) && order.SequenceEqual(order.Order()), string.Join(", ", order) + "\n" + string.Join("\n", lines));
        }
        finally
        {
            StepCollector.Options = options;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_note_of_an_assertion_made_as_its_step_ended_is_drawn_above_the_next_bar(bool callTreeOrder)
    {
        var (_, reports) = Run("A 100+50; ?ends-a 150; B 150+50; ?in-b 170", "a 120; b 180", callTreeOrder: callTreeOrder);

        var lines = Diagram(reports, "s0");
        int[] order = [Bar(lines, "A"), Line(lines, "GET: /a"), Line(lines, "ends-a"), Bar(lines, "B"), Line(lines, "in-b"), Line(lines, "GET: /b")];
        Assert.True(order.All(at => at >= 0) && order.SequenceEqual(order.Order()), string.Join(", ", order) + "\n" + string.Join("\n", lines));
    }

    [Theory]
    // The next step's bar begins as an action of the step before ends, a millisecond before by rounding (F29), or in the middle of it. A call
    // of the test's own, made while the action ran, is no child of the action, so the bar was drawn before it wherever the bar was one.
    [InlineData("open 100+50", "ui:open a |B|")]
    [InlineData("open 110+40", "ui:open a |B|")]
    [InlineData("open 110+41", "ui:open a |B|")]
    [InlineData("open 110+60", "ui:open |B| a")]
    public void The_bar_of_the_step_that_began_as_an_action_ended_is_drawn_after_what_came_before_it(string action, string drawn)
    {
        var (_, reports) = Run("A 100+50; B 150+50", "a 120", [Action(action)]);

        var lines = Diagram(reports, "s0");
        var order = new (string Name, int At)[] { ("ui:open", Line(lines, "click")), ("a", Line(lines, "GET: /a")), ("|B|", Bar(lines, "B")) };
        Assert.True(order.All(one => one.At > Bar(lines, "A")), string.Join("\n", lines));
        Assert.Equal(drawn, string.Join(" ", order.OrderBy(one => one.At).Select(one => one.Name)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_note_of_an_assertion_written_in_whole_milliseconds_is_drawn_below_its_steps_bar(bool callTreeOrder)
    {
        // w is A's last and x B's first, and both are written before B's bar.
        var (_, reports) = Run("A 100.2+50.1; ?ends-a 150; B 150.4+50; ?in-b 150", "a 120", callTreeOrder: callTreeOrder);

        var lines = Diagram(reports, "s0");
        int[] order = [Bar(lines, "A"), Line(lines, "ends-a"), Bar(lines, "B"), Line(lines, "in-b")];
        Assert.True(order.All(at => at >= 0) && order.SequenceEqual(order.Order()), string.Join(", ", order) + "\n" + string.Join("\n", lines));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_note_of_the_captures_own_at_a_bars_instant_stays_above_the_bar(bool callTreeOrder)
    {
        // No file's order says whose it is, so it stays where it was, with the step that ended.
        var (_, reports) = Run("A 100+50; B 150+50", "a 110", [InteractionRecord.AssertionMarker(TestId, "noted", passed: true, At(150))], callTreeOrder: callTreeOrder);

        var lines = Diagram(reports, "s0");
        int[] order = [Bar(lines, "A"), Line(lines, "GET: /a"), Line(lines, "noted"), Bar(lines, "B")];
        Assert.True(order.All(at => at >= 0) && order.SequenceEqual(order.Order()), string.Join(", ", order) + "\n" + string.Join("\n", lines));
    }

    [Theory]
    // C begins in the millisecond A's end runs into and B begins in. Its own test's records fit a file that writes each step after the one
    // it ran in, where C is A's; another test of the file shows that it writes steps as they end, where C is B's (F42).
    [InlineData(null, "A[C] B", "/c=1")]
    [InlineData(".Y 100+20; Z 100+30", "A B[C]", "/c=1.0")]
    public void What_one_test_shows_of_the_files_order_holds_for_every_test(string? otherTest, string rows, string reads)
    {
        var (result, reports) = Run("A 100+101; .C 200+40; B 200+100", "c 220", otherTest: otherTest);

        Assert.Equal(rows, Shape(result.Features.SelectMany(f => f.Scenarios).Single(s => s.Id == TestId).Steps));
        Assert.EndsWith(" " + reads, Assert.Single(Reads(reports), line => line.Contains("/c=")));
    }

    [Theory]
    // A reporter that leaves the top level out (the reference one, with its step bars off) starts a parent-first file below it, and one
    // odd test, whose parent's line was torn off, says nothing of the file's order.
    [InlineData(".A 100+50; ..C 150+0; .B 150+50", null, "A[C] B")]
    [InlineData("A 100+50; .C 150+0; B 150+50", ".Y 100+20", "A[C] B")]
    // Nor does one that writes a sub-step before its parent, where the rest of the file does not.
    [InlineData("A 100+101; .D 110+10; .E 130+10; .C 200+40; B 200+100", ".Y 100+20; Z 100+30", "A[D E C] B")]
    // A level that jumps by two goes under the step that was running, however far up, and not under one that had ended, though it is one
    // level up, where the file has moved on.
    [InlineData("P 100+50; ..X 150+0; Q 150+50", null, "P[X] Q")]
    [InlineData("P 100+50; .A 120+30; Q 150+50; ..X 151+30", null, "P[A] Q[X]")]
    [InlineData("P 100+50; .A 120+30; Q 150+50; ..X 150+30", null, "P[A] Q[X]")]
    [InlineData("P 100+50; .A 120+30; Q 150+50; .B -; ..X 151+30", null, "P[A] Q[B[X]]")]
    [InlineData("P 100; .A 120; Q 150; ..X 151", null, "P[A] Q[X]")]
    // Also where neither has any length left when it began: the later of the two closed the other as it began.
    [InlineData("P 100+50; .A 120+30; Q 150+0; ..X 150+0", null, "P[A] Q[X]")]
    [InlineData("P 100; .A 120; Q 120; ..X 120; .B 130", null, "P[A] Q[X B]")]
    [InlineData("P 100+30; ..A 100+0; .Q 100+1; ...X 101+0", null, "P[Q[X] A]")]
    // But one that still ran is its parent, though a step further up is written between them.
    [InlineData("P 100+300; .A 100+100; Q 150+200; ..X 160+10", null, "P[A[X]] Q")]
    [InlineData("A 100+100; U -; .X 150+10; B 200+50", null, "A[X] U B")]
    // Of two branches, the one its place says, though that had just ended and the other still ran: a millisecond past its end as written.
    [InlineData("P 100+200; .B 100+150; .A 100+1; ..C 101+0", null, "P[B A[C]]")]
    [InlineData("P 100+200; .B 100+150; .A 100+1; ..C 102+0", null, "P[B A[C]]")]
    [InlineData("P 100+300; .D 100+250; .A 100+101; ..C 202+40; .B 200+100", null, "P[D A[C] B]")]
    // Written as they end, with no duration: the step A ran in began with it, and does not close it.
    [InlineData("..X 110+5; .A 100; .D 90+100; P 100+30; O 80+200", null, "O[D] P[A[X]]")]
    // And one that had ended is where the file has not moved on.
    [InlineData("P 100+200; .A 110+20; ..X 140+10", null, "P[A[X]]")]
    // A test's own steps show its order before the file's do, as when two producers' files are put together.
    [InlineData("P 100+50; .A 110+20; .B 150+0; Q 150+50", ".C 100+10; .D 110+10; .E 120+10; Z 100+50", "P[A B] Q")]
    // Nor does one odd sub-step of a test show the order of the rest of it.
    [InlineData("P 100+50; .A 110+10; .B 130+10; .C 150+0; Q 150+50; .O 210+5; R 205+20", null, "P[A B C] Q[O] R")]
    // One that began as the only step above it before it in the file ended says nothing: that can be another's, as where a level jumps.
    [InlineData("P 100+50; .B 150+3; ..C 153+10; Q 150+20", ".C 100+10; .D 110+10; Z 100+50", "P Q[B C]")]
    // A sub-step with nothing above it written after it shows that its parent is before it, and one with nothing before it the other.
    [InlineData("P 100+50; .B 150+0; Q 150+50; .D 150+20", ".Y 100+20; Z 100+30", "P[B] Q[D]")]
    [InlineData(".A 100+50; P 100+50; .B 150+20; Q 150+50", "Z 100+50; .Y 110+20", "P[A] Q[B]")]
    // Of two that began and ended in its instant, at once, it is the one a level up.
    [InlineData("..C 100+0; Q 100+0; .B 100+0; P 100+50; .E 160+10; R 150+50", null, "Q P[B[C]] R[E]")]
    // Newest first, as a log store can return them, it is read as sorted by time.
    [InlineData(".B 150+0; Q 150+50; .A 110+20; P 100+50", null, "P[A B] Q")]
    [InlineData(".B 150+0; Q 150+50; .A 110+20; P 100+50", ".C 100+10; .D 110+10; Z 100+50", "P[A B] Q")]
    // The whole file is, or none of it: a test that does not show it is read as the rest.
    [InlineData(".B 150+0; .A 110+20; P 100+50; Q 150+50", "Z 200+50; Y 150+50; X 100+50", "P[A B] Q")]
    // Steps of 0 ms in one instant show nothing: each is over as the other begins.
    [InlineData(".A 100+0; P 100+0; .B 100+0; Q 100+0", null, "P[A] Q[B]")]
    // The step before it in the file is its parent also where that one has no time, or ended before it, and the next began in its instant.
    [InlineData("P -; .B 150+0; Q 150+50", null, "P[B] Q")]
    [InlineData("P 100+40; .B 150+0; Q 150+50", null, "P[B] Q")]
    [InlineData("P 100+40; .B 150+10; Q 200+50", null, "P[B] Q")]
    // One written after it, and running, where none before it had begun.
    [InlineData("Q 200+50; .X 120+10; P 100+50; .Y 130+5; .W 140+5", null, "P[X Y W] Q")]
    [InlineData(".X 150+10; P 100+100; Q 110+5; .Y 160+5; .W 170+5", null, "P[X Y W] Q")]
    [InlineData(".X 160+5; P 100+50; .Y 110+5; .W 120+5; Q 200+50", null, "P[Y W X] Q")]
    public void A_file_written_parent_first_is_read_so_whatever_its_levels(string steps, string? otherTest, string rows)
    {
        var (result, _) = Run(steps, "a 120", otherTest: otherTest);

        Assert.Equal(rows, Shape(result.Features.SelectMany(f => f.Scenarios).Single(s => s.Id == TestId).Steps));
    }

    [Theory]
    // A Background step with no duration does not take the sub-step of an untimed one after it, nor one that had ended.
    [InlineData("~Bg 100; W -; .C 120+10; N 300+50", "Bg | W[C] N")]
    [InlineData("~Bg 100+50; W -; .C 151+10", "Bg | W[C]")]
    // It takes its own, begun as the next step begins, and written with no flag before an untimed one.
    [InlineData("~Bg 100+50; .C 150+0; W 150+50", "Bg[C] | W")]
    [InlineData("~Bg 100; .C 150+10; W -", "Bg[C] | W")]
    // A level that jumps goes under the scenario's step that was running, and not under the Background's that had ended.
    [InlineData("~Bg 100+50; .B 120+30; W 150+50; ..X 151+30", "Bg[B] | W[X]")]
    // One that began while neither ran is the scenario's own.
    [InlineData("~Bg 100+50; .C 170+10; W 200+50", "Bg | C W")]
    // And one with the flag is the Background's, whatever ran around it, as it was.
    [InlineData("W 100+100; .~C 110+50", "C | W")]
    public void The_backgrounds_steps_take_their_own_sub_steps_alone(string steps, string rows)
    {
        var (result, _) = Run(steps, "c 122");

        var scenario = result.Features[0].Scenarios[0];
        Assert.Equal(rows, $"{Shape(scenario.BackgroundSteps)} | {Shape(scenario.Steps)}");
    }

    [Theory]
    // A step with no time is listed after the step before it in the file, which an assertion written between them does not move, and goes
    // under the step the one before it is under.
    [InlineData("?x 130; A -; B 100+50", "A B[✓ X]")]
    [InlineData("?x 130; A -; .A1 100+40; B 150+50", "A[A1[✓ X]] B")]
    [InlineData("A 100+20; ?x 160; U -; B 150+50", "A U B[✓ X]")]
    [InlineData("A 100+20; ?x -; U -; B 150+50", "A[✓ X] U B")]
    [InlineData("?x 130; ?y -; A -; B 100+50", "A B[✓ X ✓ Y]")]
    [InlineData("?y -; A -; B 100+50", "✓ Y A B")]
    [InlineData("P 100+50; .B 150+0; .C -; Q 150+50", "P[B C] Q")]
    [InlineData("P 100+50; .B 150+0; ..D -; .C -; Q 150+50", "P[B[D] C] Q")]
    [InlineData("A 100+50; U1 -; .V -; U2 -; B 200+50", "A U1[V] U2 B")]
    public void A_step_with_no_time_keeps_its_place_in_the_file(string steps, string rows)
    {
        var (result, _) = Run(steps, "a 120");

        Assert.Equal(rows, Shape(result.Features[0].Scenarios[0].Steps));
    }

    [Fact]
    public void A_level_that_only_goes_up_is_listed_25_deep()
    {
        // A producer that counts a level up and never down. The report is written and drawn by recursion, so the tree it asked for
        // ended the process with a stack overflow and no report (F36). A level above 25 reads as 25.
        const int count = 2000;
        var steps = string.Join("; ", Enumerable.Range(0, count).Select(i => $"{new string('.', i)}S{i} {100 + i * 10}+8"));

        var (result, _) = Run(steps, "a 101");

        var rows = RowsOf(result.Features[0].Scenarios[0]);
        Assert.Equal(count, rows.Count);
        Assert.Equal(25, rows.Keys.Max(address => address.Count(c => c == '.')));
    }

    [Fact]
    public void A_call_made_25_levels_down_reads_its_whole_path()
    {
        var steps = string.Join("; ", Enumerable.Range(0, 26).Select(i => $"{new string('.', i)}S{i} {100 + i}+{200 - 2 * i}"));

        var (_, reports) = Run(steps, "deepest 150+2");

        Assert.Equal("/deepest=" + string.Join(".", Enumerable.Repeat("0", 26)), ReadsOfTheTest(reports));
    }

    [Theory]
    // Where the capture draws the bars the tests file's times can be placeholders, so an assertion is listed where it was before #240: under
    // the last top-level step before it in the order of their times, one with no time first, whatever its status or its place in the file.
    [InlineData("A 100+50; B 150+49; C* -; ?x 200", "C A B[✓ X]")]
    [InlineData("?x 90; C* -; A 100+50; B 150+50", "C[✓ X] A B")]
    [InlineData("A 100+50; ?x 90; U -; B 150+50", "U[✓ X] A B")]
    [InlineData("?x 150; A 100+50; B 150+50", "A[✓ X] B")]
    [InlineData("P 100+200; .A 100+50; .B 150+50; ?x 160", "P[A B ✓ X]")]
    public void Where_the_capture_draws_the_bars_an_assertion_is_listed_as_published(string steps, string rows)
    {
        var (result, _) = Run(steps, "a 120", [InteractionRecord.StepMarker(TestId, "a", At(100))]);

        Assert.Equal(rows, Shape(result.Features[0].Scenarios[0].Steps));
    }

    // ─── Phases (Q8) ───────────

    [Theory]
    // --phase-from-steps gives a call the phase of the step it reads. A step with no durationMs runs to the next step, but only
    // where the tests file draws the bars: where the capture draws them the file's times can be placeholders, and its last step
    // would give its phase to every call (F41).
    [InlineData("Given:a 100; When:b 200; Then:c 300", false, "/a", "/b /c")]
    [InlineData("Given:a 1; When:b 2; Then:c 3", true, "", "")]
    [InlineData("Given:a 100; When:b 200; Then:c 300", true, "", "")]
    [InlineData("Given:a 100+90; When:b 200+90; Then:c 300+90", true, "/a", "/b /c")]
    // A durationMs that measures nothing is none here too.
    [InlineData("Given:a 100+-1; When:b 200+1E+300; Then:c 300+-1", false, "/a", "/b /c")]
    [InlineData("Given:a 100+-1; When:b 200+90; Then:c 300+90", true, "", "/b /c")]
    [InlineData("Given:a 100+1E+300; When:b 200+90; Then:c 300+90", true, "", "/b /c")]
    // A negative level is the top level for a phase too.
    [InlineData("Given:a 100/-1+90; When:b 200/-1+90; Then:c 300/-1+90", false, "/a", "/b /c")]
    public void A_step_with_no_duration_gives_its_phase_where_the_tests_file_draws_the_bars(string steps, bool barsInCapture, string setup, string action)
    {
        InteractionRecord[] bars = barsInCapture
            ? [InteractionRecord.StepMarker(TestId, "a", At(100), "Given"), InteractionRecord.StepMarker(TestId, "b", At(200), "When"), InteractionRecord.StepMarker(TestId, "c", At(300), "Then")]
            : [];

        var (_, reports) = Run(steps, "a 110; b 210; c 310", bars, phaseFromSteps: true);

        Assert.Equal(setup, InPhase(reports, "Setup"));
        Assert.Equal(action, InPhase(reports, "Action"));
    }

    [Fact]
    public void A_calls_phase_is_the_phase_of_the_step_it_reads()
    {
        // Written in whole milliseconds, the call falls in the first step by its written time and in the second by the step it reads
        // (F45).
        var (_, reports) = Run("Given:a 100.1+9.9; When:b 110.4+50", "b 110+5", phaseFromSteps: true);

        Assert.Equal("/b=1", ReadsOfTheTest(reports));
        Assert.Equal("", InPhase(reports, "Setup"));
        Assert.Equal("/b", InPhase(reports, "Action"));
    }

    // ─── Any input ───────────

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Records_that_lack_any_field_in_any_order_still_give_a_report_with_every_row(int seed)
    {
        // 150 tests of steps, assertions and calls that lack a time, a duration or a half, share instants, nest at any level or are out of
        // order. A request with no time and a durationMs once ended the whole ingest.
        var random = new Random(seed);
        T Any<T>(params T[] of) => of[random.Next(of.Length)];
        double? Maybe(double ms) => random.NextDouble() < 0.8 ? ms : null;
        DateTimeOffset? When() => Maybe(Any(1, 1, 5, 50) * random.Next(12)) is { } ms ? At(ms) : null;
        List<TestRunRecord> records = [];
        List<InteractionRecord> calls = [];
        var rows = new Dictionary<string, List<string>>();
        for (var t = 0; t < 150; t++)
        {
            var id = $"t{t}";
            var own = Enumerable.Range(0, random.Next(14)).Select(i => random.NextDouble() < 0.8
                ? new TestRunRecord
                {
                    Event = "step", TestId = id, Text = $"s{i}", Keyword = Any(null, "Given", "When", "And"), Background = Any(null, null, null, (bool?)true), Status = "passed",
                    Level = Any<int?>(null, 0, 0, 1, 1, 2, 3, -1, 7, 40), Timestamp = When(), DurationMs = Maybe(Any(0, 0, 1, 5, 20.5, 100, -1, 1E+12, 1E+300, -1E+300)),
                }
                : new TestRunRecord { Event = "assertion", TestId = id, Text = $"x{i}", Status = Any("passed", "failed"), Timestamp = When() }).ToArray();
            rows[id] = [.. own.Select(record => Plain(record.Text)).Order()];
            if (random.NextDouble() < 0.3)
                random.Shuffle(own);
            records.AddRange([new() { Event = "start", TestId = id, TestName = id, Feature = "F" }, .. own,
                new() { Event = "end", TestId = id, Status = "passed", Timestamp = When(), DurationMs = Any<double?>(null, 5, -1, 1E+300, -1E+300) }]);
            for (var c = 0; c < random.Next(8); c++)
            {
                var (pair, asked) = ($"{id}-{Any(c, c, c, 0)}", When());
                InteractionRecord Half(string type) => new()
                {
                    Type = type, Method = "GET", Uri = $"http://svc/{pair}", ServiceName = "svc", CallerName = "caller", TestId = id, RequestResponseId = pair,
                    Timestamp = type == "Request" ? asked : When(), DurationMs = Maybe(Any(0, 5, 40, -1, 1E+300, -1E+300)), StatusCode = type == "Response" ? "200" : null,
                };

                calls.AddRange(random.NextDouble() switch { < 0.1 => [Half("Request")], < 0.2 => [Half("Response")], < 0.3 => [Half("Response"), Half("Request")], _ => [Half("Request"), Half("Response")] });
            }
        }

        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = calls, TestRecords = records, Options = Options(_dir, "any"), PhaseFromSteps = seed % 2 == 0, CallTreeOrdering = seed % 3 != 0,
        });

        Assert.True(result.Generated);
        Assert.DoesNotContain(result.Diagnostics, entry => entry.Kind == DiagnosticKind.OutputFailure);
        foreach (var scenario in result.Features.SelectMany(f => f.Scenarios))
            Assert.Equal(rows[scenario.Id], RowsOf(scenario).Values.Select(row => Plain(row.Text)).Order());
    }

    // ─── Helpers ───────────

    private static DateTimeOffset At(double ms) => T0.AddTicks((long)Math.Round(ms * TimeSpan.TicksPerMillisecond));

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    private static DateTimeOffset? Time(string text) => text == "-" ? null : At(Number(text));

    private static IEnumerable<string> Parts(string text) => text.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static TestRunRecord Record(string text)
    {
        var (name, times) = (text[..text.IndexOf(' ')], text[(text.IndexOf(' ') + 1)..].Split('+', 2));
        if (name.StartsWith('?'))
            return new TestRunRecord { Event = "assertion", TestId = TestId, Text = name[1..], Status = "passed", Timestamp = Time(times[0]) };

        var level = name.TakeWhile(c => c == '.').Count();
        var said = name[level..].TrimStart('~').TrimEnd('*').Split(':');
        // "100/-1" is a start and a level of its own.
        int? levelSaid = times[0].Split('/') is [_, var own] ? int.Parse(own, CultureInfo.InvariantCulture) : null;
        times[0] = times[0].Split('/')[0];
        return new TestRunRecord
        {
            Event = "step", TestId = TestId, Text = said[^1], Keyword = said.Length > 1 ? said[0] : null, Level = levelSaid ?? level, Status = name.EndsWith('*') ? "skipped" : "passed",
            Background = name[level] == '~' ? true : null, Timestamp = Time(times[0]),
            DurationMs = times.Length > 1 ? Number(times[1]) : null,
        };
    }

    private static IEnumerable<InteractionRecord> Call(string text)
    {
        var (name, times) = (text[..text.IndexOf(' ')], text[(text.IndexOf(' ') + 1)..].TrimEnd('!').Split('+'));
        InteractionRecord Half(string type, double at) => new()
        {
            Type = type, Method = "GET", Uri = "http://svc/" + name, ServiceName = "svc", CallerName = "caller", TestId = TestId,
            RequestResponseId = name, Timestamp = At(at), StatusCode = type == "Response" ? "200" : null,
        };

        yield return Half("Request", Number(times[0]));
        if (!text.EndsWith('!'))
            yield return Half("Response", Number(times[0]) + (times.Length > 1 ? Number(times[1]) : 5));
    }

    /// <summary>A user action, <c>open 100+50</c>.</summary>
    private static InteractionRecord Action(string text)
    {
        var (name, times) = (text[..text.IndexOf(' ')], text[(text.IndexOf(' ') + 1)..].Split('+'));
        return new InteractionRecord
        {
            Kind = InteractionRecord.Kinds.Ui, Type = "Request", Method = "Click", Uri = "http://web/" + name, ServiceName = "web", CallerName = "User", TestId = TestId,
            Timestamp = At(Number(times[0])), DurationMs = Number(times[1]),
        };
    }

    private (IngestResult Result, string Reports) Ingest(string name)
    {
        var request = RequestFor(name, _dir);
        var result = IngestPipeline.Run(request);
        Assert.True(result.Generated);
        return (result, request.Options!.ReportsFolderPath!);
    }

    private (IngestResult Result, string Reports) Run(string steps, string calls, InteractionRecord[]? alsoCaptured = null, bool phaseFromSteps = false,
        bool callTreeOrder = true, string? otherTest = null)
    {
        var options = Options(_dir, Guid.NewGuid().ToString("N"));
        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = [.. alsoCaptured ?? [], .. Parts(calls).SelectMany(Call)],
            TestRecords =
            [
                new TestRunRecord { Event = "start", TestId = TestId, TestName = "steps", Feature = "F", Timestamp = T0 },
                .. Parts(steps).Select(Record),
                new TestRunRecord { Event = "end", TestId = TestId, Status = "passed", Timestamp = At(60_000) },
                .. otherTest is null ? [] : Parts(otherTest).Select(step => Record(step) with { TestId = "other" }),
            ],
            Options = options,
            PhaseFromSteps = phaseFromSteps,
            CallTreeOrdering = callTreeOrder,
        });

        Assert.True(result.Generated);
        return (result, options.ReportsFolderPath!);
    }

    private static string ReadsOfTheTest(string reports) => Assert.Single(Reads(reports))["s0 ".Length..];

    private static string InPhase(string reports, string phase) => string.Join(" ",
        Items(["interactions", reports, "s0", "--phase", phase]).Select(call => new Uri(call.GetProperty("uri").GetString()!).AbsolutePath).Distinct());

    private static int Line(string[] lines, string text) => Array.FindIndex(lines, line => line.Contains(text, StringComparison.OrdinalIgnoreCase));

    private static int Bar(string[] lines, string text) => Array.FindIndex(lines, line => Bars([line]) is [var bar] && bar == text);

    /// <summary>A name as the truth writes it: letters and digits alone, without a leading keyword.</summary>
    private static string Plain(string? text) =>
        Regex.Replace(Regex.Replace((text ?? "").ToLowerInvariant(), "[^a-z0-9]+", " ").Trim(), "^(given|when|then|and|but) ", "");
}
