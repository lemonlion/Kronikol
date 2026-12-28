namespace Kronikol.Reports;

/// <summary>
/// Posts summary markdown where the CI shows it: GitHub Actions' job summary, which is a file the runner reads, or a
/// section on an Azure DevOps build's page, which is a file handed to the agent with a logging command on stdout.
/// </summary>
public static class CiSummaryWriter
{
    /// <summary>
    /// Posts <paramref name="markdown"/> to the CI this process runs on. On Azure DevOps the section is named for the test
    /// project, and nothing is posted where the agent's own temp folder (<c>AGENT_TEMPDIRECTORY</c>) is not here, since the
    /// agent fails the step over a file it cannot see; <see cref="Console.Error"/> then says so.
    /// </summary>
    public static void Write(string markdown, CiEnvironment environment)
    {
        var handoff = environment == CiEnvironment.AzureDevOps
            ? AzureDevOpsHandoff.ForRun(Environment.GetEnvironmentVariable, AzureDevOpsHandoff.TitleOfThisRun(RunSuite.Current), section: true, upload: null, RunEndOutput.Current.PrintsIn)
            : null;
        if (handoff?.NotApplied is { } problem)
            Console.Error.WriteLine(RunEndOutput.BreakCommands(problem));
        Write(markdown, environment, Environment.GetEnvironmentVariable, File.AppendAllText, RunEndOutput.Current.Command, handoff);
    }

    internal static void Write(
        string markdown,
        CiEnvironment environment,
        Func<string, string?> getEnvVar,
        Action<string, string> appendFile,
        Action<string> command,
        AzureDevOpsHandoff? handoff)
    {
        switch (environment)
        {
            case CiEnvironment.GitHubActions:
            {
                var summaryPath = getEnvVar("GITHUB_STEP_SUMMARY");
                if (string.IsNullOrEmpty(summaryPath)) return;
                appendFile(summaryPath, markdown);
                break;
            }
            case CiEnvironment.AzureDevOps:
                handoff?.Post(markdown, command);
                break;
            case CiEnvironment.None:
            default:
                break;
        }
    }
}
