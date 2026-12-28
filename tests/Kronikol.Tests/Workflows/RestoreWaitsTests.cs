using System.Text;
using System.Text.RegularExpressions;
using Kronikol.Tests.Templates;
using Kronikol.Tests.Tool;
using YamlDotNet.RepresentationModel;

namespace Kronikol.Tests.Workflows;

/// <summary>
/// The test projects take the newest release of each client, and the packages of one release reach nuget.org's lists one at a time.
/// On 2026-12-28 AWSSDK.SQS was listed seven minutes before the AWSSDK.Core it asks for: CI run 52357177211 failed at SQS with NU1102,
/// and the nine projects after it and every floor run went untested. These facts hold <c>restore.sh</c> to waiting for such a version
/// and for nothing else, the workflows to restoring the test projects through it, and each loop over projects to going on past one
/// that fails. They run the steps of <c>ci.yml</c> themselves, with <c>dotnet</c> and <c>sleep</c> standing in.
/// </summary>
public sealed class RestoreWaitsTests : IDisposable
{
    private const string Script = ".github/scripts/restore.sh";

    /// <summary>What the run above got from NuGet.</summary>
    private const string Unlisted = "/home/runner/work/Kronikol/Kronikol/tests/Kronikol.Tests.SQS/Kronikol.Tests.SQS.csproj : error NU1102: Unable to find package AWSSDK.Core with version (>= 4.1.100.4 && < 5.0.0)";

    private const string NoFeed = "error NU1301: Unable to load the service index for source https://api.nuget.org/v3/index.json.";
    private const string Clear = "dotnet nuget locals http-cache --clear";

    /// <summary>
    /// The commands the scripts call, in a file bash reads before any script it runs (<c>BASH_ENV</c>), a script started by a script
    /// included. Each call is noted. A restore of the project UNLISTED names fails the first TIMES times, and says what SAYS holds;
    /// anything else done to the project BROKEN names fails.
    /// </summary>
    private const string StandIns = """
        dotnet() {
          { printf 'dotnet'; printf ' %q' "$@"; echo; } >> "$CALLS"
          if [ "$1" = restore ]; then
            if [ -n "$UNLISTED" ] && [[ "$2" == *"$UNLISTED"* ]] && [ "$(grep -c "^dotnet restore [^ ]*$UNLISTED" "$CALLS")" -le "$TIMES" ]; then
              echo "$SAYS"
              return 1
            fi
          elif [ -n "$BROKEN" ] && [[ "$*" == *"$BROKEN"* ]]; then
            return 1
          fi
          echo "dotnet $1 passed"
        }
        sleep() { echo "sleep $1" >> "$CALLS"; }
        """;

    private readonly string _workspace = Directory.CreateTempSubdirectory("kronikol-restore").FullName;

