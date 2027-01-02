using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Kronikol.History;

/// <summary>
/// The one serialisation of ledger lines and fragments, and its inverse.
///
/// <para><b>Deterministic by construction.</b> Keys are written in a fixed order by code rather than by a
/// dictionary, numbers and dates in the invariant culture, non-ASCII as <c>\uXXXX</c>, one line with no
/// terminator. Two platforms writing the same run therefore produce the same bytes, which is what lets git
/// see one line and <c>merge=union</c> de-duplicate an identical append (§3.1, §5.10).</para>
/// </summary>
public static class HistoryJson
{
    private static readonly JsonWriterOptions LineOptions = new() { Indented = false, SkipValidation = false };

    private static readonly JsonWriterOptions FragmentOptions = new() { Indented = true };

    // A fragment's raw calls are SQL first lines and paths as written: the default encoder wrote every quote, angle bracket
    // and plus sign as six bytes, which grew the largest fragments measured by a third again. The file is never embedded in
    // a page, and this encoder is as deterministic as the other.
    private static readonly JsonWriterOptions RawCallOptions = new() { Indented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private const string DateFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    /// <summary>The header line, without a terminator.</summary>
    public static string HeaderLine(string generator)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, LineOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("t", "header");
            writer.WriteNumber("historyFormatVersion", HistoryFormat.Version);
            writer.WriteString("generator", generator);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>The line a prune leaves behind the header, without a terminator, of what it says of each suite (<see cref="PrunedSuite"/>).</summary>
    internal static string PrunedLine(IEnumerable<string> suites) => $$"""{"t":"pruned","suites":[{{string.Join(',', suites)}}]}""";

    /// <summary>One suite of that line (<see cref="HistoryPrunedSuite"/>), its ids as they were written before (<see cref="Map(IReadOnlyDictionary{string, string})"/>).</summary>
    internal static string PrunedSuite(string suite, IReadOnlyDictionary<string, string> from, string aliases) =>
        $$"""{"suite":{{Text(suite)}},"from":{{Map(from)}},"aliases":{{aliases}}}""";

    /// <summary>A map of strings to strings as a ledger line has one, by its keys in order.</summary>
    internal static string Map(IReadOnlyDictionary<string, string> map) =>
        "{" + string.Join(',', map.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => Text(pair.Key) + ":" + Text(pair.Value))) + "}";

    private static string Text(string text) => "\"" + JsonEncodedText.Encode(text, LineOptions.Encoder) + "\"";

    /// <summary>Whether a line is one a prune leaves (<see cref="PrunedLine"/>), by a search of its text.</summary>
    internal static bool IsPrunedLine(string line) => line.Contains("\"t\":\"pruned\"", StringComparison.Ordinal);

    private static HistoryPrunedSuite[] ParsePruned(JsonElement element) =>
        element.TryGetProperty("suites", out var suites) && suites.ValueKind == JsonValueKind.Array
            ? [.. suites.EnumerateArray().Where(suite => suite.ValueKind == JsonValueKind.Object).Select(suite => new HistoryPrunedSuite(RequiredString(suite, "suite"), Map(suite, "from"), Map(suite, "aliases")))]
            : [];

    private static Dictionary<string, string> Map(JsonElement element, string name) => element.TryGetProperty(name, out var map) && map.ValueKind == JsonValueKind.Object
        ? map.EnumerateObject().Where(pair => pair.Value.ValueKind == JsonValueKind.String).GroupBy(pair => pair.Name, StringComparer.Ordinal).ToDictionary(pair => pair.Key, pair => pair.Last().Value.GetString()!, StringComparer.Ordinal)
        : [];

