using Kronikol.Tracking;

namespace Kronikol.Reports;

/// <summary>
/// A run's log as everything that reports on the log itself reads it: the console's lines (<see cref="ReportDiagnostics"/>) and
/// <c>DiagnosticReport.html</c> (<see cref="DiagnosticReportGenerator"/>). Each had these rules written out for itself, and a fix to one
/// left the other as it was, so one run was given two sets of numbers (#137).
/// </summary>
/// <remarks>
/// <para>Most records are the halves of calls, and a user action is a record of its own. The rest are diagram markers
/// (<see cref="RequestResponseLog.IsDiagramMarker"/>): step bars, assertion notes, the Setup/Action boundary. They are drawn and nothing
/// was called, so no count of entries holds them: a suite whose steps are tracked and whose clients are not reads 0.</para>
/// <para>A marker is still a sign that its test ran, so an id that only markers carry is an orphan when no scenario has it.</para>
/// </remarks>
internal sealed class LogSummary
{
    /// <summary>The records that are not markers, in the log's order.</summary>
    public required RequestResponseLog[] Entries { get; init; }

    /// <summary>How many test ids the entries carry, the unknown one among them.</summary>
    public required int TestIds { get; init; }

    /// <summary>The markers by kind, the most of a kind first. A bar's start and its end are one marker, and so is either alone.</summary>
    public required (DiagramMarkerKind Kind, int Count)[] Markers { get; init; }

    /// <summary>The requests nobody answered. A user action has no answer by design, and is not one of them.</summary>
    public required RequestResponseLog[] Unpaired { get; init; }

    /// <summary>
    /// The ids in the log that name none of the run's scenarios (<see cref="OrphanedCalls.NamesNoScenario"/>), each with the name its
    /// entries carry, or null when only markers carry it: a marker is given the test's id for its name.
    /// </summary>
    public required (string TestId, string? Name)[] Orphans { get; init; }

    /// <summary>The scenarios that no entry names, whether or not a marker does.</summary>
    public required Scenario[] WithoutEntries { get; init; }

    public int MarkerCount => Markers.Sum(m => m.Count);

    public static LogSummary Of(RequestResponseLog[] logs, Feature[] features)
    {
        var entries = logs.Where(l => !l.IsDiagramMarker).ToArray();
        var answered = entries.Where(l => l.Type == RequestResponseType.Response).Select(l => l.RequestResponseId).ToHashSet();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var id = entry.TestId ?? "";
            if (!names.TryGetValue(id, out var name) || string.IsNullOrWhiteSpace(name))
                names[id] = entry.TestName ?? "";
        }

        var scenarios = features.SelectMany(f => f.Scenarios ?? []).ToArray();
        var scenarioIds = scenarios.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);

        return new LogSummary
        {
            Entries = entries,
            TestIds = names.Count,
            Markers = logs.Where(l => l.IsDiagramMarker).GroupBy(l => l.TestId).SelectMany(KindsOfMarkers)
                .GroupBy(kind => kind, (kind, each) => (Kind: kind, Count: each.Count()))
                .OrderByDescending(m => m.Count).ThenBy(m => m.Kind)
                .ToArray(),
            Unpaired = entries.Where(l => l.Type == RequestResponseType.Request && !l.IsUserAction && !answered.Contains(l.RequestResponseId)).ToArray(),
            Orphans = logs.Select(l => l.TestId ?? "").Distinct()
                .Where(id => OrphanedCalls.NamesNoScenario(id, scenarioIds))
                .Select(id => (id, names.GetValueOrDefault(id)))
                .ToArray(),
            WithoutEntries = scenarios.Where(s => !names.ContainsKey(s.Id ?? "")).ToArray()
        };
    }

    /// <summary>
    /// The kind of each marker of one test's, in the log's order. What is drawn between a start and an end is logged as both, and a suite can also
    /// log either alone: an end that closes nothing is a marker of its own.
    /// </summary>
    private static IEnumerable<DiagramMarkerKind> KindsOfMarkers(IEnumerable<RequestResponseLog> ofATest)
    {
        var open = 0;
        foreach (var marker in ofATest)
        {
            if (marker.IsActionStart)
                yield return DiagramMarkerKind.Phase;
            else if (marker.IsOverrideEnd && open > 0)
                open--;
            else
            {
                open += marker.IsOverrideStart ? 1 : 0;
                yield return marker.MarkerKind;
            }
        }
    }

    /// <summary>What <paramref name="count"/> markers of a kind are called: <c>3 step bars</c>.</summary>
    public static string Describe(DiagramMarkerKind kind, int count)
    {
        var (one, many) = kind switch
        {
            DiagramMarkerKind.Step => ("step bar", "step bars"),
            DiagramMarkerKind.Assertion => ("assertion note", "assertion notes"),
            DiagramMarkerKind.Row => ("example row", "example rows"),
            DiagramMarkerKind.Phase => ("Setup/Action boundary", "Setup/Action boundaries"),
            _ => ("custom fragment", "custom fragments")
        };
        return $"{count} {(count == 1 ? one : many)}";
    }
}
