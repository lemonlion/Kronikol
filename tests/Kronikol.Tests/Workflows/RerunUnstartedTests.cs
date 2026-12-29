using System.Text;
using System.Text.RegularExpressions;
using Kronikol.Tests.Templates;
using Kronikol.Tests.Tool;

namespace Kronikol.Tests.Workflows;

/// <summary>
/// GitHub gives a job up when it finds no machine for it, or loses the machine under it, and the run is red with nothing wrong in
/// the commit. These facts hold <c>rerun-unstarted.sh</c> to running such a run again, and to leaving every other as it is. They run
/// the script itself, with <c>gh</c> standing in.
/// </summary>
public sealed class RerunUnstartedTests : IDisposable
{
    private const string NoMachine = "The job was not acquired by Runner of type hosted even after multiple attempts";
    private const string Lost = "The hosted runner lost communication with the server. Anything in your workflow that terminates the runner process, starves it for CPU/Memory, or blocks its network access can cause this error.";
    private const string LostJob = "7\tfailure\t15\tAdapter Tests\n";
    private const string Again = "gh run rerun 100 --failed --repo o/r";
    private const string Unstarted = "7\tcancelled\t0\tTemplate Actions (macOS)\n";

    /// <summary>Read by bash before the script (<c>BASH_ENV</c>). It answers what the script's own <c>--jq</c> would have left.</summary>
    private const string StandIn = """
        gh() {
          { printf 'gh'; printf ' %q' "$@"; echo; } >> "$CALLS"
          case "$*" in
            "run rerun "*) ;;
            *"/attempts/"*) printf '%s' "$JOBS" ;;
            *"/annotations"*) echo "$NOTE" ;;
            *"/pulls"*) echo "$OPEN" ;;
            *"/workflows/"*) echo "$NEWEST" ;;
            *"/actions/runs/100 "*) printf '55\t40\t%s\to:fix/a-branch\t.github/workflows/a.yml\tfix/a-branch\n' "$EVENT" ;;
            *) echo "not asked for in these facts: $*" >&2; return 1 ;;
          esac
        }
        """;

    private readonly string _workspace = Directory.CreateTempSubdirectory("kronikol-rerun").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_workspace, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    [Theory]
    [InlineData("push", 0)]
    [InlineData("pull_request", 1)]
    [InlineData("workflow_dispatch", 0)]
    public void A_run_is_run_again_when_all_it_lacked_was_a_machine(string on, int openPullRequests)
    {
        var ran = Rerun(Unstarted, on: on, open: openPullRequests);

        Assert.True(ran.ExitCode == 0, ran.Output);
        Assert.Contains(Again, ran.Calls);
    }

    [Theory]
    [InlineData(Unstarted + "8\tfailure\t9\tCore Tests\n", NoMachine)] // something else failed too
    [InlineData("7\tcancelled\t0\tTemplate Actions (macOS)\n", "The operation was canceled.")] // somebody pressed Cancel
    [InlineData("7\tcancelled\t4\tTemplate Actions (macOS)\n", NoMachine)] // it had started
    [InlineData("", NoMachine)]
    public void Any_other_run_is_left_as_it_is(string jobs, string note)
    {
        var ran = Rerun(jobs, note);

        Assert.True(ran.ExitCode == 0, ran.Output);
        Assert.DoesNotContain(Again, ran.Calls);
    }

    /// <summary>Two of the 260 jobs that failed between 2026-10-01 and 2026-12-28. Tests that use a machine up lose it too, so this is not tried for a day.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void A_run_whose_machine_was_lost_is_run_again_twice(int attempt, bool again)
    {
        var ran = Rerun(LostJob, Lost, attempt: attempt);

        Assert.True(ran.ExitCode == 0, ran.Output);
        Assert.Equal(again, ran.Calls.Contains(Again));
    }

