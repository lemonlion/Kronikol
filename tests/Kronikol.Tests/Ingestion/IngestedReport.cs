using System.Text.Json;
using System.Text.RegularExpressions;
using Kronikol.Ingestion;
using Kronikol.Query;
using Kronikol.Reports;

namespace Kronikol.Tests.Ingestion;

/// <summary>
/// A case under <c>TestData/StepWalk</c> as <c>kronikol ingest captures --tests tests.ndjson</c> reads it, and what the report then
/// says: each call's step, each scenario's rows and a diagram's source, as <c>kronikol query</c> answers them. A test runs the ingest
/// itself, as it clears the process-wide request log and so belongs in the collection of the class that asks (ProcessGlobalStoreTests).
/// </summary>
internal static class IngestedReport
{
    /// <summary>The options of an ingest that writes its report to a folder of its own and prints nothing.</summary>
    internal static ReportConfigurationOptions Options(string into, string name)
    {
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(into, name.Replace('/', '-'));
        options.GenerateComponentDiagram = false;
        options.WriteRunSummaryToConsole = false;
        return options;
    }

    /// <summary>A case's ingest, its <c>flags.txt</c> read as the command line's flags would be.</summary>
    internal static IngestRequest RequestFor(string name, string into, Action<ReportConfigurationOptions>? configure = null)
    {
        var source = Fixture(name);
        var flagsFile = Path.Combine(source, "flags.txt");
        var flags = File.Exists(flagsFile) ? File.ReadAllText(flagsFile).Split(default(char[]), StringSplitOptions.RemoveEmptyEntries) : [];

        var options = Options(into, name);
        if (flags.Contains("--no-capitalise"))
        {
            options.CapitaliseStepText = false;
            options.CapitaliseTitles = false;
        }

        configure?.Invoke(options);
        return new IngestRequest
        {
            InteractionFiles = [.. Directory.GetFiles(Path.Combine(source, "captures"))],
            TestsFile = Path.Combine(source, "tests.ndjson"),
            Options = options,
            CallTreeOrdering = !flags.Contains("--chronological"),
        };
    }

    /// <summary>The folder of a case.</summary>
    internal static string Fixture(string name) =>
        Path.Combine(AppContext.BaseDirectory, "TestData", "StepWalk", name.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>One line per scenario, each call once for each step it reads.</summary>
    internal static string[] Reads(string reports)
    {
        var lines = new List<string>();
        foreach (var scenario in Items(["scenarios", reports]))
        {
            var address = AddressOf(scenario);
            var calls = Items(["interactions", reports, address])
                .Select(call => (Uri: call.GetProperty("uri").GetString()!, Step: StepOf(call)))
                .Distinct()
                .Select(call => $"/{call.Uri[(call.Uri.LastIndexOf('/') + 1)..]}={call.Step ?? "-"}");
            lines.Add($"{address} {string.Join(" ", calls)}".TrimEnd());
        }

        return [.. lines];
    }

    /// <summary>A scenario's address (<c>s0</c>) in a listing's entry, or its id where the listing gives no address.</summary>
    internal static string AddressOf(JsonElement scenario) =>
        scenario.TryGetProperty("address", out var named) ? named.GetString()! : scenario.GetProperty("id").GetString()!;

    /// <summary>The step a listed call reads, null for none.</summary>
    internal static string? StepOf(JsonElement call) => call.TryGetProperty("stepPath", out var step) ? step.GetString() : null;

    /// <summary>The entries of a query's JSON answer, whole.</summary>
    internal static JsonElement[] Items(string[] args)
    {
        var output = new StringWriter();
        Assert.Equal(0, QueryCommand.Run([.. args, "--json", "--max-bytes", "0"], output, new StringWriter()));
        using var json = JsonDocument.Parse(output.ToString());
        return [.. json.RootElement.GetProperty("items").EnumerateArray().Select(item => item.Clone())];
    }

    /// <summary>A query's text answer, whole.</summary>
    internal static string QueryText(params string[] args)
    {
        var output = new StringWriter();
        Assert.Equal(0, QueryCommand.Run([.. args, "--max-bytes", "0"], output, new StringWriter()));
        return output.ToString();
    }

    /// <summary>The address of each row the first scenario lists.</summary>
    internal static string[] Rows(string reports) => Rows(reports, "s0");

    /// <summary>The address of each row a scenario lists.</summary>
    internal static string[] Rows(string reports, string scenario)
    {
        var output = new StringWriter();
        Assert.Equal(0, QueryCommand.Run(["steps", reports, scenario], output, new StringWriter()));
        return [.. Regex.Matches(output.ToString(), @"^\s*[✗~·-]?\s*(b?\d+(?:\.\d+)*)\s+(?!calls\b)", RegexOptions.Multiline).Select(row => row.Groups[1].Value)];
    }

    /// <summary>A scenario's rows by address, sub-steps included.</summary>
    internal static Dictionary<string, ScenarioStep> RowsOf(Scenario scenario)
    {
        var rows = new Dictionary<string, ScenarioStep>(StringComparer.Ordinal);
        void Add(string address, ScenarioStep step)
        {
            rows[address] = step;
            for (var i = 0; i < (step.SubSteps?.Length ?? 0); i++)
                Add($"{address}.{i}", step.SubSteps![i]);
        }

        for (var i = 0; i < (scenario.BackgroundSteps?.Length ?? 0); i++)
            Add($"b{i}", scenario.BackgroundSteps![i]);
        for (var i = 0; i < (scenario.Steps?.Length ?? 0); i++)
            Add($"{i}", scenario.Steps![i]);
        return rows;
    }

    /// <summary>Each row as its text, its sub-steps in brackets.</summary>
    internal static string Shape(IEnumerable<ScenarioStep>? steps) =>
        string.Join(" ", (steps ?? []).Select(s => s.SubSteps is { Length: > 0 } subs ? $"{s.Text}[{Shape(subs)}]" : s.Text));

    /// <summary>The lines of a scenario's first diagram, as <c>query diagram --out</c> writes its source.</summary>
    internal static string[] Diagram(string reports, string scenario)
    {
        var path = Path.Combine(reports, Guid.NewGuid().ToString("N") + ".puml");
        Assert.Equal(0, QueryCommand.Run(["diagram", reports, scenario + "/d0", "--out", path], new StringWriter(), new StringWriter()));
        return [.. File.ReadAllLines(path)];
    }

    /// <summary>The text of each step bar a diagram draws, in order.</summary>
    internal static string[] Bars(string[] diagram) =>
        [.. diagram.Where(l => l.StartsWith("hnote across <<stepDelimiter>>", StringComparison.Ordinal)).Select(l => l[(l.LastIndexOf('>') + 1)..])];
}
