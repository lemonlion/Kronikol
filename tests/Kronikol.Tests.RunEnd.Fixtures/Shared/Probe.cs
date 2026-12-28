using Kronikol;

/// <summary>What the lane asks of a suite, from the environment, so one build serves every fact.</summary>
public static class Probe
{
    public static bool Fail => Asked("FAIL") == "1";

    public static ReportConfigurationOptions Options => new()
    {
        SpecificationsTitle = "Run end",
        // A folder a run, so the runs of one build do not write over each other.
        ReportsFolderPath = Path.Combine(Asked("REPORTS") ?? "Reports", Asked("REPORTS_EACH") == "1" ? typeof(Probe).Assembly.GetName().Name! : ""),
        WriteCiSummary = Asked("SUMMARY") == "1",
        PublishCiArtifacts = Asked("UPLOAD") == "1",
    };

    private static string? Asked(string name) => Environment.GetEnvironmentVariable("RUN_END_" + name);
}
