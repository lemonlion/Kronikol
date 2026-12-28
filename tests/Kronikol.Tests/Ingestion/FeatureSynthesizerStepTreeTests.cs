using Kronikol.Ingestion;
using Kronikol.Reports;

namespace Kronikol.Tests.Ingestion;

/// <summary>
/// #240 (plans/INGEST_STEP_TREE_PLAN.md 6.1): the public <see cref="FeatureSynthesizer.BuildStepTree"/> builds the tree from
/// <c>level</c> as a depth, in start order, from records given in the file's order. It kept one pointer, the last top-level
/// step, and put every record with a level above 0 under it, so a grandchild was listed as a child.
/// </summary>
// With the classes that set StepCollector.Options, which places assertions.
[Collection("DiagramsFetcher")]
public class FeatureSynthesizerStepTreeTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 8, 10, 0, 0, TimeSpan.Zero);

    private static TestRunRecord Step(string text, double? seconds, int? level = null, double? ms = null) => new()
    {
        Event = "step", TestId = "t", Text = text, Level = level, Status = "passed", DurationMs = ms,
        Timestamp = seconds is { } s ? T0.AddSeconds(s) : null,
    };

    /// <summary>Each row as its text, its sub-steps in brackets.</summary>
    private static string Shape(IEnumerable<ScenarioStep>? steps) =>
        string.Join(" ", (steps ?? []).Select(s => s.SubSteps is { Length: > 0 } subs ? $"{s.Text}[{Shape(subs)}]" : s.Text));

    [Fact]
    public void A_step_at_a_level_closes_every_open_step_at_that_level_or_deeper()
    {
        var tree = FeatureSynthesizer.BuildStepTree(
        [
            Step("Parent", 1, ms: 5000), Step("Child", 2, level: 1, ms: 2000), Step("Grandchild", 2.5, level: 2, ms: 500),
            Step("Sibling", 4, level: 1, ms: 1000), Step("Next", 7, ms: 1000),
        ]);

        Assert.Equal("Parent[Child[Grandchild] Sibling] Next", Shape(tree));
    }

    [Fact]
    public void A_child_written_before_its_parent_in_the_parents_millisecond_goes_under_it()
    {
        // A producer that writes each step as it ends writes a child first; the level breaks the tie (probe K, F6).
        var tree = FeatureSynthesizer.BuildStepTree(
        [
            Step("First child", 1, level: 1, ms: 1000), Step("Second child", 3, level: 1, ms: 1000), Step("Parent", 1, ms: 4000),
            Step("Next", 6, ms: 1000),
        ]);

        Assert.Equal("Parent[First child Second child] Next", Shape(tree));
    }

    [Fact]
    public void What_one_test_shows_of_the_files_order_holds_for_every_test_of_a_build()
    {
        // The child begins in the millisecond "First" ends in and "Second" begins in. The other test, whose child is written before its
        // parent, shows that the file writes steps as they end, so the child is the step's written after it (F42).
        var other = new[] { Step("Its child", 1, level: 1, ms: 20), Step("Its parent", 1, ms: 30) }.Select(step => step with { TestId = "u" });

        var built = FeatureSynthesizer.Build([Step("First", 1, ms: 1000), Step("Child", 2, level: 1, ms: 40), Step("Second", 2, ms: 1000), .. other], []);

        Assert.Equal("First Second[Child]", Shape(built.Features.SelectMany(f => f.Scenarios).Single(s => s.Id == "t").Steps));
    }

    [Fact]
    public void Records_given_newest_first_are_read_as_sorted_by_time()
    {
        // As a log store can return them. The order given still says which step the child, begun as one ended and the next began, is under.
        TestRunRecord[] newestFirst = [Step("Child", 2, level: 1, ms: 0), Step("Second", 2, ms: 1000), Step("First", 1, ms: 1000)];

        Assert.Equal("First[Child] Second", Shape(FeatureSynthesizer.BuildStepTree(newestFirst)));
        Assert.Equal("First[Child] Second", Shape(FeatureSynthesizer.Build(newestFirst, []).Features[0].Scenarios[0].Steps));
    }

    [Fact]
    public void A_record_with_no_time_keeps_its_place_in_the_file()
    {
        // It was sorted first, so an untimed child became a row and every later row's number moved (probe E, F5).
        var tree = FeatureSynthesizer.BuildStepTree([Step("Parent", 1, ms: 4000), Step("Untimed child", null, level: 1), Step("Next", 6, ms: 1000)]);

        Assert.Equal("Parent[Untimed child] Next", Shape(tree));
    }

    [Fact]
    public void An_assertion_goes_under_the_step_whose_window_holds_its_time()
    {
        // Q4: where a call made at its time reads, as the wiki's "a sub-step of the enclosing step" says. It went under the last
        // top-level step.
        var assertion = new TestRunRecord { Event = "assertion", TestId = "t", Text = "the child holds", Status = "passed", Timestamp = T0.AddSeconds(2.5) };

        var tree = FeatureSynthesizer.BuildStepTree([Step("Parent", 1, ms: 5000), Step("Child", 2, level: 1, ms: 1000), assertion, Step("Next", 7, ms: 1000)]);

        var child = Assert.Single(tree![0].SubSteps!);
        Assert.Equal("Child", child.Text);
        Assert.Single(child.SubSteps!);
        Assert.Contains("the child holds", child.SubSteps![0].Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void An_assertion_made_while_top_level_steps_ran_at_once_keeps_the_last_top_level_step()
    {
        // Q4's exception: where two top-level steps both hold its time, nothing better than today's place is known.
        var assertion = new TestRunRecord { Event = "assertion", TestId = "t", Text = "both ran", Status = "passed", Timestamp = T0.AddSeconds(3) };

        var tree = FeatureSynthesizer.BuildStepTree([Step("First", 1, ms: 3000), Step("Second", 2, ms: 3000), assertion]);

        Assert.Null(tree![0].SubSteps);
        Assert.Contains("both ran", Assert.Single(tree[1].SubSteps!).Text, StringComparison.OrdinalIgnoreCase);
    }
}
