using System.Net;
using System.Text;
using Kronikol;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tracking;
using DependencyCategories = Kronikol.Constants.DependencyCategories;

/// <summary>A suite whose services write files and talk to a git server, recorded as a database, as the issue's does.</summary>
static class Suite
{
    public const string Name = "Stand-in.Tests.Integration";
    private static readonly string[] Verbs = ["Write", "Read", "Delete", "List"];
    public static readonly CiMetadata Ci = new(CiEnvironment.GitHubActions, "1", "main", "0123456789abcdef0123456789abcdef01234567",
        "https://github.com/example/example/actions/runs/1", "example/example", "1", "1");

    /// <summary>One shard: its features and its calls. The heads' lengths follow the issue's: 65% under 200 characters, 12% cut at 2,000.</summary>
    public static (Feature[] Features, RequestResponseLog[] Logs) Shard(int scenarios, int calls, int seed, int from = 0)
    {
        var random = new Random(seed);
        var features = new List<Feature>();
        var logs = new List<RequestResponseLog>(calls * 2);
        var made = 0;
        for (var s = 0; s < scenarios; s++)
        {
            var i = from + s;
            if (s % 9 == 0)
                features.Add(new Feature { DisplayName = $"Area {i / 9:0000} keeps its documents in step", Scenarios = [] });
            var id = $"test-{seed}-{i}";
            var feature = features[^1];
            feature.Scenarios = [.. feature.Scenarios, new Scenario
            {
                Id = id, DisplayName = $"A document moved between folders keeps its history, case {i}", Result = ExecutionResult.Passed,
                Duration = TimeSpan.FromMilliseconds(random.Next(20, 4000)),
                SourceFile = $"Features/Documents/Area{i / 9:0000}/KeepsItsDocumentsInStep.feature", SourceLine = 12 + i % 9 * 14
            }];
            var due = (int)((long)calls * (s + 1) / scenarios) - made;
            for (var c = 0; c < due; c++, made++)
                Call(logs, random, id, i, c);
        }
        return ([.. features], [.. logs]);
    }

    private static void Call(List<RequestResponseLog> logs, Random random, string test, int scenario, int n)
    {
        var roll = random.Next(100);
        var service = random.Next(3) == 0 ? "Git Server" : "Disk";
        // About one call in five repeats another's bytes, so 78% of the calls are distinct, as in the issue.
        var file = roll < 22 ? $"shared/{random.Next(40)}.txt" : $"w/{scenario}/{n}-{random.Next(1 << 30):x}.txt";
        var length = roll < 72 ? random.Next(20, 150) : roll < 90 ? random.Next(200, 1100) : random.Next(2100, 5000);
        var text = roll < 22 ? "shared" : Text(random, length);
        var body = "{\"path\":\"" + file + "\",\"text\":\"" + text + "\",\"mode\":" + (n % 7) + "}";
        var pair = Guid.NewGuid();
        var trace = Guid.NewGuid();
        var uri = new Uri($"disk://{service.Replace(" ", "").ToLowerInvariant()}/kind{(scenario / 9 + n) % 41}/op{n % 12}");
        logs.Add(new RequestResponseLog("t", test, Verbs[n % Verbs.Length], body, uri, [], service, "Document Service", RequestResponseType.Request, trace, pair, false,
            DependencyCategory: DependencyCategories.Database));
        logs.Add(new RequestResponseLog("t", test, Verbs[n % Verbs.Length], "ok", uri, [], service, "Document Service", RequestResponseType.Response, trace, pair, false,
            HttpStatusCode.OK, DependencyCategory: DependencyCategories.Database));
    }

    private static string Text(Random random, int length)
    {
        const string words = "the document folder history moved keeps step area review owner draft final ";
        // Alike in its first 150 characters, as generated files are: a value the 2,000 character cut leaves open is written into
        // the call line as it is (see cut), and 492 call lines from 46,073 calls say the issue's are alike there.
        var builder = new StringBuilder("namespace Example.Documents, a file the suite wrote for one of its cases, which opens as every other file it writes does, with the same header and licence; ");
        while (builder.Length < length)
            builder.Append(words, random.Next(words.Length / 2), 12).Append(random.Next(1 << 20));
        return builder.ToString(0, length);
    }

    public static ReportConfigurationOptions Options(string ledger, params HistoryShapeTemplate[] templates)
    {
        var options = new ReportConfigurationOptions { SuiteName = Name, HistoryFilePath = ledger, WriteHistoryLedger = false };
        foreach (var template in templates)
            options.HistoryShapeTemplates.Add(template);
        return options;
    }

    public static HistoryRunContext Context(Feature[] features, RequestResponseLog[] logs, ReportConfigurationOptions options, string dir, string runId, bool hasLedger = true, string generator = "5.35.2")
    {
        options.HistoryRunId = runId;
        if (!hasLedger) options.HistoryFilePath = null;
        // No environment and a base directory with no repository above it: a run that finds no ledger.
        return HistoryRunContext.Create(features, logs, Name, Ci, DateTimeOffset.UtcNow, options, dir, generator, _ => null, hasLedger ? null : Path.GetPathRoot(dir)!)!;
    }
}
