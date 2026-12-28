public static class Probe
{
    public static bool Fail => Environment.GetEnvironmentVariable("PROBE_FAIL") == "1";
    public static Kronikol.ReportConfigurationOptions Options => new()
    {
        SpecificationsTitle = "Probe", WriteCiSummary = Environment.GetEnvironmentVariable("PROBE_SUMMARY") == "1", PublishCiArtifacts = Environment.GetEnvironmentVariable("PROBE_UPLOAD") == "1"
    };
}