    /// <summary>A roster line, without a terminator.</summary>
    public static string RosterLine(HistoryRoster roster)
    {
        ArgumentNullException.ThrowIfNull(roster);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, LineOptions))
            WriteRoster(writer, roster);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>A roster line in the smaller form, without a terminator: its hash, its suite and its ids, and a slot list only when an id comes twice.</summary>
    internal static string SmallerRosterLine(HistoryRoster roster) => Line(writer =>
    {
        writer.WriteString("t", "roster");
        writer.WriteString("hash", roster.Hash);
        WriteNullable(writer, "suite", roster.Suite);
        WriteStrings(writer, "ids", roster.Ids);
        if (roster.Slots.Any(slot => slot != 0))
        {
            writer.WriteStartArray("slots");
            foreach (var slot in roster.Slots) writer.WriteNumberValue(slot);
            writer.WriteEndArray();
        }
    });

    /// <summary>A <c>scenarios</c> line, without a terminator.</summary>
    internal static string ScenariosLine(HistoryScenarios scenarios) => Line(writer =>
    {
        writer.WriteString("t", "scenarios");
        WriteStrings(writer, "ids", scenarios.Entries.Select(e => e.StableId));
        WriteStrings(writer, "names", scenarios.Entries.Select(e => e.Name));
        WriteStrings(writer, "features", scenarios.Entries.Select(e => e.Feature));
        if (scenarios.Entries.Any(e => e.Source is not null))
        {
            writer.WriteStartArray("sources");
            foreach (var entry in scenarios.Entries)
            {
                if (entry.Source is null) writer.WriteNullValue();
                else writer.WriteStringValue(entry.Source);
            }
            writer.WriteEndArray();
        }
    });

    /// <summary>A <c>sets</c> line, without a terminator.</summary>
    internal static string SetsLine(HistorySets sets) => Line(writer =>
    {
        writer.WriteString("t", "sets");
        if (sets.Calls.Count > 0)
        {
            writer.WriteStartObject("calls");
            foreach (var (hash, call) in sets.Calls) writer.WriteString(hash, call);
            writer.WriteEndObject();
        }
        if (sets.Sets.Count > 0)
        {
            writer.WriteStartObject("sets");
            foreach (var (fingerprint, calls) in sets.Sets) WriteStrings(writer, fingerprint, calls);
            writer.WriteEndObject();
        }
    });

    /// <summary>A <c>dropped</c> line, without a terminator.</summary>
    internal static string DroppedLine(IEnumerable<string> ids) => Line(writer =>
    {
        writer.WriteString("t", "dropped");
        WriteStrings(writer, "ids", ids);
    });

    private static string Line(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, LineOptions))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>A shapes line, without a terminator.</summary>
    public static string ShapesLine(HistoryShapes shapes)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, LineOptions))
            WriteShapes(writer, shapes);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>A run line, without a terminator.</summary>
    public static string RunLine(HistoryRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, LineOptions))
            WriteRun(writer, run);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>A fragment document, indented.</summary>
    public static string Fragment(HistoryRoster roster, HistoryRun run, string generator, HistoryShapes? shapes = null) =>
        Fragment(roster, run, generator, shapes, rawCalls: null);

    /// <summary>
    /// A fragment document, indented, with the run's calls before any rule (<see cref="HistoryRawCalls"/>) and the host it
    /// ran on (<see cref="HistoryHost"/>).
    /// </summary>
    internal static string Fragment(HistoryRoster roster, HistoryRun run, string generator, HistoryShapes? shapes, HistoryRawCalls? rawCalls, string? host = null,
        IReadOnlyList<string?>? testKeys = null, string? report = null, string? resultsHash = null, object[]? earlierProcesses = null, string? processId = null)
    {
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(run);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, FragmentOptions))
        {
            writer.WriteStartObject();
            writer.WriteNumber("historyFormatVersion", HistoryFormat.Version);
            writer.WriteString("generator", generator);
            if (host is { Length: > 0 })
                writer.WriteString("host", host);
            if (run.PartialThreshold is { } threshold)
                writer.WriteNumber("partialThreshold", threshold);
            if (run.KeepsOrder)
                writer.WriteBoolean("reordered", true);
            writer.WritePropertyName("roster");
            WriteRoster(writer, roster);
            writer.WritePropertyName("run");
            WriteRun(writer, run);
            if (shapes is not null)
            {
                writer.WritePropertyName("shapes");
                WriteShapes(writer, shapes);
            }
            // A bridge's calls go beside the run as the run's own do: record writes each as a shapes line.
            var bridgeShapes = BridgeShapes(run).ToArray();
            if (bridgeShapes.Length > 0)
            {
                writer.WritePropertyName("bridgeShapes");
                writer.WriteStartArray();
                foreach (var bridgeShapesLine in bridgeShapes)
                    WriteShapes(writer, bridgeShapesLine);
                writer.WriteEndArray();
            }
            // The run's calls before any rule, for history record to fingerprint under the window's earlier patterns
            // (#192 R1, Q18): a member an older reader passes over, since it reads a fragment's members by name. One call,
            // and one position's order, per line.
            if (rawCalls is not null)
            {
                writer.WritePropertyName("rawCalls");
                writer.WriteStartObject();
                writer.WritePropertyName("calls");
                writer.WriteStartArray();
                foreach (var call in rawCalls.Calls)
                    writer.WriteRawValue(RawCall(call), skipInputValidation: true);
                writer.WriteEndArray();
                writer.WritePropertyName("order");
                writer.WriteStartArray();
                foreach (var order in rawCalls.Order)
                    writer.WriteRawValue("[" + string.Join(",", order.Select(i => i.ToString(CultureInfo.InvariantCulture))) + "]", skipInputValidation: true);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            // What the processes of one run are laid over each other by (#231): the id the process gave itself, the report it wrote, what became of its tests, one id a position, a
            // dash where there is none, and the processes before this one. An older reader passes over them, as it reads a fragment's members by name.
            if (processId is not null)
                writer.WriteString("processId", processId);
            if (report is not null)
                writer.WriteString("report", report);
            if (resultsHash is not null)
                writer.WriteString("resultsHash", resultsHash);
            if (testKeys is not null)
                writer.WriteString("testIds", string.Join(' ', testKeys.Select(key => key ?? "-")));
            if (earlierProcesses is { Length: > 0 })
            {
                writer.WritePropertyName("earlierProcesses");
                Reports.EarlierProcess.Write(writer, earlierProcesses);
            }
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
    }

    private static string RawCall(HistoryRawCall call)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, RawCallOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("caller", call.Caller);
            writer.WriteString("service", call.Service);
            writer.WriteString("method", call.Method);
            writer.WriteString("path", call.Path);
            if (call.Operation is not null) writer.WriteString("operation", call.Operation);
            if (call.Head is not null) writer.WriteString("head", call.Head);
            if (call.Status is not null) writer.WriteString("status", call.Status);
            if (call.Service6 is not null) writer.WriteString("service6", call.Service6);
            if (call.Method7 is not null) writer.WriteString("method7", call.Method7);
            if (call.Path7 is not null) writer.WriteString("path7", call.Path7);
            if (call.Head7 is not null) writer.WriteString("head7", call.Head7);
            if (call.Absent7) writer.WriteBoolean("absent7", true);
            if (call.Method8 is not null) writer.WriteString("method8", call.Method8);
            if (call.Path8 is not null) writer.WriteString("path8", call.Path8);
            if (call.Absent8) writer.WriteBoolean("absent8", true);
            if (call.Unanswered8) writer.WriteBoolean("unanswered8", true);
            if (call.Method9 is not null) writer.WriteString("method9", call.Method9);
            if (call.Path9 is not null) writer.WriteString("path9", call.Path9);
            if (call.Absent9) writer.WriteBoolean("absent9", true);
            if (call.Unanswered9) writer.WriteBoolean("unanswered9", true);
            if (call.Method10 is not null) writer.WriteString("method10", call.Method10);
            if (call.Path10 is not null) writer.WriteString("path10", call.Path10);
            if (call.Absent10) writer.WriteBoolean("absent10", true);
            if (call.Unanswered10) writer.WriteBoolean("unanswered10", true);
            if (call.Absent11) writer.WriteBoolean("absent11", true);
            if (call.Unanswered11) writer.WriteBoolean("unanswered11", true);
            if (call.Head13 is not null) writer.WriteString("head13", call.Head13);
            if (call.Method13 is not null) writer.WriteString("method13", call.Method13);
            if (call.Tells12) writer.WriteBoolean("tells12", true);
            if (call.Tells7) writer.WriteBoolean("tells7", true);
            if (call.UserAction) writer.WriteBoolean("userAction", true);
            if (call.Status11 is not null) writer.WriteString("status11", call.Status11);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>
    /// A fragment's raw calls, or null when it carries none or they do not read: the run is recorded without them, as a
    /// fragment from before #192 R1 is, rather than not at all.
    /// </summary>
    private static HistoryRawCalls? ParseRawCalls(JsonElement root, int positions)
    {
        if (!root.TryGetProperty("rawCalls", out var element) || element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty("calls", out var callsElement) || callsElement.ValueKind != JsonValueKind.Array
            || !element.TryGetProperty("order", out var orderElement) || orderElement.ValueKind != JsonValueKind.Array
            || orderElement.GetArrayLength() != positions)
            return null;

        var calls = new List<HistoryRawCall>();
        foreach (var call in callsElement.EnumerateArray())
        {
            if (call.ValueKind != JsonValueKind.Object
                || Text(call, "caller") is not { } caller || Text(call, "service") is not { } service
                || Text(call, "method") is not { } method || Text(call, "path") is not { } path)
                return null;
            calls.Add(new HistoryRawCall(caller, service, method, path, Text(call, "operation"), Text(call, "head"), Text(call, "status"))
            {
                Service6 = Text(call, "service6"),
                Method7 = Text(call, "method7"),
                Path7 = Text(call, "path7"),
                Head7 = Text(call, "head7"),
                Absent7 = call.TryGetProperty("absent7", out var absent) && absent.ValueKind == JsonValueKind.True,
                Method8 = Text(call, "method8"),
                Path8 = Text(call, "path8"),
                Absent8 = call.TryGetProperty("absent8", out var absent8) && absent8.ValueKind == JsonValueKind.True,
                Unanswered8 = call.TryGetProperty("unanswered8", out var unanswered8) && unanswered8.ValueKind == JsonValueKind.True,
                Method9 = Text(call, "method9"),
                Path9 = Text(call, "path9"),
                Absent9 = call.TryGetProperty("absent9", out var absent9) && absent9.ValueKind == JsonValueKind.True,
                Unanswered9 = call.TryGetProperty("unanswered9", out var unanswered9) && unanswered9.ValueKind == JsonValueKind.True,
                Method10 = Text(call, "method10"),
                Path10 = Text(call, "path10"),
                Absent10 = call.TryGetProperty("absent10", out var absent10) && absent10.ValueKind == JsonValueKind.True,
                Unanswered10 = call.TryGetProperty("unanswered10", out var unanswered10) && unanswered10.ValueKind == JsonValueKind.True,
                Absent11 = call.TryGetProperty("absent11", out var absent11) && absent11.ValueKind == JsonValueKind.True,
                Unanswered11 = call.TryGetProperty("unanswered11", out var unanswered11) && unanswered11.ValueKind == JsonValueKind.True,
                Head13 = Text(call, "head13"),
                Method13 = Text(call, "method13"),
                Tells12 = call.TryGetProperty("tells12", out var tells12) && tells12.ValueKind == JsonValueKind.True,
                Tells7 = call.TryGetProperty("tells7", out var tells7) && tells7.ValueKind == JsonValueKind.True,
                UserAction = call.TryGetProperty("userAction", out var userAction) && userAction.ValueKind == JsonValueKind.True,
                Status11 = Text(call, "status11")
            });
        }

        var order = new List<IReadOnlyList<int>>();
        foreach (var position in orderElement.EnumerateArray())
        {
            if (position.ValueKind != JsonValueKind.Array)
                return null;
            var indices = new List<int>();
            foreach (var index in position.EnumerateArray())
            {
                if (index.ValueKind != JsonValueKind.Number || !index.TryGetInt32(out var at) || at < 0 || at >= calls.Count)
                    return null;
                indices.Add(at);
            }
            order.Add(indices);
        }
        return new HistoryRawCalls(calls, order);

        static string? Text(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>The calls a run's bridges name and still hold in memory, one list per distinct hash, in hash order.</summary>
    internal static IEnumerable<HistoryShapes> BridgeShapes(HistoryRun run) =>
        (run.Bridge?.Values ?? []).Select(b => b.Shapes).OfType<HistoryShapes>()
            .DistinctBy(s => s.Hash, StringComparer.Ordinal).OrderBy(s => s.Hash, StringComparer.Ordinal);

    private static void WriteRoster(Utf8JsonWriter writer, HistoryRoster roster)
    {
        writer.WriteStartObject();
        writer.WriteString("t", "roster");
        writer.WriteString("hash", roster.Hash);
        WriteNullable(writer, "suite", roster.Suite);
        WriteStrings(writer, "ids", roster.Ids);
        writer.WritePropertyName("slots");
        writer.WriteStartArray();
        foreach (var slot in roster.Slots) writer.WriteNumberValue(slot);
        writer.WriteEndArray();
        WriteStrings(writer, "names", roster.Names);
        WriteStrings(writer, "features", roster.Features);
        writer.WritePropertyName("sources");
        writer.WriteStartArray();
        foreach (var source in roster.Sources)
        {
            if (source is null) writer.WriteNullValue();
            else writer.WriteStringValue(source);
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteShapes(Utf8JsonWriter writer, HistoryShapes shapes)
    {
        writer.WriteStartObject();
        writer.WriteString("t", "shapes");
        writer.WriteString("hash", shapes.Hash);
        WriteStrings(writer, "calls", shapes.Calls);
        writer.WriteEndObject();
    }

    private static void WriteRun(Utf8JsonWriter writer, HistoryRun run)
    {
        writer.WriteStartObject();
        writer.WriteString("t", "run");
        writer.WriteString("id", run.Id);
        WriteNullable(writer, "suite", run.Suite);
        writer.WritePropertyName("partial");
        if (run.Partial is { } partial) writer.WriteBooleanValue(partial);
        else writer.WriteNullValue();
        writer.WriteString("at", run.At.ToUniversalTime().ToString(DateFormat, CultureInfo.InvariantCulture));
        WriteNullable(writer, "branch", run.Branch);
        WriteNullable(writer, "commit", run.Commit);
        WriteNullable(writer, "provider", run.Provider);
        WriteNullable(writer, "url", run.Url);
        if (run.Generator is { Length: > 0 } generator)
        {
            writer.WriteString("generator", generator);
            // Said where it is another: a line whose run made no calls to name has the same bytes in either form.
            if (run.OldestGenerator is { } oldest && oldest != generator) writer.WriteString("oldestGenerator", oldest);
        }
        writer.WriteNumber("shards", run.Shards);
        writer.WriteString("roster", run.RosterHash);
        writer.WriteString("results", run.Results);
        if (run.Attempts.Length > 0) writer.WriteString("attempts", run.Attempts);

        if (run.Durations is { } durations)
        {
            writer.WritePropertyName("durations");
            writer.WriteStartArray();
            foreach (var duration in durations)
            {
                if (duration is { } ms) writer.WriteNumberValue(ms);
                else writer.WriteNullValue();
            }
            writer.WriteEndArray();
        }

        if (run.Calls is { } calls)
        {
            writer.WritePropertyName("calls");
            writer.WriteStartArray();
            foreach (var count in calls) writer.WriteNumberValue(count);
            writer.WriteEndArray();
        }

        if (run.ShapeSet is { } shapeSet) WriteStrings(writer, "shapeSet", shapeSet);
        if (run.ShapeOrdered is { } shapeOrdered) WriteStrings(writer, "shapeOrdered", shapeOrdered);
        if (run.ShapeVersion is { } shapeVersion) writer.WriteNumber("shapeVersion", shapeVersion);
        if (run.ShapeRules is { Length: > 0 } shapeRules) writer.WriteString("shapeRules", shapeRules);
        if (run.ShapeTemplates is { Count: > 0 } templates)
        {
            writer.WritePropertyName("shapeTemplates");
            writer.WriteStartArray();
            foreach (var template in templates)
            {
                writer.WriteStartObject();
                writer.WriteString("pattern", template.Pattern);
                writer.WriteString("placeholder", template.Placeholder);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        if (run.ShapesHash is { } shapesHash) writer.WriteString("shapes", shapesHash);
        if (run.CallSets is { } callSets) WriteCallSets(writer, callSets);

        if (run.Errors is { } errors)
        {
            writer.WritePropertyName("errors");
            writer.WriteStartArray();
            foreach (var key in errors)
            {
                if (key is null) writer.WriteNullValue();
                else writer.WriteStringValue(key);
            }
            writer.WriteEndArray();

            writer.WritePropertyName("errorText");
            writer.WriteStartObject();
            foreach (var pair in run.ErrorText.OrderBy(p => p.Key, StringComparer.Ordinal))
                writer.WriteString(pair.Key, pair.Value);
            writer.WriteEndObject();
        }

        if (run.Deps is { } deps) WriteStrings(writer, "deps", deps);

        if (run.Bridge is { Count: > 0 } bridge)
        {
            writer.WritePropertyName("bridge");
            writer.WriteStartObject();
            foreach (var (rule, entry) in bridge.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                writer.WritePropertyName(rule);
                WriteBridge(writer, entry);
            }
            writer.WriteEndObject();
        }

        if (run.Aliases is { Count: > 0 } aliases)
        {
            writer.WritePropertyName("aliases");
            writer.WriteStartObject();
            foreach (var pair in aliases.OrderBy(p => p.Key, StringComparer.Ordinal))
                writer.WriteString(pair.Key, pair.Value);
            writer.WriteEndObject();
        }

        if (run.ServiceId is { } serviceId) writer.WriteString("serviceId", serviceId);

        // A newer writer's members, written again by this writer rather than copied: one read from a fragment, which is
        // written indented, spans lines as it was read, and a run line is one line, ASCII-escaped.
        foreach (var (name, json) in run.Unknown ?? [])
        {
            writer.WritePropertyName(name);
            using var member = JsonDocument.Parse(json);
            member.RootElement.WriteTo(writer);
        }

        writer.WriteEndObject();
    }

    /// <summary>The run line's members this build writes; any other is a newer writer's and is carried through.</summary>
    private static readonly HashSet<string> RunMembers = new(StringComparer.Ordinal)
    {
        "t", "id", "suite", "partial", "at", "branch", "commit", "provider", "url", "generator", "oldestGenerator", "shards", "roster", "results",
        "attempts", "durations", "calls", "shapeSet", "shapeOrdered", "shapeVersion", "shapeRules", "shapeTemplates", "shapes",
        "callSets", "errors", "errorText", "deps", "bridge", "aliases", "serviceId"
    };

    private static void WriteBridge(Utf8JsonWriter writer, HistoryBridge bridge)
    {
        writer.WriteStartObject();
        if (bridge.ShapeSet is { } set) WriteStrings(writer, "set", set);
        if (bridge.ShapeOrdered is { } ordered) WriteStrings(writer, "ordered", ordered);
        if (bridge.ShapesHash is { } shapesHash) writer.WriteString("shapes", shapesHash);
        if (bridge.CallSets is { } callSets) WriteCallSets(writer, callSets);
        if (bridge.Deps is { Count: > 0 } deps)
        {
            writer.WritePropertyName("deps");
            writer.WriteStartObject();
            foreach (var pair in deps.OrderBy(p => p.Key, StringComparer.Ordinal))
                writer.WriteString(pair.Key, pair.Value);
            writer.WriteEndObject();
        }
        if (bridge.Calls is { } calls)
        {
            writer.WritePropertyName("calls");
            writer.WriteStartArray();
            foreach (var count in calls) writer.WriteNumberValue(count);
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }

    /// <summary>Each position's calls as indices, and null where they are not named: an empty list says the scenario made none.</summary>
    private static void WriteCallSets(Utf8JsonWriter writer, IReadOnlyList<IReadOnlyList<int>?> callSets)
    {
        writer.WriteStartArray("callSets");
        foreach (var set in callSets)
        {
            if (set is null)
            {
                writer.WriteNullValue();
                continue;
            }
            writer.WriteStartArray();
            foreach (var index in set) writer.WriteNumberValue(index);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
    }

    private static void WriteNullable(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null) writer.WriteNull(name);
        else writer.WriteString(name, value);
    }

    private static void WriteStrings(Utf8JsonWriter writer, string name, IEnumerable<string> values)
    {
        writer.WritePropertyName(name);
        writer.WriteStartArray();
        foreach (var value in values) writer.WriteStringValue(value);
        writer.WriteEndArray();
    }

    // ─── Parsing ───────────────────────────────────────────────

    /// <summary>Parses one ledger line. Throws <see cref="FormatException"/> for anything that is not one.</summary>
    public static HistoryLine Parse(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return Parse(Encoding.UTF8.GetBytes(line));
    }

    /// <summary>
    /// Parses one ledger line from its bytes, without a string of it. Throws <see cref="FormatException"/> for anything that is
    /// not one. The one judge of what is damaged: a reader skips what this throws for, and a writer must not count on it.
    /// </summary>
    internal static HistoryLine Parse(byte[] utf8)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        try
        {
            using var document = JsonDocument.Parse(utf8);
            return ParseElement(document.RootElement);
        }
        // A member of another type than the line's writer gives it is as much damage as a torn line: a reader skips the line
        // and counts it, where the type's own exception went past every reader.
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            throw new FormatException("Not a ledger line: " + exception.Message, exception);
        }
    }

    /// <summary><see cref="Parse(byte[])"/>, or null for a line every reader skips.</summary>
    internal static HistoryLine? TryParse(ReadOnlySpan<byte> utf8)
    {
        try
        {
            return Parse(utf8.ToArray());
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static readonly HashSet<string> RosterMembers = new(StringComparer.Ordinal) { "t", "hash", "suite", "ids", "slots", "names", "features", "sources" };
    private static readonly HashSet<string> ScenariosMembers = new(StringComparer.Ordinal) { "t", "ids", "names", "features", "sources" };
    private static readonly HashSet<string> SetsMembers = new(StringComparer.Ordinal) { "t", "calls", "sets" };
    private static readonly HashSet<string> DroppedMembers = new(StringComparer.Ordinal) { "t", "ids" };
    private static readonly HashSet<string> BridgeMembers = new(StringComparer.Ordinal) { "set", "ordered", "shapes", "callSets", "deps", "calls" };

    /// <summary>
    /// Whether a line this build reads says more than it knows of one of its kind: a later Kronikol's member, which would be
    /// lost from a line written again from what was read, and which nothing here can cut an entry from. A run line's own
    /// members are carried through (<see cref="HistoryRun.Unknown"/>), so of a run its bridges are what is asked.
    /// </summary>
    internal static bool SaysMore(ReadOnlySpan<byte> line, HistoryLineKind kind)
    {
        try
        {
            var reader = new Utf8JsonReader(line);
            reader.Read();
            if (kind != HistoryLineKind.Run)
                return MoreThan(kind switch { HistoryLineKind.Roster => RosterMembers, HistoryLineKind.Scenarios => ScenariosMembers, HistoryLineKind.Dropped => DroppedMembers, _ => SetsMembers }, ref reader);
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var bridges = reader.ValueTextEquals("bridge"u8);
                reader.Read();
                if (!bridges || reader.TokenType != JsonTokenType.StartObject)
                {
                    reader.Skip();
                    continue;
                }
                while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                {
                    reader.Read();
                    if (reader.TokenType == JsonTokenType.StartObject && MoreThan(BridgeMembers, ref reader))
                        return true;
                    reader.Skip();
                }
            }
            return false;
        }
        catch (InvalidOperationException)
        {
            // A member whose name is no text, which none of these is.
            return true;
        }

        // From the start of an object to its end, or to the first member not among those known.
        static bool MoreThan(HashSet<string> known, ref Utf8JsonReader reader)
        {
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                if (!known.Contains(reader.GetString()!))
                    return true;
                reader.Skip();
            }
            return false;
        }
    }

    /// <summary>What kind of line a <c>t</c> names.</summary>
    internal static HistoryLineKind KindOf(string? t) => t switch
    {
        "header" => HistoryLineKind.Header,
        "roster" => HistoryLineKind.Roster,
        "run" => HistoryLineKind.Run,
        "shapes" => HistoryLineKind.Shapes,
        "scenarios" => HistoryLineKind.Scenarios,
        "sets" => HistoryLineKind.Sets,
        "dropped" => HistoryLineKind.Dropped,
        _ => HistoryLineKind.Other
    };

    /// <summary>
    /// The kind, id and suite of a line without parsing the rest of it — the run line's bulk is its
    /// positional arrays, and the reader has to bucket a line by suite before it decides whether the
    /// window wants it parsed (§2.6). A line whose members another writer put in another order, <c>jq -S</c> or a script that
    /// sorts keys, is read as far as it takes to find them.
    /// </summary>
    public static (HistoryLineKind? Kind, string? Id, string? Suite, bool SuiteIsNull) Peek(string line)
    {
        var (kind, id, suite, suiteNull, _, _) = Peek(line, throughBranch: false);
        return (kind, id, suite, suiteNull);
    }

    /// <summary>
    /// <see cref="Peek(string)"/>, reading on to a run line's branch. A run is read against the runs of one
    /// stream that were appended before it, so the reader indexes every run line by id and by stream, and
    /// both sit ahead of the positional arrays that are the bulk of the line.
    /// </summary>
    internal static (HistoryLineKind? Kind, string? Id, string? Suite, bool SuiteIsNull, string? Branch) PeekRun(string line)
    {
        var (kind, id, suite, suiteNull, branch, _) = Peek(line, throughBranch: true);
        return (kind, id, suite, suiteNull, branch);
    }

    /// <summary>
    /// The rule a run line's fingerprints were made by: the built-in version, and the hash of the consumer's patterns or null
    /// for none. Searched for and not read up to, since both stand behind the arrays that are the bulk of the line; a string
    /// in the line cannot hold either name in its quotes, which JSON escapes. Null for a line that names no version, whose
    /// fingerprints (before 3.14.0) nothing Kronikol keeps can be compared with.
    /// </summary>
    internal static (int Version, string? Hash)? PeekRule(ReadOnlySpan<byte> line)
    {
        var at = line.IndexOf("\"shapeVersion\":"u8);
        if (at < 0 || !System.Buffers.Text.Utf8Parser.TryParse(line[(at + 15)..], out int version, out _))
            return null;
        at = line.IndexOf("\"shapeRules\":\""u8);
        if (at < 0)
            return (version, null);
        var hash = line[(at + 14)..];
        var end = hash.IndexOf((byte)'"');
        return end > 0 ? (version, Encoding.UTF8.GetString(hash[..end])) : (version, null);
    }

    /// <summary><see cref="PeekRule(ReadOnlySpan{byte})"/> of a line held as text.</summary>
    internal static (int Version, string? Hash)? PeekRule(string line)
    {
        const string versionName = "\"shapeVersion\":";
        const string rulesName = "\"shapeRules\":\"";
        var at = line.IndexOf(versionName, StringComparison.Ordinal);
        if (at < 0)
            return null;
        at += versionName.Length;
        var end = at;
        while (end < line.Length && char.IsAsciiDigit(line[end]))
            end++;
        if (!int.TryParse(line.AsSpan(at, end - at), NumberStyles.None, CultureInfo.InvariantCulture, out var version))
            return null;

        at = line.IndexOf(rulesName, StringComparison.Ordinal);
        if (at < 0)
            return (version, null);
        at += rulesName.Length;
        end = line.IndexOf('"', at);
        return end > at ? (version, line[at..end]) : (version, null);
    }

    /// <summary>
    /// The hash of the roster a run line names, by a search of its text (<see cref="PeekRule"/>); null when it names none.
    /// </summary>
    internal static string? PeekRoster(string line) => PeekString(line, "\"roster\":\"");

    /// <summary>The same of a line whose oldest writer, by the version it names, did not find every project's suite (#194), as one that names none did not; null on any other.</summary>
    internal static string? PeekRosterFromBefore(string line)
    {
        const string oldest = "\"oldestGenerator\":\"";
        return HistoryLedger.IsFromBeforeSuitesWereFound(PeekString(line, line.Contains(oldest, StringComparison.Ordinal) ? oldest : "\"generator\":\"")) ? PeekRoster(line) : null;
    }

    /// <summary>Whether the oldest writer a line of a suite names did not find every project's suite, and so found this one; null on a line that names none, a tool's from before 5.17.0.</summary>
    internal static bool? PeekIsFromBefore(string line)
    {
        const string oldest = "\"oldestGenerator\":\"";
        return PeekString(line, line.Contains(oldest, StringComparison.Ordinal) ? oldest : "\"generator\":\"") is { } generator ? HistoryLedger.IsFromBeforeSuitesWereFound(generator) : null;
    }

    /// <summary>The commit a run line names, by a search of its text; null where it names none.</summary>
    internal static string? PeekCommit(string line) => PeekString(line, "\"commit\":\"");

    /// <summary>Whether a run line says what its scenarios' ids were before (<see cref="HistoryRun.Aliases"/>).</summary>
    internal static bool HasAliases(string line) => line.Contains("\"aliases\":{", StringComparison.Ordinal);

    private static string? PeekString(string line, string name)
    {
        var at = line.IndexOf(name, StringComparison.Ordinal);
        if (at < 0)
            return null;
        at += name.Length;
        var end = line.IndexOf('"', at);
        return end > at ? line[at..end] : null;
    }

    /// <summary>The consumer's patterns a run line records, read alone (<see cref="PeekRule"/>); null when it records none.</summary>
    internal static IReadOnlyList<HistoryShapeTemplate>? PeekTemplates(string line) =>
        line.Contains("\"shapeTemplates\":", StringComparison.Ordinal) ? PeekTemplates(Encoding.UTF8.GetBytes(line)) : null;

    /// <summary><see cref="PeekTemplates(string)"/> of a line's bytes.</summary>
    internal static IReadOnlyList<HistoryShapeTemplate>? PeekTemplates(ReadOnlySpan<byte> line)
    {
        var name = "\"shapeTemplates\":"u8;
        var at = line.IndexOf(name);
        if (at < 0)
            return null;
        try
        {
            // One value is read, and what follows it on the line is never looked at.
            var reader = new Utf8JsonReader(line[(at + name.Length)..]);
            using var templates = JsonDocument.ParseValue(ref reader);
            return TemplatesOf(templates.RootElement);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// <see cref="PeekRun"/> with when the run ended, which Kronikol writes ahead of the branch; null for a line that says it later, or
    /// does not say it as a time.
    /// </summary>
    internal static (HistoryLineKind? Kind, string? Id, string? Suite, string? Branch, DateTimeOffset? At) PeekRunLine(string line)
    {
        var (kind, id, suite, _, branch, at) = Peek(line, throughBranch: true);
        return (kind, id, suite, branch, at);
    }

    private static (HistoryLineKind? Kind, string? Id, string? Suite, bool SuiteIsNull, string? Branch, DateTimeOffset? At) Peek(string line, bool throughBranch)
    {
        ArgumentNullException.ThrowIfNull(line);
        return Peek(Encoding.UTF8.GetBytes(line), throughBranch);
    }

    /// <summary><see cref="Peek(string)"/> of a line's bytes, reading on to a run's branch when <paramref name="throughBranch"/>.</summary>
    internal static (HistoryLineKind? Kind, string? Id, string? Suite, bool SuiteIsNull, string? Branch, DateTimeOffset? At) Peek(ReadOnlySpan<byte> line, bool throughBranch)
    {
        try
        {
            var reader = new Utf8JsonReader(line, new JsonReaderOptions { AllowTrailingCommas = false });
            HistoryLineKind? kind = null;
            string? id = null;
            string? suite = null;
            string? branch = null;
            DateTimeOffset? at = null;
            var suiteNull = false;
            var suiteSeen = false;
            var branchSeen = false;
            var depth = 0;

            // Everything the reader needs to bucket the line: its kind, its id and its suite, and the branch of a run being indexed
            // by stream as well. A line of Kronikol's has them ahead of all else.
            bool Found() => kind is not null && id is not null && suiteSeen && (!throughBranch || kind != HistoryLineKind.Run || branchSeen);

            while (!Found() && reader.Read())
            {
                if (reader.TokenType == JsonTokenType.StartObject) { depth++; continue; }
                if (reader.TokenType == JsonTokenType.EndObject) { depth--; continue; }
                if (depth != 1 || reader.TokenType != JsonTokenType.PropertyName)
                    continue;

                var name = reader.GetString();
                if (!reader.Read()) break;
                switch (name)
                {
                    case "t":
                        // A kind this build does not know is a newer writer's line, read past; a "t" that is no string
                        // makes no ledger line (until #192 R1 it threw out of the read).
                        if (reader.TokenType != JsonTokenType.String)
                            return (null, null, null, false, null, null);
                        kind = KindOf(reader.GetString());
                        // Neither of these has an id, a hash or a suite to look for.
                        if (kind is HistoryLineKind.Scenarios or HistoryLineKind.Sets or HistoryLineKind.Dropped)
                            return (kind, null, null, false, null, null);
                        if (kind == HistoryLineKind.Other)
                        {
                            // Read to its end, as nothing parses it later: torn, it is damage, as a torn line of a known
                            // kind is when it is parsed, and not a newer writer's line to keep for good.
                            while (reader.Read()) { }
                            return (kind, null, null, false, null, null);
                        }
                        break;
                    case "id":
                        id = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                        break;
                    case "hash":
                        id = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                        break;
                    case "suite":
                        suiteNull = reader.TokenType == JsonTokenType.Null;
                        suite = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                        suiteSeen = true;
                        break;
                    case "at" when throughBranch:
                        if (reader.TokenType == JsonTokenType.String
                            && DateTimeOffset.TryParse(reader.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var ended))
                            at = ended;
                        else reader.TrySkip();
                        break;
                    case "branch" when throughBranch:
                        if (reader.TokenType == JsonTokenType.String) branch = reader.GetString();
                        else reader.TrySkip();
                        branchSeen = true;
                        break;
                    default:
                        reader.TrySkip();
                        break;
                }
            }

            return (kind, id, suite, suiteNull, branch, at);
        }
        // The second for a string that is no text: half of an emoji's two escapes.
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return (null, null, null, false, null, null);
        }
    }

    /// <summary>Parses a fragment document.</summary>
    public static HistoryFragment ParseFragment(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var document = JsonDocument.Parse(json);
            return ParseFragment(document.RootElement);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            throw new FormatException("Not a Kronikol history fragment: " + exception.Message, exception);
        }
    }

    /// <summary>
    /// Parses a fragment's bytes as they are in its file, without a string of the whole document. A byte that is no UTF-8 costs
    /// a character and not the run, as it did when the file was read as text.
    /// </summary>
    internal static HistoryFragment ParseFragment(byte[] utf8)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        var body = utf8.AsMemory(utf8.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0);
        try
        {
            using var document = JsonDocument.Parse(body);
            return ParseFragment(document.RootElement);
        }
        catch (JsonException exception)
        {
            throw new FormatException("Not a Kronikol history fragment: " + exception.Message, exception);
        }
        catch (InvalidOperationException)
        {
            return ParseFragment(Encoding.UTF8.GetString(body.Span));
        }
    }

    private static HistoryFragment ParseFragment(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("historyFormatVersion", out var versionElement)
            || !root.TryGetProperty("roster", out var rosterElement)
            || !root.TryGetProperty("run", out var runElement))
            throw new FormatException("Not a Kronikol history fragment: it needs historyFormatVersion, roster and run.");

        if (versionElement.ValueKind != JsonValueKind.Number || !versionElement.TryGetInt32(out var version))
            throw new FormatException("The fragment declares a historyFormatVersion that is not a number.");

        var roster = ParseElement(rosterElement).Roster ?? throw new FormatException("The fragment's roster is not a roster.");
        var run = ParseElement(runElement).Run ?? throw new FormatException("The fragment's run is not a run.");
        var shapes = root.TryGetProperty("shapes", out var shapesElement) && shapesElement.ValueKind == JsonValueKind.Object
            ? ParseElement(shapesElement).Shapes ?? throw new FormatException("The fragment's shapes are not a shapes line.")
            : null;
        if (run.Bridge is { Count: > 0 } && root.TryGetProperty("bridgeShapes", out var bridgeShapesElement) && bridgeShapesElement.ValueKind == JsonValueKind.Array)
        {
            // The bridges' calls, which the run line names by hash, are held on the bridges again as they were when
            // the run made them.
            var byHash = bridgeShapesElement.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object)
                .Select(e => ParseElement(e).Shapes).OfType<HistoryShapes>()
                .GroupBy(s => s.Hash, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            run = run with
            {
                Bridge = run.Bridge.ToDictionary(p => p.Key,
                    p => p.Value.ShapesHash is { } hash && byHash.TryGetValue(hash, out var held) ? p.Value with { Shapes = held } : p.Value,
                    StringComparer.Ordinal)
            };
        }
        if (root.TryGetProperty("partialThreshold", out var threshold) && threshold.ValueKind == JsonValueKind.Number)
            run = run with { PartialThreshold = threshold.GetDouble() };
        if (root.TryGetProperty("reordered", out var reordered) && reordered.ValueKind == JsonValueKind.True)
            run = run with { KeepsOrder = true };
        var report = OptionalString(root, "report");
        var earlier = Reports.EarlierProcess.Parse(root, report, run.Suite, OptionalString(root, "host"));
        return new HistoryFragment(version, roster, run, shapes)
        {
            Generator = OptionalString(root, "generator"),
            Host = OptionalString(root, "host"),
            RawCalls = ParseRawCalls(root, roster.Ids.Count),
            Report = report,
            Process = report is null ? null : Reports.EarlierProcess.NumberAfter(earlier),
            ProcessId = OptionalString(root, "processId"),
            ResultsHash = OptionalString(root, "resultsHash"),
            TestKeys = ParseTestKeys(root, roster.Ids.Count),
            EarlierProcesses = earlier
        };
    }

    /// <summary>The fragment's <c>testIds</c>, null when it has none or they are not one a position.</summary>
    private static string?[]? ParseTestKeys(JsonElement root, int positions) =>
        OptionalString(root, "testIds") is { } text && text.Split(' ', StringSplitOptions.RemoveEmptyEntries) is var keys && keys.Length == positions
            ? [.. keys.Select(key => key == "-" ? null : key)]
            : null;

    private static HistoryLine ParseElement(JsonElement element)
    {
        // Of two of them the first, which is the one a peek goes by; the document gives the last.
        var kindElement = element.ValueKind == JsonValueKind.Object ? element.EnumerateObject().FirstOrDefault(member => member.NameEquals("t")).Value : default;
        if (kindElement.ValueKind != JsonValueKind.String)
            throw new FormatException("A ledger line is an object with a \"t\" property.");

        return kindElement.GetString() switch
        {
            "header" => new HistoryLine(HistoryLineKind.Header,
                Version: element.TryGetProperty("historyFormatVersion", out var version) && version.ValueKind == JsonValueKind.Number ? version.GetInt32() : null,
                Generator: OptionalString(element, "generator")),
            "roster" => new HistoryLine(HistoryLineKind.Roster, Roster: ParseRoster(element)),
            "run" => new HistoryLine(HistoryLineKind.Run, Run: ParseRun(element)),
            "shapes" => new HistoryLine(HistoryLineKind.Shapes, Shapes: new HistoryShapes { Hash = RequiredString(element, "hash"), Calls = Strings(element, "calls") ?? [] }),
            "scenarios" => new HistoryLine(HistoryLineKind.Scenarios) { Scenarios = ParseScenarios(element) },
            "sets" => new HistoryLine(HistoryLineKind.Sets) { Sets = ParseSets(element) },
            "dropped" => new HistoryLine(HistoryLineKind.Dropped) { Dropped = Strings(element, "ids") ?? throw new FormatException("A dropped line needs ids.") },
            // No kind of its own: whoever reads a ledger's lines from outside reads past it, as an older Kronikol does.
            "pruned" => new HistoryLine(HistoryLineKind.Other) { Pruned = ParsePruned(element) },
            // A newer writer's kind: read past, and kept as it is by a rewrite (#192 R1).
            _ => new HistoryLine(HistoryLineKind.Other)
        };
    }

    private static HistoryRoster ParseRoster(JsonElement element)
    {
        var ids = Strings(element, "ids") ?? throw new FormatException("A roster needs ids.");
        var slots = element.TryGetProperty("slots", out var slotsElement) && slotsElement.ValueKind == JsonValueKind.Array
            ? slotsElement.EnumerateArray().Select(s => s.GetInt32()).ToArray()
            : NumberSlots(ids);
        var names = Strings(element, "names") ?? new string[ids.Length];
        var features = Strings(element, "features") ?? new string[ids.Length];
        var sources = Sources(element) ?? new string?[ids.Length];

        if (slots.Length != ids.Length || names.Length != ids.Length || features.Length != ids.Length || sources.Length != ids.Length)
            throw new FormatException("A roster's positional arrays do not agree in length.");

        return new HistoryRoster
        {
            Hash = RequiredString(element, "hash"),
            Suite = OptionalString(element, "suite"),
            Ids = ids,
            Slots = slots,
            Names = names.Select(n => n ?? "").ToArray(),
            Features = features.Select(f => f ?? "").ToArray(),
            Sources = sources
        };
    }

    private static string?[]? Sources(JsonElement element) =>
        element.TryGetProperty("sources", out var sources) && sources.ValueKind == JsonValueKind.Array
            ? sources.EnumerateArray().Select(s => s.ValueKind == JsonValueKind.String ? s.GetString() : null).ToArray()
            : null;

    private static HistoryScenarios ParseScenarios(JsonElement element)
    {
        var ids = Strings(element, "ids") ?? throw new FormatException("A scenarios line needs ids.");
        var names = Strings(element, "names") ?? throw new FormatException("A scenarios line needs names.");
        var features = Strings(element, "features") ?? new string[ids.Length];
        var sources = Sources(element) ?? new string?[ids.Length];
        if (names.Length != ids.Length || features.Length != ids.Length || sources.Length != ids.Length)
            throw new FormatException("A scenarios line's arrays do not agree in length.");
        return new HistoryScenarios(ids.Select((id, i) => new HistoryRosterEntry(id, names[i], features[i] ?? "", sources[i])).ToArray());
    }

    private static HistorySets ParseSets(JsonElement element)
    {
        var calls = new List<KeyValuePair<string, string>>();
        if (element.TryGetProperty("calls", out var callsElement) && callsElement.ValueKind == JsonValueKind.Object)
            foreach (var call in callsElement.EnumerateObject())
                calls.Add(new KeyValuePair<string, string>(call.Name, call.Value.GetString() ?? throw new FormatException("A call of a sets line is no text.")));
        var sets = new List<KeyValuePair<string, IReadOnlyList<string>>>();
        if (element.TryGetProperty("sets", out var setsElement) && setsElement.ValueKind == JsonValueKind.Object)
            foreach (var set in setsElement.EnumerateObject())
                sets.Add(new KeyValuePair<string, IReadOnlyList<string>>(set.Name, set.Value.EnumerateArray().Select(c => c.GetString() ?? throw new FormatException("A set names a call by its hash.")).ToArray()));
        return new HistorySets(calls, sets);
    }

    private static int[] NumberSlots(string[] ids)
    {
        var slots = new int[ids.Length];
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < ids.Length; i++)
        {
            seen.TryGetValue(ids[i], out var holders);
            slots[i] = holders;
            seen[ids[i]] = holders + 1;
        }
        return slots;
    }

    private static HistoryRun ParseRun(JsonElement element)
    {
        var errorText = new Dictionary<string, string>(StringComparer.Ordinal);
        if (element.TryGetProperty("errorText", out var errorTextElement) && errorTextElement.ValueKind == JsonValueKind.Object)
            foreach (var pair in errorTextElement.EnumerateObject())
                if (pair.Value.ValueKind == JsonValueKind.String)
                    errorText[pair.Name] = pair.Value.GetString()!;

        var at = RequiredString(element, "at");
        if (!DateTimeOffset.TryParseExact(at, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsedAt)
            && !DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out parsedAt))
            throw new FormatException($"A run's \"at\" is not a timestamp: {at}");

        var shapeSet = Strings(element, "shapeSet");
        return new HistoryRun
        {
            Id = RequiredString(element, "id"),
            Suite = OptionalString(element, "suite"),
            Partial = element.TryGetProperty("partial", out var partial) && partial.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? partial.GetBoolean()
                : null,
            At = parsedAt,
            Branch = OptionalString(element, "branch"),
            Commit = OptionalString(element, "commit"),
            Provider = OptionalString(element, "provider"),
            Url = OptionalString(element, "url"),
            Shards = element.TryGetProperty("shards", out var shards) && shards.ValueKind == JsonValueKind.Number ? shards.GetInt32() : 1,
            RosterHash = RequiredString(element, "roster"),
            Results = RequiredString(element, "results"),
            Attempts = OptionalString(element, "attempts") ?? "",
            Durations = element.TryGetProperty("durations", out var durations) && durations.ValueKind == JsonValueKind.Array
                ? durations.EnumerateArray().Select(d => d.ValueKind == JsonValueKind.Number ? (int?)d.GetInt32() : null).ToArray()
                : null,
            Calls = element.TryGetProperty("calls", out var calls) && calls.ValueKind == JsonValueKind.Array
                ? calls.EnumerateArray().Select(c => c.ValueKind == JsonValueKind.Number ? c.GetInt32() : 0).ToArray()
                : null,
            ShapeSet = shapeSet,
            ShapeOrdered = Strings(element, "shapeOrdered"),
            // Lines from before the rule was recorded (3.9.0 to 3.13.0) were made by rule 1.
            ShapeVersion = element.TryGetProperty("shapeVersion", out var shapeVersion) && shapeVersion.ValueKind == JsonValueKind.Number
                ? shapeVersion.GetInt32()
                : shapeSet is null ? null : 1,
            ShapeRules = element.TryGetProperty("shapeRules", out var shapeRules) && shapeRules.ValueKind == JsonValueKind.String ? shapeRules.GetString() : null,
            Errors = element.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array
                ? errors.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : null).ToArray()
                : null,
            ErrorText = errorText,
            Deps = Strings(element, "deps"),
            ShapesHash = OptionalString(element, "shapes"),
            CallSets = Told(CallSetsOf(element, "callSets"), shapeSet),
            Bridge = element.TryGetProperty("bridge", out var bridge) && bridge.ValueKind == JsonValueKind.Object ? ParseBridges(bridge) : null,
            ServiceId = element.TryGetProperty("serviceId", out var serviceId) && serviceId.ValueKind == JsonValueKind.String ? serviceId.GetString() : null,
            Generator = OptionalString(element, "generator"),
            OldestGenerator = OptionalString(element, "oldestGenerator"),
            ShapeTemplates = element.TryGetProperty("shapeTemplates", out var templates) ? TemplatesOf(templates) : null,
            Aliases = element.TryGetProperty("aliases", out var aliases) && aliases.ValueKind == JsonValueKind.Object ? AliasesOf(aliases) : null,
            Unknown = UnknownMembers(element, RunMembers)
        };
    }

    /// <summary>A run line's <c>shapeTemplates</c>; null when they are no list.</summary>
    private static IReadOnlyList<HistoryShapeTemplate>? TemplatesOf(JsonElement templates) =>
        templates.ValueKind == JsonValueKind.Array
            ? templates.EnumerateArray()
                .Where(t => t.ValueKind == JsonValueKind.Object)
                .Select(t => new HistoryShapeTemplate(OptionalString(t, "pattern") ?? "", OptionalString(t, "placeholder") ?? ""))
                .ToArray()
            : null;

    /// <summary>
    /// A run line's aliases, old id to new; null when none. A name given twice is read once, its later value, as a JSON
    /// reader reads one; a member that is no string, or whose name or value is empty, maps nothing.
    /// </summary>
    private static IReadOnlyDictionary<string, string>? AliasesOf(JsonElement aliases)
    {
        Dictionary<string, string>? read = null;
        foreach (var alias in aliases.EnumerateObject())
            if (alias.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(alias.Name) && alias.Value.GetString() is { } to
                && !string.IsNullOrWhiteSpace(to))
                (read ??= new Dictionary<string, string>(StringComparer.Ordinal))[alias.Name] = to;
        return read;
    }

    /// <summary>The members of <paramref name="element"/> outside <paramref name="known"/>, as raw JSON; null when there are none.</summary>
    private static IReadOnlyList<KeyValuePair<string, string>>? UnknownMembers(JsonElement element, HashSet<string> known)
    {
        List<KeyValuePair<string, string>>? unknown = null;
        foreach (var member in element.EnumerateObject())
            if (!known.Contains(member.Name))
                (unknown ??= []).Add(new KeyValuePair<string, string>(member.Name, member.Value.GetRawText()));
        return unknown;
    }

    private static IReadOnlyList<IReadOnlyList<int>?>? CallSetsOf(JsonElement element, string name) =>
        element.TryGetProperty(name, out var callSets) && callSets.ValueKind == JsonValueKind.Array
            ? callSets.EnumerateArray().Select(set => set.ValueKind == JsonValueKind.Array
                ? (IReadOnlyList<int>)set.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Number).Select(i => i.GetInt32()).ToArray()
                : null).ToArray()
            : null;

    /// <summary>
    /// The call sets of a line, by what its fingerprints say of the empty ones. Beside a fingerprint of some calls an empty set is
    /// null: until 5.36.4 a fold of shards gave a shard that named no calls an empty list, and calls a line does not name are not
    /// calls nobody made. Beside the fingerprint of no calls there are none, named or not.
    /// </summary>
    private static IReadOnlyList<IReadOnlyList<int>?>? Told(IReadOnlyList<IReadOnlyList<int>?>? callSets, IReadOnlyList<string>? fingerprints) =>
        callSets?.Select((set, i) => set is { Count: > 0 } || i >= (fingerprints?.Count ?? 0) ? set : fingerprints![i] == HistorySets.NoCalls ? [] : null).ToArray();

    /// <summary>A run line's bridges; an entry that is not an object is skipped, as a line's other members are.</summary>
    private static Dictionary<string, HistoryBridge> ParseBridges(JsonElement element)
    {
        var bridges = new Dictionary<string, HistoryBridge>(StringComparer.Ordinal);
        foreach (var rule in element.EnumerateObject())
        {
            if (rule.Value.ValueKind != JsonValueKind.Object) continue;
            var entry = rule.Value;
            Dictionary<string, string>? deps = null;
            if (entry.TryGetProperty("deps", out var depsElement) && depsElement.ValueKind == JsonValueKind.Object)
            {
                deps = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var pair in depsElement.EnumerateObject())
                    if (pair.Value.ValueKind == JsonValueKind.String)
                        deps[pair.Name] = pair.Value.GetString()!;
            }
            var set = Strings(entry, "set");
            bridges[rule.Name] = new HistoryBridge
            {
                ShapeSet = set,
                ShapeOrdered = Strings(entry, "ordered"),
                ShapesHash = OptionalString(entry, "shapes"),
                CallSets = Told(CallSetsOf(entry, "callSets"), set),
                Deps = deps is { Count: > 0 } ? deps : null,
                Calls = entry.TryGetProperty("calls", out var callsElement) && callsElement.ValueKind == JsonValueKind.Array ? CountsOf(callsElement) : null
            };
        }
        return bridges;
    }

    /// <summary>
    /// A bridge's call counts, one per position; null when any entry is no whole number, since leaving that one out would
    /// read every count after it at the position before.
    /// </summary>
    private static IReadOnlyList<int>? CountsOf(JsonElement calls)
    {
        var counts = new int[calls.GetArrayLength()];
        var i = 0;
        foreach (var count in calls.EnumerateArray())
            if (count.ValueKind != JsonValueKind.Number || !count.TryGetInt32(out counts[i++]))
                return null;
        return counts;
    }

    private static string RequiredString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new FormatException($"A ledger line is missing \"{name}\".");

    private static string? OptionalString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string[]? Strings(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.String ? v.GetString()! : "").ToArray()
            : null;
}
