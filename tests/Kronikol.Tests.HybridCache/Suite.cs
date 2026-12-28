namespace Kronikol.Tests.HybridCaching;

/// <summary>
/// Stands in for a test framework, which knows its running test and that test's step by the flow it runs them in: asked for
/// the test in any other flow, it throws, as the real ones do or answer nothing.
/// </summary>
internal static class Suite
{
    private static readonly AsyncLocal<string?> RunningTest = new();
    private static readonly AsyncLocal<string?> RunningStepType = new();

    /// <summary>Runs the rest of this flow as the test <paramref name="id"/>.</summary>
    public static void Run(string id) => RunningTest.Value = id;

    /// <summary>Runs the rest of this flow in a step of this type.</summary>
    public static void Step(string type) => RunningStepType.Value = type;

    public static string NameOf(string id) => "Test " + id;

    /// <summary>The suite's <c>CurrentTestInfoFetcher</c>.</summary>
    public static (string Name, string Id) CurrentTest() => (NameOf(CurrentTestId()), CurrentTestId());

    /// <summary>The suite's <c>Track.TestIdResolver</c>.</summary>
    public static string CurrentTestId() => RunningTest.Value ?? throw new InvalidOperationException("No test runs in this flow.");

    /// <summary>The suite's <c>CurrentStepTypeFetcher</c>.</summary>
    public static string? CurrentStepType() => RunningStepType.Value;
}
