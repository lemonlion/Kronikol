using System.Buffers;
using System.Globalization;
using System.Text.Json;
using Kronikol.Tracking;
using static Kronikol.DefaultDiagramsFetcher;

namespace Kronikol.Reports.Merge;

/// <summary>
/// The walker: a report read one scenario at a time (plans/LARGE_SHARDS_MERGE_PLAN.md 5.1 to 5.4).
/// </summary>
/// <remarks>
/// <para>Until 5.35.1 the reader held a shard three times over (the decoded text as one string, a <see cref="JsonDocument"/> of
/// it, and the model), so a shard of more than 1,073,741,791 characters of JSON stopped the merge with "Out of memory." (#244).
/// The walker reads the decoded UTF-8 through a <see cref="JsonWindow"/> and parses each scenario, each internal-flow segment,
/// each whole-test-flow fragment, each background call and each small top-level value alone, handing it to the element readers
/// that read the whole document before, so every compatibility rule is the one it was.</para>
///
/// <para>It answers as reading the whole document answered, for every input:</para>
/// <list type="bullet">
/// <item>A key that is not read is stepped over token by token, so it costs time and not memory.</item>
/// <item>A key given twice is read as <see cref="JsonElement.TryGetProperty(string, out JsonElement)"/> read it: the last one
/// wins, and what an earlier <c>features</c>, <c>scenarios</c>, <c>background</c>, <c>interactions</c>,
/// <c>internalFlowSegments</c> or <c>wholeTestFlow</c> gave is dropped, errors included.</item>
/// <item>The gates run in their old order once <c>features</c> starts, over the keys met before it; when one has not been met,
/// the top level is scanned once more for those keys alone. A gate key met again after <c>features</c> that would change the
/// answer reads the file again under the answer the whole file gives.</item>
/// <item>The background's calls follow every scenario's, wherever the file puts the block.</item>
/// <item>A broken file reports what parsing it whole reported first: its first syntax error, then a gate, then the first value
/// the model could not take, in the order the model was built. A value's error is held while the rest of the file is walked
/// for its syntax, which is all reading it whole would have checked first.</item>
/// </list>
/// </remarks>
public static partial class MergeableReportReader
{
    /// <summary>The largest the window grew in the last read on this thread, in bytes: what the facts hold the walker to.</summary>
    [ThreadStatic]
    internal static long LastWindowHighWater;

    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = ReportGenerator.DataFileMaxDepth };
    private static readonly JsonReaderOptions ReaderOptions = new() { MaxDepth = ReportGenerator.DataFileMaxDepth };

    private const string NotAReport = "Not a recognised Kronikol test-run report (missing 'features').";

    /// <summary>The top-level keys the model reads besides the walked ones, kept in one small document.</summary>
    private static readonly HashSet<string> RootFields = new(StringComparer.Ordinal)
    {
        "kronikolVersion", "suite", "startTime", "endTime", "componentRelationships", "wholeTestVisualization", "ciMetadata",
        "environment", "runIds", "suiteFoundSince", "suites", "serviceId", "parties", "shapeTemplates", ReportOptionsData.Key, "diagnostics", "earlierProcesses", "partial"
    };

    /// <summary>A feature's own keys the model reads; <c>scenarios</c> is walked.</summary>
    private static readonly HashSet<string> FeatureFields = new(StringComparer.Ordinal)
    {
        "name", "suite", "stableIdName", "nameGenerated", "endpoint", "description", "sourceFile", "tags", "labels", "categories"
    };

    /// <summary>
    /// Reads a mergeable report from the UTF-8 JSON <paramref name="open"/> gives. It may be called a second time, to look at
    /// the top level again when a gate key was not met before <c>features</c>.
    /// </summary>
    internal static MergeableReport Read(Func<Stream> open)
    {
        LastWindowHighWater = 0;
        var first = Walk(open, known: null);
        return first.Report ?? Walk(open, first.Restart).Report!;
    }

    private readonly record struct WalkResult(MergeableReport? Report, Gates? Restart);

    private static WalkResult Walk(Func<Stream> open, Gates? known)
    {
        using var stream = open();
        using var window = new JsonWindow(stream);
        try
        {
            return WalkRoot(open, window, known);
        }
        finally
        {
            LastWindowHighWater = Math.Max(LastWindowHighWater, window.HighWater);
        }
    }

    private static WalkResult WalkRoot(Func<Stream> open, JsonWindow window, Gates? known)
    {
        var reader = window.Start(ReaderOptions);
        if (!window.Read(ref reader))
            throw new JsonException("The report holds no JSON.");

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            // Not an object: its syntax is checked to the end first, as parsing it whole did, and then it is no report.
            SkipRest(window, ref reader);
            ReadToEnd(window, ref reader);
            throw new FormatException(NotAReport);
        }

        var seen = new Gates();
        Gates? decided = known;
        var tentative = false;
        Exception? gateFailure = null;

        var rootBytes = new ArrayBufferWriter<byte>();
        using var rootWriter = new Utf8JsonWriter(rootBytes);
        rootWriter.WriteStartObject();

        List<Batch> features = [];
        var background = new Batch(infersAssertions: false);
        var segments = new Dictionary<string, JsonElement>();
        var wholeTestFlow = new Dictionary<string, WholeTestFlowFragment>();
        Exception? wholeTestFlowFailure = null;

        while (true)
        {
            window.ReadToken(ref reader);
            if (reader.TokenType == JsonTokenType.EndObject)
                break;

            var name = reader.GetString()!;
            window.Item = $"the report's '{name}'";
            switch (name)
            {
                case "features":
                    seen.SawFeatures = true;
                    if (decided is null)
                    {
                        // The gates, in their old order, before any scenario is read.
                        tentative = known is null && seen.Complete;
                        decided = known ?? (seen.Complete ? seen.Copy() : Prescan(open));
                        if (decided.Failure() is { } failure)
                            gateFailure = new FormatException(failure);
                    }
                    if (gateFailure is not null)
                        window.SkipValue(ref reader);
                    else
                        features = ReadFeatures(window, ref reader, decided.InfersAssertions);
                    break;

                case "background":
                    if (gateFailure is not null)
                        window.SkipValue(ref reader);
                    else
                        background = ReadBackground(window, ref reader);
                    break;

                case "internalFlowSegments":
                    segments = new Dictionary<string, JsonElement>();
                    if (gateFailure is not null || window.Peek(ref reader) != JsonTokenType.StartObject)
                        window.SkipValue(ref reader);
                    else
                        ReadEntries(window, ref reader, "internal-flow segment", (string key, ref Utf8JsonReader valueReader) =>
                            segments[key] = JsonElement.ParseValue(ref valueReader));
                    break;

                case "wholeTestFlow":
                    wholeTestFlow = new Dictionary<string, WholeTestFlowFragment>();
                    wholeTestFlowFailure = null;
                    if (gateFailure is not null || window.Peek(ref reader) != JsonTokenType.StartObject)
                    {
                        window.SkipValue(ref reader);
                        break;
                    }
                    var fragments = wholeTestFlow;
                    ReadEntries(window, ref reader, "whole-test-flow fragment", (string key, ref Utf8JsonReader valueReader) =>
                    {
                        using var value = JsonDocument.ParseValue(ref valueReader);
                        if (wholeTestFlowFailure is not null)
                            return;
                        try
                        {
                            fragments[key] = ReadWholeTestFlowEntry(value.RootElement);
                        }
                        catch (Exception exception) when (exception is not OutOfMemoryException)
                        {
                            wholeTestFlowFailure = exception;
                        }
                    });
                    break;

                case "mergeableFormatVersion" or "formatVersion":
                    seen.Note(name, window, ref reader);
                    break;

                default:
                    if (name == "kronikolVersion")
                        seen.NoteKronikolVersion(window, ref reader, rootWriter);
                    else if (RootFields.Contains(name) && gateFailure is null)
                    {
                        if (name == "componentRelationships")
                            seen.SawRelationships = true;
                        window.ReadWholeValue(ref reader);
                        using var value = JsonDocument.ParseValue(ref reader);
                        rootWriter.WritePropertyName(name);
                        value.RootElement.WriteTo(rootWriter);
                    }
                    else
                    {
                        if (name == "componentRelationships")
                            seen.SawRelationships = true;
                        window.SkipValue(ref reader);
                    }
                    break;
            }
        }

        // Only whitespace may follow the root object, and reading to the end is what makes the decoder check a compressed
        // file's declared length or a gzip file's trailer, as reading the whole text did.
        ReadToEnd(window, ref reader);

        if (!seen.SawFeatures)
            throw new FormatException(NotAReport);

        // A gate key met again after the features may change the answer: the whole file's answer is the one that holds.
        if (tentative && (seen.Failure() != decided!.Failure() || seen.InfersAssertions != decided.InfersAssertions))
        {
            if (seen.Failure() is { } final)
                throw new FormatException(final);
            return new WalkResult(null, seen);
        }

        if (gateFailure is not null)
            throw gateFailure;
        foreach (var feature in features)
            if (feature.Held is not null)
                throw feature.Held;
        if (background.Held is not null)
            throw background.Held;

        rootWriter.WriteEndObject();
        rootWriter.Flush();
        using var rootDocument = JsonDocument.Parse(rootBytes.WrittenMemory, DocumentOptions);
        return new WalkResult(Build(rootDocument.RootElement, decided!.InfersAssertions, features, background, segments,
            () => wholeTestFlowFailure is null ? wholeTestFlow : throw wholeTestFlowFailure), null);
    }

    /// <summary>The gate keys alone, from the top of the file to its end, every other value stepped over.</summary>
    private static Gates Prescan(Func<Stream> open)
    {
        var gates = new Gates();
        using var stream = open();
        using var window = new JsonWindow(stream);
        try
        {
            var reader = window.Start(ReaderOptions);
            if (!window.Read(ref reader) || reader.TokenType != JsonTokenType.StartObject)
                return gates;

            while (true)
            {
                window.ReadToken(ref reader);
                if (reader.TokenType == JsonTokenType.EndObject)
                    return gates;

                var name = reader.GetString()!;
                window.Item = $"the report's '{name}'";
                switch (name)
                {
                    case "mergeableFormatVersion" or "formatVersion":
                        gates.Note(name, window, ref reader);
                        break;
                    case "kronikolVersion":
                        gates.NoteKronikolVersion(window, ref reader, rootWriter: null);
                        break;
                    default:
                        gates.SawFeatures |= name == "features";
                        gates.SawRelationships |= name == "componentRelationships";
                        window.SkipValue(ref reader);
                        break;
                }
            }
        }
        finally
        {
            LastWindowHighWater = Math.Max(LastWindowHighWater, window.HighWater);
        }
    }

    private static void SkipRest(JsonWindow window, ref Utf8JsonReader reader)
    {
        if (reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray))
            return;
        var depth = 1;
        while (depth > 0)
        {
            window.ReadToken(ref reader);
            if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                depth++;
            else if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray)
                depth--;
        }
    }

    private static void ReadToEnd(JsonWindow window, ref Utf8JsonReader reader)
    {
        window.Item = "what follows the report";
        if (window.Read(ref reader))
            throw new JsonException("The report holds more than one JSON value.");
    }

    private static List<Batch> ReadFeatures(JsonWindow window, ref Utf8JsonReader reader, bool infersAssertions)
    {
        var features = new List<Batch>();
        if (window.Peek(ref reader) != JsonTokenType.StartArray)
        {
            window.SkipValue(ref reader);
            return features;
        }

        window.ReadToken(ref reader);
        while (true)
        {
            var next = window.Peek(ref reader);
            if (next == JsonTokenType.EndArray)
            {
                window.ReadToken(ref reader);
                return features;
            }

            var batch = new Batch(infersAssertions);
            features.Add(batch);
            var index = features.Count;
            window.Item = string.Create(CultureInfo.InvariantCulture, $"feature {index:N0}");
            if (next != JsonTokenType.StartObject)
            {
                // What reading it whole did with such an element: hand it to the feature code, which refuses it.
                window.ReadWholeValue(ref reader);
                using var odd = JsonDocument.ParseValue(ref reader);
                batch.Try(() => batch.AddWholeFeature(odd.RootElement));
                continue;
            }

            window.ReadToken(ref reader);
            string? featureName = null;
            var fieldBytes = new ArrayBufferWriter<byte>();
            using (var fieldWriter = new Utf8JsonWriter(fieldBytes))
            {
                fieldWriter.WriteStartObject();
                while (true)
                {
                    window.ReadToken(ref reader);
                    if (reader.TokenType == JsonTokenType.EndObject)
                        break;

                    var member = reader.GetString()!;
                    var feature = featureName is null ? string.Create(CultureInfo.InvariantCulture, $"feature {index:N0}") : $"feature '{featureName}'";
                    if (member == "scenarios")
                    {
                        ReadScenarios(window, ref reader, batch, feature);
                        continue;
                    }

                    window.Item = $"the '{member}' of {feature}";
                    if (!FeatureFields.Contains(member))
                    {
                        window.SkipValue(ref reader);
                        continue;
                    }

                    window.ReadWholeValue(ref reader);
                    using var value = JsonDocument.ParseValue(ref reader);
                    if (member == "name")
                        featureName = value.RootElement.ValueKind == JsonValueKind.String ? value.RootElement.GetString() : null;
                    fieldWriter.WritePropertyName(member);
                    value.RootElement.WriteTo(fieldWriter);
                }
                fieldWriter.WriteEndObject();
            }

            using var fields = JsonDocument.Parse(fieldBytes.WrittenMemory, DocumentOptions);
            batch.Try(() => batch.Feature = BuildFeature(fields.RootElement, batch.Scenarios));
        }
    }

    /// <summary>A feature's <c>scenarios</c>, each read alone; a second one replaces what the first gave, as it always did.</summary>
    private static void ReadScenarios(JsonWindow window, ref Utf8JsonReader reader, Batch batch, string feature)
    {
        batch.Reset();
        if (window.Peek(ref reader) != JsonTokenType.StartArray)
        {
            window.SkipValue(ref reader);
            return;
        }

        window.ReadToken(ref reader);
        var count = 0;
        while (window.Peek(ref reader) != JsonTokenType.EndArray)
        {
            window.Item = string.Create(CultureInfo.InvariantCulture, $"scenario {++count:N0} of {feature}");
            window.ReadWholeValue(ref reader);
            using var scenario = JsonDocument.ParseValue(ref reader);
            batch.Try(() => batch.AddScenario(scenario.RootElement));
        }
        window.ReadToken(ref reader);
    }

    /// <summary>The background block's calls, each read alone; its other keys are not read, as they never were.</summary>
    private static Batch ReadBackground(JsonWindow window, ref Utf8JsonReader reader)
    {
        var batch = new Batch(infersAssertions: false);
        if (window.Peek(ref reader) != JsonTokenType.StartObject)
        {
            window.SkipValue(ref reader);
            return batch;
        }

        window.ReadToken(ref reader);
        while (true)
        {
            window.ReadToken(ref reader);
            if (reader.TokenType == JsonTokenType.EndObject)
                return batch;

            var member = reader.GetString()!;
            window.Item = $"the background's '{member}'";
            if (member != "interactions")
            {
                window.SkipValue(ref reader);
                continue;
            }

            batch.Reset();
            if (window.Peek(ref reader) != JsonTokenType.StartArray)
            {
                window.SkipValue(ref reader);
                continue;
            }

            window.ReadToken(ref reader);
            var paths = new List<string?>();
            var count = 0;
            while (window.Peek(ref reader) != JsonTokenType.EndArray)
            {
                window.Item = string.Create(CultureInfo.InvariantCulture, $"background call {++count:N0}");
                window.ReadWholeValue(ref reader);
                using var call = JsonDocument.ParseValue(ref reader);
                batch.Try(() => ReadInteraction(call.RootElement, TestIdentityScope.UnknownTestName, TestIdentityScope.UnknownTestId,
                    batch.Interactions, paths, batch.Notes, warmUpCalls: null));
            }
            window.ReadToken(ref reader);
        }
    }

    private delegate void EntryReader(string key, ref Utf8JsonReader reader);

    /// <summary>Each entry of the object after the reader's token, its value whole in the window and the reader on its first token.</summary>
    private static void ReadEntries(JsonWindow window, ref Utf8JsonReader reader, string kind, EntryReader entry)
    {
        window.ReadToken(ref reader);
        while (true)
        {
            window.ReadToken(ref reader);
            if (reader.TokenType == JsonTokenType.EndObject)
                return;
            var key = reader.GetString()!;
            window.Item = $"{kind} '{key}'";
            window.ReadWholeValue(ref reader);
            entry(key, ref reader);
        }
    }

    private static Feature BuildFeature(JsonElement fe, List<Scenario> scenarios) => new()
    {
        DisplayName = GetString(fe, "name") ?? "",
        // whose feature it is, in a merged file of several suites (#152)
        Suite = GetString(fe, "suite") is { Length: > 0 } suite ? suite : null,
        // the name the run's ids were computed from, where it was not the name (plans/REPORT_UI_FIXES_PLAN.md N3)
        StableIdName = GetString(fe, "stableIdName"),
        // a name its lane made, which the merge pairs by the name its ids key on (plans/TITLES_AS_WRITTEN_PLAN.md 4.5)
        NameGenerated = fe.TryGetProperty("nameGenerated", out var generated) && generated.ValueKind == JsonValueKind.True,
        Endpoint = GetString(fe, "endpoint"),
        Description = GetString(fe, "description"),
        SourceFile = GetString(fe, "sourceFile"),
        Tags = ReadTags(fe, attempt: null),
        Scenarios = scenarios.ToArray()
    };

    private static MergeableReport Build(JsonElement root, bool infersAssertions, List<Batch> batches, Batch background,
        Dictionary<string, JsonElement> segments, Func<Dictionary<string, WholeTestFlowFragment>> wholeTestFlow)
    {
        var all = new Batch(infersAssertions);
        var features = new List<Feature>();
        foreach (var batch in batches)
        {
            all.Absorb(batch);
            features.Add(batch.Feature!);
        }
        // The calls of no scenario: the run's background block, expired calls among them. Read back as the store holds them,
        // under the unknown test id, after every scenario's wherever the file puts the block, so the merged report writes its
        // own block from them; until 4.3.0 a merged report had none.
        all.Absorb(background);
        var said = ReadDiagnostics(root).ToList();

        return new MergeableReport
        {
            KronikolVersion = GetString(root, "kronikolVersion") ?? "",
            Suite = GetString(root, "suite"),
            StartTime = ReadDate(root, "startTime"),
            EndTime = ReadDate(root, "endTime"),
            Features = features.ToArray(),
            Diagrams = all.Diagrams.ToArray(),
            ComponentRelationships = ReadRelationships(root),
            InternalFlowSegments = segments,
            WholeTestFlow = wholeTestFlow(),
            WholeTestVisualization = ReadEnum(GetString(root, "wholeTestVisualization"), WholeTestFlowVisualization.None),
            CiMetadata = ReadCiMetadata(root),
            Environment = ReadEnvironment(root),
            ServiceId = GetString(root, "serviceId"),
            Parties = ReadParties(root),
            ShapeTemplates = ReadShapeTemplates(root),
            PlantUmlServer = root.TryGetProperty(ReportOptionsData.Key, out var reportOptions) && reportOptions.ValueKind == JsonValueKind.Object
                ? GetString(reportOptions, ReportOptionsData.Server)
                : null,
            OptionsSet = ReportOptionsData.OfReport(root),
            RunIds = ReadRunIds(root),
            SuiteFoundSince = GetString(root, "suiteFoundSince"),
            Suites = [.. EnumerateArray(root, "suites").Where(part => part.ValueKind == JsonValueKind.Object)
                .Select(part => new SuitePart(GetString(part, "suite") is { Length: > 0 } suite ? suite : null, ReadDate(part, "startTime"), ReadDate(part, "endTime"), ReadCiMetadata(part), ReadRunIds(part), ReadInt(part, ReportOptionsData.ExpectedTests),
                    GetString(part, "suiteFoundSince"), GetString(part, "kronikolVersion")))],
            EarlierProcesses = EarlierProcess.Parse(root, report: null, GetString(root, "suite"), host: null),
            LacksTestsOf = EnumerateArray(root, "suites").Any()
                ? [.. EnumerateArray(root, "suites").Where(part => part.ValueKind == JsonValueKind.Object && IsPartial(part)).Select(part => GetString(part, "suite") is { Length: > 0 } suite ? suite : null)]
                : IsPartial(root) ? [GetString(root, "suite") is { Length: > 0 } its ? its : null] : [],
            Interactions = all.Interactions.ToArray(),
            StepPaths = all.StepPaths,
            WarmUp = all.WarmUpCalls.Count == 0 && all.WarmUpScenarios.Count == 0
                ? WarmUpResult.None
                : new WarmUpResult(all.WarmUpCalls, all.WarmUpScenarios),
            Annotations = all.Annotations,
            PayloadsCompressed = all.Notes.CompressedPayloads,
            HoldsUnmarkedDefaults = DefaultsWithoutAMark(said, features),
            Diagnostics = [.. said, .. DefaultedResultDiagnostics(all.DefaultedResults), .. all.Notes.Diagnostics()]
        };
    }

    private static bool IsPartial(JsonElement of) => of.TryGetProperty("partial", out var partial) && partial.ValueKind == JsonValueKind.True;

    private static string[] ReadRunIds(JsonElement of) =>
        [.. EnumerateArray(of, "runIds").Where(id => id.ValueKind == JsonValueKind.String).Select(id => id.GetString()!).Where(id => id.Length > 0)];

    /// <summary>
    /// What one feature's scenarios, or the background's calls, add to the report, kept apart until the key that gave them is
    /// known to be the last of its name, and with the first error they met.
    /// </summary>
    private sealed class Batch(bool infersAssertions)
    {
        public List<Scenario> Scenarios { get; private set; } = [];
        public List<DiagramAsCode> Diagrams { get; private set; } = [];
        public List<RequestResponseLog> Interactions { get; private set; } = [];
        public Dictionary<string, List<string?>> StepPaths { get; private set; } = new(StringComparer.Ordinal);
        public Dictionary<Guid, WarmUpMark> WarmUpCalls { get; private set; } = new();
        public Dictionary<string, double> WarmUpScenarios { get; private set; } = new(StringComparer.Ordinal);
        public Dictionary<string, List<ReportGenerator.ScenarioAnnotation>> Annotations { get; private set; } = new(StringComparer.Ordinal);
        public List<string> DefaultedResults { get; private set; } = [];
        public ParseNotes Notes { get; private set; } = new() { InfersAssertions = infersAssertions };
        public Feature? Feature { get; set; }

        /// <summary>The first error this batch met; what follows it is not read into the model, only walked.</summary>
        public Exception? Held { get; private set; }

        public void Reset()
        {
            Scenarios = [];
            Diagrams = [];
            Interactions = [];
            StepPaths = new(StringComparer.Ordinal);
            WarmUpCalls = new();
            WarmUpScenarios = new(StringComparer.Ordinal);
            Annotations = new(StringComparer.Ordinal);
            DefaultedResults = [];
            Notes = new() { InfersAssertions = infersAssertions };
            Held = null;
        }

        public void Try(Action read)
        {
            if (Held is not null)
                return;
            try
            {
                read();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                Held = exception;
            }
        }

        /// <summary>A feature read whole, as it was when its element is not an object.</summary>
        public void AddWholeFeature(JsonElement fe)
        {
            foreach (var se in EnumerateArray(fe, "scenarios"))
                AddScenario(se);
            Feature = BuildFeature(fe, Scenarios);
        }

        public void AddScenario(JsonElement se)
        {
            var scenario = ReadScenario(se, Notes);
            Scenarios.Add(scenario);
            if (ReadDouble(se, "warmUpSeconds") is double warmUpSeconds and > 0)
                WarmUpScenarios[scenario.Id] = warmUpSeconds * 1000;

            if (!DeclaresAResult(se))
                DefaultedResults.Add(scenario.DisplayName.Length > 0 ? scenario.DisplayName : scenario.Id);

            if (se.TryGetProperty("diagrams", out var diags) && diags.ValueKind == JsonValueKind.Array)
                foreach (var d in diags.EnumerateArray())
                    Diagrams.Add(new DiagramAsCode(scenario.Id, "", Payload(d, Notes) ?? ""));

            ReadInteractions(se, scenario.DisplayName, scenario.Id, Interactions, StepPaths, Notes, WarmUpCalls);
            ReadAnnotations(se, scenario.Id, Annotations, Notes);
        }

        /// <summary>Another batch's yield after this one's, keys written later winning as they did in one pass.</summary>
        public void Absorb(Batch other)
        {
            Diagrams.AddRange(other.Diagrams);
            Interactions.AddRange(other.Interactions);
            foreach (var (key, value) in other.StepPaths)
                StepPaths[key] = value;
            foreach (var (key, value) in other.WarmUpCalls)
                WarmUpCalls[key] = value;
            foreach (var (key, value) in other.WarmUpScenarios)
                WarmUpScenarios[key] = value;
            foreach (var (key, value) in other.Annotations)
                Annotations[key] = value;
            DefaultedResults.AddRange(other.DefaultedResults);
            Notes.Absorb(other.Notes);
        }
    }

    /// <summary>The keys the gates read, as met; each the last of its name.</summary>
    private sealed class Gates
    {
        public bool SawFeatures { get; set; }
        public bool SawRelationships { get; set; }
        public JsonElement? MergeableVersion { get; private set; }
        public JsonElement? FormatVersion { get; private set; }
        public bool SawKronikolVersion { get; private set; }
        public string? KronikolVersion { get; private set; }

        /// <summary>Whether every key a gate reads has been met, so the gates can run on what was met.</summary>
        public bool Complete => MergeableVersion is not null && FormatVersion is not null && SawKronikolVersion;

        /// <summary>A shard written before the data file marked its assertions (#145) reads a step without a keyword as one.</summary>
        public bool InfersAssertions => !AssertionMark.MarksAssertions(KronikolVersion);

        public Gates Copy() => (Gates)MemberwiseClone();

        public void Note(string name, JsonWindow window, ref Utf8JsonReader reader)
        {
            window.ReadWholeValue(ref reader);
            var value = JsonElement.ParseValue(ref reader);
            if (name == "mergeableFormatVersion")
                MergeableVersion = value;
            else
                FormatVersion = value;
        }

        public void NoteKronikolVersion(JsonWindow window, ref Utf8JsonReader reader, Utf8JsonWriter? rootWriter)
        {
            window.ReadWholeValue(ref reader);
            using var value = JsonDocument.ParseValue(ref reader);
            SawKronikolVersion = true;
            KronikolVersion = value.RootElement.ValueKind == JsonValueKind.String ? value.RootElement.GetString() : null;
            if (rootWriter is null)
                return;
            rootWriter.WritePropertyName("kronikolVersion");
            value.RootElement.WriteTo(rootWriter);
        }

        /// <summary>The message of the first gate that refuses the report, in the order they always ran, or null.</summary>
        public string? Failure()
        {
            // Every report states a version at its root, and its schema asks for one. A file with features and none is somebody
            // else's: the specifications file, which the advice below would tell to turn on a switch that is on, or a merge
            // fragment of Kronikol4J's, which has a shard's shape and other keys inside, and read as one feature with no name, no
            // times and every result Passed.
            if (MergeableVersion is null && FormatVersion is null && !SawKronikolVersion)
                return "Not a recognised Kronikol test-run report: it states no version (formatVersion, kronikolVersion or " +
                       "mergeableFormatVersion at its root)." +
                       (SawRelationships ? " A merge fragment of Kronikol4J's is merged by kronikol4j merge." : "");

            if (MergeableVersion is null && !SawRelationships)
                return "This report was not produced with GenerateMergeableData enabled, so it lacks the data needed to " +
                       "reconstruct a full combined report. Re-run the tests with ReportConfigurationOptions.GenerateMergeableData = true.";

            // The same gate `kronikol query` applies, and it was missing here — so a shard declaring a version
            // this build does not understand was read anyway, and the merge then re-stamped its output as
            // version 1, laundering the unknown format past the gate for every reader downstream.
            if (MergeableVersion is { } mergeable)
            {
                if (mergeable.ValueKind != JsonValueKind.Number || !mergeable.TryGetInt32(out var declared))
                    return "This report declares a mergeableFormatVersion that is not a number, so it is not a mergeable " +
                           "report this build can read.";

                if (declared != MergeableFormatVersion)
                    return $"This report declares mergeableFormatVersion {declared}; this build of Kronikol writes and reads " +
                           $"{MergeableFormatVersion}. Upgrade Kronikol to merge it.";
            }

            // The report's own shape version, gated for the same reason.
            if (FormatVersion is { } format)
            {
                if (format.ValueKind != JsonValueKind.Number || !format.TryGetInt32(out var shape))
                    return "This report declares a formatVersion that is not a number.";

                // 2 is 1 with payloads that may be compressed in place (ReportPayloads), inflated by Payload; 3 is a compressed
                // file's JSON, whose empty keys may be left out, which every helper reads as null or empty.
                if (!ReportPayloads.Reads(shape))
                    return $"This report declares formatVersion {shape}; this build of Kronikol understands " +
                           $"{ReportPayloads.ReadVersions}. Upgrade Kronikol to merge it.";
            }

            return null;
        }
    }
}