    /// <summary>Windows can hold a folder for a moment after the last process that ran in it; one left behind says nothing about a fact.</summary>
    public void Dispose()
    {
        try { Directory.Delete(_workspace, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    [Theory]
    [InlineData(Unlisted, "AWSSDK.Core")]
    [InlineData("error NU1101: Unable to find package Kronikol.New. No packages exist with this id in source(s): nuget.org", "Kronikol.New")]
    [InlineData("error NU1103: Unable to find a stable package Kronikol.New with version (>= 5.0.0)", "Kronikol.New")]
    public void A_version_nuget_org_does_not_list_yet_is_waited_for(string says, string package)
    {
        var ran = Restore(["tests/Kronikol.Tests.SQS"], unlisted: "SQS", times: 2, says: says);

        Assert.Equal(0, ran.ExitCode);
        // at once, in case the list was NuGet's own copy of an older one, and then every two minutes; the copy goes each time
        Assert.Equal(
        [
            "dotnet restore tests/Kronikol.Tests.SQS",
            "sleep 0", Clear, "dotnet restore tests/Kronikol.Tests.SQS",
            "sleep 120", Clear, "dotnet restore tests/Kronikol.Tests.SQS"
        ], ran.Calls);
        // the log holds what NuGet said, and a note on the run names the package
        Assert.Contains(says, ran.Output);
        Assert.Contains(ran.Output.Split('\n'), line => line.StartsWith("::warning::NU110", StringComparison.Ordinal) && line.Contains(package, StringComparison.Ordinal));
    }

    [Fact]
    public void A_version_that_never_comes_fails_the_restore_after_ten_minutes()
    {
        var ran = Restore(["tests/Kronikol.Tests.SQS"], unlisted: "SQS");

        Assert.NotEqual(0, ran.ExitCode);
        Assert.Equal(7, ran.Calls.Count(call => call.StartsWith("dotnet restore ", StringComparison.Ordinal)));
        Assert.Equal(600, ran.Calls.Where(call => call.StartsWith("sleep ", StringComparison.Ordinal)).Sum(call => int.Parse(call["sleep ".Length..])));
    }

    /// <summary>
    /// Five test projects ask for AWSSDK.Core. At ten minutes each the job would reach its limit of an hour and be cancelled, with no
    /// word of which had failed.
    /// </summary>
    [Fact]
    public void A_version_that_never_came_is_not_waited_for_again_in_the_same_job()
    {
        Restore(["tests/Kronikol.Tests.S3"], unlisted: "S3");
        var ran = Restore(["tests/Kronikol.Tests.SQS"], unlisted: "SQS");

        Assert.NotEqual(0, ran.ExitCode);
        // tried again at once all the same, in case NuGet's copy of a list was old
        Assert.Equal(["dotnet restore tests/Kronikol.Tests.SQS", "sleep 0", Clear, "dotnet restore tests/Kronikol.Tests.SQS"], ran.Calls);
    }

    [Theory]
    [InlineData(NoFeed)]
    [InlineData("error NU1605: Detected package downgrade: Confluent.Kafka from 2.12.0 to 2.11.1. Reference the package directly from the project to select a different version.")]
    [InlineData("error MSB4025: The project file could not be loaded.")]
    [InlineData("")]
    public void Any_other_failure_stands(string says)
    {
        var ran = Restore(["tests/Kronikol.Tests.SQS"], unlisted: "SQS", says: says);

        Assert.NotEqual(0, ran.ExitCode);
        Assert.Equal(["dotnet restore tests/Kronikol.Tests.SQS"], ran.Calls);
        Assert.DoesNotContain("::warning::", ran.Output);
    }

    [Fact]
    public void What_the_script_is_given_reaches_dotnet_restore_as_it_is()
    {
        var ran = Restore(["tests/A folder", "-p:FloorRun=true"]);

        Assert.Equal(0, ran.ExitCode);
        Assert.Equal([@"dotnet restore tests/A\ folder -p:FloorRun=true"], ran.Calls);
    }

    [Theory]
    [InlineData("Build & Test", "test", true)]
    [InlineData("Build & Test (auto-discovered remainder)", "test", true)]
    [InlineData("Build & Test (Microsoft.Testing.Platform)", "run --project", false)]
    public void A_project_that_fails_does_not_hide_the_ones_after_it(string step, string verb, bool floors)
    {
        // A cannot be restored, and B's tests fail
        var ran = RunStep(step, unrestored: "Tests.A", broken: "Tests.B");

        Assert.NotEqual(0, ran.ExitCode);
        Assert.Equal(["B", "C"], Tested(ran, verb, floor: false));
        Assert.Equal(floors ? ["C"] : [], Tested(ran, verb, floor: true));
        var named = Assert.Single(ran.Output.Split('\n'), line => line.StartsWith("::error::", StringComparison.Ordinal));
        Assert.Equal(floors ? ["A", "B", "A (floor)"] : ["A", "B"], Regex.Matches(named, @"Kronikol\.Tests\.([A-C](?: \(floor\))?)").Select(match => match.Groups[1].Value));
    }

    [Theory]
    [InlineData("Build & Test", "test", true)]
    [InlineData("Build & Test (auto-discovered remainder)", "test", true)]
    [InlineData("Build & Test (Microsoft.Testing.Platform)", "run --project", false)]
    public void A_step_passes_when_every_project_does(string step, string verb, bool floors)
    {
        var ran = RunStep(step);

        Assert.True(ran.ExitCode == 0, ran.Output);
        Assert.DoesNotContain("::error::", ran.Output);
        Assert.Equal(["A", "B", "C"], Tested(ran, verb, floor: false));
        // A and C name the switch, so each runs again on its floor
        Assert.Equal(floors ? ["A", "C"] : [], Tested(ran, verb, floor: true));
    }

    /// <summary>
    /// <c>dotnet test</c>, <c>build</c> and <c>run</c> each restore first, and stop at a version that is not there, so each says that
    /// it is not to and has the script before it. <c>release.slnf</c> is restored plainly: none of its projects floats a version
    /// (<c>FloorLedgerTests</c>).
    /// </summary>
    [Theory]
    [InlineData("ci.yml")]
    [InlineData("macos.yml")]
    [InlineData("release.yml")]
    public void Only_the_script_restores_a_test_project(string file)
    {
        const string target = @"(?:--project )?(?<target>""[^""]*""|\$\{\{[^}]*\}\}|[^\s""]+)";
        var seen = 0;
        var wrong = new List<string>();
        foreach (var lines in Jobs(file))
        {
            for (var i = 0; i < lines.Count; i++)
            {
                var command = Regex.Match(lines[i], $@"\bdotnet (?:test|build|run) {target}");
                if (!command.Success)
                    continue;
                seen++;
                var project = command.Groups["target"].Value;
                var floor = lines[i].Contains("-p:FloorRun=true", StringComparison.Ordinal) ? " -p:FloorRun=true" : "";
                var restored = lines.Take(i).Any(line =>
                    Regex.IsMatch(line, $@"\bbash {Regex.Escape($"{Script} {project}{floor}")}(?=$| (?!-p:FloorRun))")
                    || (project == "release.slnf" && line == "dotnet restore release.slnf"));
                if (!restored || !Regex.IsMatch(lines[i], "--no-(restore|build)"))
                    wrong.Add(lines[i]);
            }
        }

        Assert.True(seen > 0, $"{file} tests nothing");
        Assert.True(wrong.Count == 0, $"{file} restores outside {Script}, or not before:\n" + string.Join("\n", wrong));
    }

    /// <summary>The projects a step tested, in order, each by its letter; each after its own restore, and told not to restore again.</summary>
    private static List<string> Tested(Ran ran, string verb, bool floor)
    {
        var tested = new List<string>();
        for (var i = 0; i < ran.Calls.Count; i++)
        {
            var call = ran.Calls[i];
            var name = Regex.Match(call, $@"^dotnet {verb} (?<project>\S*Kronikol\.Tests\.(?<letter>[A-C])/?) ");
            if (!name.Success || call.Contains("-p:FloorRun=true", StringComparison.Ordinal) != floor)
                continue;
            Assert.Contains("--no-restore", call);
            Assert.Contains($"dotnet restore {name.Groups["project"].Value}{(floor ? " -p:FloorRun=true" : "")}", ran.Calls.Take(i));
            tested.Add(name.Groups["letter"].Value);
        }

        return tested;
    }

    private Ran Restore(string[] arguments, string unlisted = "", int times = 99, string says = Unlisted) =>
        Bash([Slashes(Path.Combine(BuiltTool.RepoRoot, Script)), .. arguments], unlisted, times, says);

    /// <summary>One step of CI's test job, on three projects of which A and C run on their floor too.</summary>
    private Ran RunStep(string name, string unrestored = "", string broken = "")
    {
        foreach (var letter in "ABC")
        {
            var project = Directory.CreateDirectory(Path.Combine(_workspace, "tests", "Kronikol.Tests." + letter)).FullName;
            File.WriteAllText(Path.Combine(project, $"Kronikol.Tests.{letter}.csproj"), letter is 'A' or 'C' ? "<Project Condition=\"'$(FloorRun)' != 'true'\" />" : "<Project />");
        }

        var scripts = Directory.CreateDirectory(Path.Combine(_workspace, ".github", "scripts")).FullName;
        if (File.Exists(Path.Combine(BuiltTool.RepoRoot, Script)))
            File.Copy(Path.Combine(BuiltTool.RepoRoot, Script), Path.Combine(scripts, "restore.sh"));

        var job = (YamlMappingNode)((YamlMappingNode)Root("ci.yml")["jobs"])["test"];
        var step = ((YamlSequenceNode)job["steps"]).Cast<YamlMappingNode>().Single(s => Scalar(s, "name") == name);
        var run = WorkflowExpression.Interpolate(Scalar(step, "run")!,
            path => path == "matrix.projects" ? string.Join(' ', "ABC".Select(letter => "tests/Kronikol.Tests." + letter)) : null);
        var file = Path.Combine(_workspace, "step.sh");
        File.WriteAllText(file, run.ReplaceLineEndings("\n"), new UTF8Encoding(false));
        // as a runner starts a step: pipefail comes with shell: bash alone
        return Bash([.. Scalar(step, "shell") == "bash" ? new[] { "--noprofile", "--norc", "-eo", "pipefail" } : ["-e"], Slashes(file)], unrestored, says: NoFeed, broken: broken);
    }

    private sealed record Ran(int ExitCode, string Output, IReadOnlyList<string> Calls);

    private Ran Bash(string[] arguments, string unlisted, int times = 99, string says = Unlisted, string broken = "")
    {
        Assert.SkipWhen(!BashProbe.IsAvailable, "bash not available");
        var standIns = Path.Combine(_workspace, "stand-ins.sh");
        File.WriteAllText(standIns, StandIns.ReplaceLineEndings("\n"), new UTF8Encoding(false));
        var calls = Path.Combine(_workspace, "calls.txt");
        File.WriteAllText(calls, "");

        var environment = ChildProcess.BaseEnvironment(_workspace, _workspace, Path.Combine(_workspace, "gitconfig"));
        environment["PATH"] = string.Join(Path.PathSeparator, ChildProcess.SystemPath());
        environment["RUNNER_TEMP"] = Slashes(_workspace);
        environment["BASH_ENV"] = Slashes(standIns);
        environment["CALLS"] = Slashes(calls);
        environment["UNLISTED"] = unlisted;
        environment["TIMES"] = times.ToString();
        environment["SAYS"] = says;
        environment["BROKEN"] = broken;

        var result = ChildProcess.Run(BashProbe.Executable!, arguments, environment, _workspace);
        return new Ran(result.ExitCode, (result.Stdout + result.Stderr).ReplaceLineEndings("\n"), File.ReadAllLines(calls));
    }

    private static string Slashes(string path) => ChildProcess.Slashes(path);

    /// <summary>The commands of each job of a workflow, a line each, without the comments.</summary>
    private static IEnumerable<List<string>> Jobs(string file) =>
        ((YamlMappingNode)Root(file)["jobs"]).Children.Values.Cast<YamlMappingNode>()
            .Select(job => ((YamlSequenceNode)job["steps"]).Cast<YamlMappingNode>()
                .SelectMany(step => (Scalar(step, "run") ?? "").Split('\n'))
                .Select(line => line.Trim())
                .Where(line => line.Length > 0 && !line.StartsWith('#'))
                .ToList());

    private static YamlMappingNode Root(string file)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(File.ReadAllText(Path.Combine(BuiltTool.RepoRoot, ".github", "workflows", file))));
        return (YamlMappingNode)stream.Documents[0].RootNode;
    }

    private static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var value) ? (value as YamlScalarNode)?.Value : null;
}
