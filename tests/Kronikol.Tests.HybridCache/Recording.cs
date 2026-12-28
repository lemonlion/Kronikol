using System.Collections.Concurrent;
using System.Reflection;
using Kronikol.Constants;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.HybridCaching;

/// <summary>
/// What one run of a fetch leaves behind, one line for each thing, written so that two runs of the same fetch read alike: every
/// field of every call Kronikol recorded, where the report puts the call, the steps the scenario has, the identity sent on to
/// the next service, and what the fetch noted itself.
/// </summary>
internal sealed class Recording(string id)
{
    // Different in every run: a time, an id made for the call, and the W3C ids, which a cut fetch starts afresh, in production as
    // in a test (plans/HYBRIDCACHE_IDENTITY_PLAN.md 6.7). Every other field is compared, one added later too.
    private static readonly HashSet<string> NeverTwiceTheSame =
    [
        "EqualityContract", nameof(RequestResponseLog.Timestamp), nameof(RequestResponseLog.RequestResponseId),
        nameof(RequestResponseLog.ActivitySpanId), nameof(RequestResponseLog.ActivityTraceId)
    ];

    private static readonly PropertyInfo[] Compared = typeof(RequestResponseLog)
        .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        .Where(p => !NeverTwiceTheSame.Contains(p.Name)).ToArray();

    private readonly ConcurrentQueue<string> _notes = new();
    private readonly ConcurrentQueue<(string What, string? Name, string? Id, string? Trace, string? Caller)> _sent = new();
    private readonly ConcurrentDictionary<int, string> _steps = new();
    private string[]? _kept;

    /// <summary>The scenario the fetch is asked for in; every key the run uses holds it.</summary>
    public string Id => id;

    /// <summary>The ambient trace of the test, when the run begins one.</summary>
    public Guid? AmbientTrace { get; set; }

    public void Note(string line) => _notes.Enqueue(line);

    /// <summary>Notes the identity a service was sent, as it read it.</summary>
    public void Sent(string what, Func<string, string?> header) => _sent.Enqueue((what,
        header(TestTrackingHttpHeaders.CurrentTestNameHeader), header(TestTrackingHttpHeaders.CurrentTestIdHeader),
        header(TestTrackingHttpHeaders.TraceIdHeader), header(TestTrackingHttpHeaders.CallerNameHeader)));

    /// <summary>Starts a step of the scenario and remembers which it is.</summary>
    public void StartStep(string text)
    {
        StepCollector.StartStep(id, "When", text, null, null);
        _steps[StepCollector.OpenStepOf(id)!.Value] = text;
    }

    public void CompleteStep() => StepCollector.CompleteStep(id, true);

    /// <summary>Which trace this is, in words that hold for every run.</summary>
    public string Said(Guid? trace) => trace is null ? "none" : trace == AmbientTrace ? "the test's" : "another";

    /// <summary>Reads the lines now, for a run whose calls are in a store of its own that ends with it.</summary>
    public void Keep() => _kept = Read();

    public string[] Lines() => _kept ?? Read();

    private string[] Read()
    {
        var logs = Calls.For(id);
        var requests = logs.Where(l => l is { CallerName: "Test", Type: RequestResponseType.Request }).ToDictionary(l => l.TraceId, l => l.Uri.Segments[^1]);
        var steps = StepCollector.GetSteps(id);
        var scenario = new Feature { DisplayName = "F", Scenarios = [new Scenario { Id = id, DisplayName = "S", Steps = steps }] };
        var paths = ReportGenerator.AttributeInteractionsToStepPaths(logs, [scenario]).GetValueOrDefault(id) ?? [];
        var scenariosOwn = logs.Where(l => l.TestId == id && !l.IsDiagramMarker).ToList();

        string Trace(Guid trace) => requests.TryGetValue(trace, out var request) ? "the request's, " + request : Said(trace) is "the test's" and var own ? own : "its own";

        string Placed(RequestResponseLog log) => scenariosOwn.IndexOf(log) is >= 0 and var at && at < paths.Count ? $" | placed at {paths[at] ?? "no step"}" : "";

        string Text(RequestResponseLog log, PropertyInfo property) => property.GetValue(log) switch
        {
            _ when property.Name == nameof(RequestResponseLog.TraceId) => Trace(log.TraceId),
            int step when property.Name == nameof(RequestResponseLog.OpenStep) => _steps.GetValueOrDefault(step, step == 0 ? "none of several" : "one the fetch started"),
            null or false or 0 or "" => "",
            OneOf<HttpMethod, string> method => method.Value!.ToString()!,
            OneOf<System.Net.HttpStatusCode, string> status => status.Value!.ToString()!,
            // The header a span writes names that span.
            (string Key, string? Value)[] headers => string.Join(", ", headers.Select(h => h.Key == "traceparent" ? h.Key : $"{h.Key}: {h.Value}")),
            string[] fields => string.Join("+", fields),
            PhaseVariant variant => $"{variant.Method.Value} {variant.Uri} {variant.Content}",
            var other => other.ToString()!
        };

        string Call(RequestResponseLog log) => string.Join(" | ", Compared.Select(p => (p.Name, Text: Text(log, p))).Where(f => f.Text.Length > 0).Select(f => $"{f.Name} {f.Text}")) + Placed(log);

        IEnumerable<string> Tree(ScenarioStep[]? under, string parent) =>
            (under ?? []).SelectMany(s => Tree(s.SubSteps, s.Text ?? "?").Prepend($"step '{s.Text}' under {parent}, {s.Status}"));

        // The scenario's own request to the service is the same call in every run.
        return logs.Where(l => l.CallerName != "Test").Select(Call)
            .Concat(Tree(steps, "the scenario"))
            .Concat(_sent.Select(s => $"sent on {s.What}: {s.Name}/{s.Id}, caller {s.Caller}, trace {(s.Trace is null ? "none" : Trace(Guid.Parse(s.Trace)))}"))
            .Concat(_notes)
            .Select(line => line.Replace(id, "ID", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>Fails with every line one has and the other does not.</summary>
    public static void AssertSame(string[] wanted, string[] got, string whatGot)
    {
        var missing = Without(wanted, got);
        var added = Without(got, wanted);
        Assert.True(missing.Count == 0 && added.Count == 0,
            $"{whatGot}: {Math.Max(missing.Count, added.Count)} of {wanted.Length} lines differ.\n" +
            string.Join("\n", missing.Select(l => "  wanted " + l).Concat(added.Select(l => "  got    " + l))));

        static List<string> Without(string[] lines, string[] others)
        {
            var left = lines.ToList();
            foreach (var other in others)
                left.Remove(other);
            return left;
        }
    }
}