    /// <summary>
    /// In a workflow whose runs cancel the one before (<c>macos.yml</c>, the history action's lane) an old run started again would
    /// cancel the newest one of its branch. CI's runs do not, and main has a newer one within the hour, so there the old one is run.
    /// </summary>
    [Theory]
    [InlineData("concurrency:\n  group: a\n  cancel-in-progress: true\n", 41, false)]
    [InlineData("concurrency:\n  group: a\n  cancel-in-progress: true\n", 40, true)]
    [InlineData("jobs:\n", 41, true)]
    public void An_old_run_is_left_where_it_would_cancel_the_newest(string workflow, int newest, bool again)
    {
        var ran = Rerun(Unstarted, newest: newest, workflow: workflow);

        Assert.True(ran.ExitCode == 0, ran.Output);
        Assert.Equal(again, ran.Calls.Contains(Again));
        // of the same workflow and the same branch, whatever characters its name has
        Assert.All(ran.Calls.Where(call => call.Contains("/actions/workflows/", StringComparison.Ordinal)), call =>
        {
            Assert.Contains("/actions/workflows/55/runs", call, StringComparison.Ordinal);
            Assert.Contains("branch=fix/a-branch", call, StringComparison.Ordinal);
        });
    }

    /// <summary>The script reads that from the workflow's file, which its own checkout has to hold.</summary>
    [Fact]
    public void The_script_has_the_workflows_to_read()
    {
        var workflow = File.ReadAllText(Path.Combine(BuiltTool.RepoRoot, ".github", "workflows", "rerun-unstarted.yml"));

        Assert.Matches(@"sparse-checkout: \|\s+\.github/scripts\s+\.github/workflows\s", workflow);
    }

    /// <summary>The account waits for few macOS machines at a time, and a pull request that is closed would hold one of its places.</summary>
    [Fact]
    public void A_closed_pull_requests_run_is_left_as_it_is()
    {
        var ran = Rerun(Unstarted, on: "pull_request", open: 0);

        Assert.True(ran.ExitCode == 0, ran.Output);
        Assert.DoesNotContain(Again, ran.Calls);
    }

    /// <summary>
    /// On 2026-12-28 one job was given up three times running, after 71, 55 and 57 minutes, and was waiting a fourth time five and a
    /// half hours after its first. Five attempts do not outlast such a day.
    /// </summary>
    [Fact]
    public void A_run_is_tried_for_a_day()
    {
        var workflow = File.ReadAllText(Path.Combine(BuiltTool.RepoRoot, ".github", "workflows", "rerun-unstarted.yml"));

        var limit = Assert.Single(Regex.Matches(workflow, @"run_attempt < (\d+)"));
        Assert.InRange(int.Parse(limit.Groups[1].Value), 20, 50); // GitHub takes no more than 50
    }

    private (int ExitCode, string Output, IReadOnlyList<string> Calls) Rerun(string jobs, string note = NoMachine, string on = "push", int newest = 40, int open = 0, int attempt = 1, string workflow = "jobs:\n")
    {
        Assert.SkipWhen(!BashProbe.IsAvailable, "bash not available");
        var standIn = Path.Combine(_workspace, "stand-in.sh");
        File.WriteAllText(standIn, StandIn.ReplaceLineEndings("\n"), new UTF8Encoding(false));
        var calls = Path.Combine(_workspace, "calls.txt");
        File.WriteAllText(calls, "");

        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(_workspace, ".github", "workflows")).FullName, "a.yml"), workflow);

        var environment = ChildProcess.BaseEnvironment(_workspace, _workspace, Path.Combine(_workspace, "gitconfig"));
        environment["PATH"] = string.Join(Path.PathSeparator, ChildProcess.SystemPath());
        environment["BASH_ENV"] = ChildProcess.Slashes(standIn);
        environment["CALLS"] = ChildProcess.Slashes(calls);
        environment["REPOSITORY"] = "o/r";
        environment["JOBS"] = jobs;
        environment["NOTE"] = note;
        environment["EVENT"] = on;
        environment["NEWEST"] = newest.ToString();
        environment["OPEN"] = open.ToString();

        var script = ChildProcess.Slashes(Path.Combine(BuiltTool.RepoRoot, ".github", "scripts", "rerun-unstarted.sh"));
        var result = ChildProcess.Run(BashProbe.Executable!, [script, "100", attempt.ToString()], environment, _workspace);
        return (result.ExitCode, (result.Stdout + result.Stderr).ReplaceLineEndings("\n"), File.ReadAllLines(calls));
    }
}
