using System.Globalization;
using System.Buffers;
using Kronikol.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Kronikol.Query;

/// <summary>
/// Builds a <see cref="ReportIndex"/> in one forward pass over the file, without ever holding the whole
/// document in memory.
///
/// <para>The reader works on a window of the file that is refilled as it advances, so all parsing state
/// lives out here rather than on the stack — hence the explicit container stack instead of the recursive
/// descent this shape invites. The window grows when a single token will not fit: a report's diagrams are
/// one JSON string each and run to megabytes, which is exactly the case a fixed buffer gets wrong.</para>
/// </summary>
internal static class ReportScanner
{
    /// <summary>
    /// A version field that is present and is not an integer. Distinct from null, which means the key was
    /// absent - a file written before the shape was versioned. A file that declares a version this tool
    /// cannot read is refused; a file that declares none is read on its merits.
    /// </summary>
    internal const int UnreadableVersion = -1;

    /// <summary>
    /// The release that gave every report step attribution and assertion failure detail (3.0.47). A file
    /// written by this Kronikol or later carries both keys whether or not the run had anything to put in
    /// them, so its version alone settles the question the per-key markers can only answer in the
    /// affirmative.
    /// </summary>
    private static readonly Version StepAttributionSince = new(3, 0, 47);

    /// <summary>
    /// Whether the Kronikol named in the report's root <c>kronikolVersion</c> wrote step attribution.
    /// A version that is absent, or that does not parse, is not evidence either way - and the per-key
    /// markers still answer for those files, exactly as they did before.
    /// </summary>
    internal static bool WritesStepAttribution(string? kronikolVersion) =>
        AtLeast(kronikolVersion, StepAttributionSince);

    /// <summary>
    /// The first Kronikol whose mergeable file carried the traffic. A shard written before it has no
    /// <c>httpInteractions</c> by construction, and its emptiness is not a run that captured nothing.
    /// </summary>
    private static readonly Version MergeableTrafficSince = new(3, 1, 0);

    /// <summary>
    /// Whether the report can carry interactions at all. A standard report always could; the mergeable
    /// format could not before 3.1.0, and a file that cannot carry traffic must not be read as a run that
    /// lost all of it. A mergeable file whose version is absent or unreadable is not evidence either way,
    /// and is treated as one that may carry none.
    /// </summary>
    internal static bool CarriesInteractions(ReportIndex index) =>
        index.MergeableFormatVersion is null || AtLeast(index.KronikolVersion, MergeableTrafficSince);

    /// <summary>
    /// The first Kronikol that marked the run's first-call warm-up (plans/WARM_UP_PLAN.md R1). A report it wrote carries
    /// <c>warmUpSeconds</c> on every scenario that paid one, so a scenario without it paid none; before it, nothing says.
    /// </summary>
    private static readonly Version WarmUpSince = new(4, 8, 0);

    /// <summary>
    /// Whether the report says how much of each scenario's time was the run's first-call warm-up: written by a Kronikol that
    /// marks it, or carrying a mark. A version that is absent or does not parse is evidence only through its marks.
    /// </summary>
    internal static bool MarksWarmUp(ReportIndex index) =>
        AtLeast(index.KronikolVersion, WarmUpSince) || index.Scenarios.Any(s => s.WarmUpSeconds is not null);

    private static bool AtLeast(string? kronikolVersion, Version floor)
    {
        if (string.IsNullOrWhiteSpace(kronikolVersion))
            return false;

        // 3.4.1-beta.2+build7 is 3.4.1 for this question: a prerelease of a version that writes
        // something writes it too.
        var core = kronikolVersion.Split('-', '+')[0].Trim();
        return Version.TryParse(core, out var version) && version >= floor;
    }

    private const int InitialWindow = 128 * 1024;

    /// <summary>A lower cap on the window than <see cref="Array.MaxLength"/>, for the fact that refuses a value too long to read.</summary>
    internal static readonly AsyncLocal<int?> WindowCapForTests = new();

    public static ReportIndex Scan(string path)
    {
        using var file = OpenShared(path);
        var index = new ReportIndex { Path = path, FileLength = file.Length, LastWriteUtc = File.GetLastWriteTimeUtc(file.SafeFileHandle) };
        var walker = new Walker(index);

        // A JSON file is read where it lies, its offsets positions in the file. A compressed one is decoded on this thread
        // as the scan reads it (the allocation guards count per thread), and what it decodes is kept in a snapshot that the
        // offsets index instead (plans/REPORT_FORMAT_PLAN.md 4.4).
        using var content = ReportFileFormat.Open(file);
        var snapshot = content.Form == ReportForm.Json ? null : new ReportSnapshot();
        var stream = snapshot is null ? content.Stream : new SnapshotTee(content.Stream, snapshot);

        var buffer = ArrayPool<byte>.Shared.Rent(InitialWindow);
        try
        {
            var state = new JsonReaderState(new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, MaxDepth = Reports.ReportGenerator.DataFileMaxDepth });
            var filled = 0;
            long windowStart = content.Start;
            var eof = false;

            while (true)
            {
                if (!eof)
                {
                    var read = stream.Read(buffer, filled, buffer.Length - filled);
                    filled += read;
                    if (read == 0)
                        eof = true;
                }

                var reader = new Utf8JsonReader(buffer.AsSpan(0, filled), eof, state);
                walker.Consume(ref reader, windowStart);
                state = reader.CurrentState;
                var consumed = (int)reader.BytesConsumed;

                if (eof && consumed >= filled)
                    break;

                if (consumed == 0 && filled == buffer.Length)
                {
                    // One token is larger than the whole window — a diagram, almost always. Double and retry, worked out in
                    // long and capped at the largest array, so a token past 1 GiB is refused by name where the doubling went
                    // negative and the pool threw (plans/LARGE_SHARDS_MERGE_PLAN.md 5.1, #244).
                    var cap = WindowCapForTests.Value ?? Array.MaxLength;
                    if (buffer.Length >= cap)
                        throw new ReportDecodeException(
                            string.Create(CultureInfo.InvariantCulture, $"One value in this report is more than {cap:N0} bytes of JSON, more than one value can be read at once."));
                    var bigger = ArrayPool<byte>.Shared.Rent((int)Math.Min((long)buffer.Length * 2, cap));
                    buffer.AsSpan(0, filled).CopyTo(bigger);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = bigger;
                    continue;
                }

                if (eof && consumed == 0)
                    break;

                Buffer.BlockCopy(buffer, consumed, buffer, 0, filled - consumed);
                filled -= consumed;
                windowStart += consumed;
            }

            // One streaming pass over one handle, and the sharing below lets a run overwrite the file under
            // it - on Linux nothing ever stopped that. The same handle then reads the new bytes, so an index
            // built across an overwrite is half of one report and half of another.
            ThrowIfChanged(file, index);
        }
        catch
        {
            snapshot?.Dispose();
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        snapshot?.Complete();
        index.Form = content.Form;
        index.Snapshot = snapshot;
        index.JsonLength = snapshot?.Length ?? index.FileLength - content.Start;
        walker.Finish();
        index.SettleAssertionMarks();
        return index;
    }

    /// <summary>
    /// How the tool opens a report: sharing everything, deletion included. With read-sharing only, a query
    /// in flight when a run finished cost that run its report on Windows - the overwrite failed, and so
    /// would a move. What makes it safe is <see cref="ThrowIfChanged"/> at every point the index is trusted.
    /// </summary>
    internal static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>Throws when the open file is not the one <paramref name="index"/> was built from - by length, or by when it was last written.</summary>
    internal static void ThrowIfChanged(FileStream stream, ReportIndex index)
    {
        if (stream.Length != index.FileLength || File.GetLastWriteTimeUtc(stream.SafeFileHandle) != index.LastWriteUtc)
            throw new ReportChangedException(index.Path);
    }

    /// <summary>
    /// The <c>b:</c> address of a body: the first four bytes of the SHA-1 of its UTF-8 form. A body's identity
    /// is its content. Eight hex characters of SHA-1 name it in five tokens and collide at a rate no report
    /// reaches; the point is that two identical bodies get one address, so an agent that has read one has read
    /// all of them. Takes the bytes rather than a string because the caller usually has them already, and they
    /// are the same bytes the old string overload encoded, so every address a shipped report contains still
    /// resolves. The function itself lives with the report writer, which puts the same address on a compressed
    /// payload (<see cref="Kronikol.Reports.ReportPayloads.Address"/>).
    /// </summary>
    internal static string HashBody(ReadOnlySpan<byte> utf8) => Kronikol.Reports.ReportPayloads.Address(utf8);

    /// <summary>
    /// Turns the token stream into entities. Position is tracked as a list of path segments — property
    /// names and array indices — so a value can be dispatched on where it sits rather than on how it was
    /// reached, which is what lets the walk survive the window being refilled underneath it.
    /// </summary>
    private sealed class Walker(ReportIndex index)
    {
        private readonly List<Container> _containers = [];
        private readonly List<string?> _path = [];
        private readonly List<StepEntry> _stepStack = [];

        private ScenarioEntry? _scenario;
        private InteractionEntry? _interaction;
        private AnnotationEntry? _annotation;
        private AttachmentEntry? _attachment;
        private ReportDiagnosticEntry? _diagnostic;
        private ReportPartyEntry? _party;
        private (string? Pattern, string? Placeholder)? _template;
        private string _featureName = "";
        private string[] _featureTags = [];
        private readonly List<string> _pendingFeatureTags = [];
        private string? _featureSourceFile;
        private int _scenarioOrdinal;
        private int _interactionOrdinal;
        private int _backgroundOrdinal;
        private Wrapper? _wrapper;

        /// <summary>
        /// A compressed payload being read (#85, <see cref="Kronikol.Reports.ReportPayloads"/>): an interaction's
        /// <c>content</c> or a scenario's <c>diagrams</c> entry written as <c>{"$h", "$n", "$z"}</c>. The object's
        /// byte range becomes the payload's slice, which <see cref="PayloadReader"/> inflates when a command reads
        /// it; the address and the length come from the wrapper's own keys, so building the index inflates nothing.
        /// </summary>
        private sealed class Wrapper
        {
            public long Start;
            public int Depth;
            public bool IsDiagram;
            public string? Hash;
            public int? Length;
            public string? Z;
        }

        private struct Container
        {
            public bool IsArray;
            public int Index;
            public string? Property;
        }

        public void Consume(ref Utf8JsonReader reader, long windowStart)
        {
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.PropertyName:
                        SetProperty(ref reader);
                        break;

                    case JsonTokenType.StartObject:
                    case JsonTokenType.StartArray:
                        // A root `features` array is what makes the file a run. `_path` holds only "$" while
                        // we are inside the root object, so this is the root-member test - the same depth
                        // rule that keeps the schema file's nested `properties.features` invisible.
                        if (_path.Count == 1 && reader.TokenType == JsonTokenType.StartArray && CurrentSegment() == "features")
                            index.HasFeatures = true;
                        if (reader.TokenType == JsonTokenType.StartObject && _wrapper is null && StartsWrapper() is { } isDiagram)
                            _wrapper = new Wrapper { Start = windowStart + reader.TokenStartIndex, Depth = _containers.Count + 1, IsDiagram = isDiagram };
                        _path.Add(CurrentSegment());
                        _containers.Add(new Container { IsArray = reader.TokenType == JsonTokenType.StartArray });
                        Enter();
                        break;

                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        if (_wrapper is not null && _containers.Count == _wrapper.Depth)
                            EndWrapper(windowStart + reader.BytesConsumed);
                        Leave();
                        _containers.RemoveAt(_containers.Count - 1);
                        _path.RemoveAt(_path.Count - 1);
                        Advance();
                        break;

                    default:
                        Value(ref reader, windowStart);
                        Advance();
                        break;
                }
            }
        }

        public void Finish()
        {
            // A report with no failure detail and no attribution predates the enrichment; say so rather
            // than letting every command silently answer less than it was asked.
            //
            // Zero scenarios used to be treated as "enriched" too, which gave the benefit of the doubt in
            // the one case where doubt was the whole point: it suppressed the only note that would have
            // fired on a file that was not a report at all. The identity gate now refuses those before
            // provenance is written, so the remaining zero-scenario case is a genuine empty run - and an
            // empty run has nothing to be unenriched about, which is what this says.
            if (index.Scenarios.Count == 0 && index.HasFeatures)
                index.Enriched = true;

            // Every marker above is evidence the run PRODUCED something to attribute - a tracked call, a
            // failure, an annotation. A green suite that makes no HTTP calls produces none of them, and
            // read the same as a file written before attribution existed: the banner fired on a report
            // minutes old and told its reader that source locations were absent while the steps beneath
            // it carried them. The report has always said which Kronikol wrote it, and from the release
            // that introduced attribution that is the whole answer, whatever the run happened to do.
            if (WritesStepAttribution(index.KronikolVersion))
                index.Enriched = true;

            // Version 3 leaves out the keys attribution used to be told by when they are empty, and Kronikol4J names its
            // own version (F23): the version is the answer, as the writer's is above.
            if (index.FormatVersion == Kronikol.Reports.ReportPayloads.CompactFormatVersion)
                index.Enriched = true;
        }

        // ─── Position tracking ─────────────────────────────────

        // The scanner's hottest bookkeeping (plans/QUERY_PERF_PLAN.md §3.4): it runs per token over a 100 MB+
        // file, so property names are interned against the closed set the walker dispatches on (no
        // per-name string), array positions travel as a null segment (no Index.ToString() per element),
        // and At is fixed-arity (no params array per call).

        private static readonly Dictionary<string, string> KnownNames = BuildKnownNames();

        private static readonly Dictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> KnownNamesBySpan =
            KnownNames.GetAlternateLookup<ReadOnlySpan<char>>();

        private static Dictionary<string, string> BuildKnownNames()
        {
            // Every name Enter/Leave/Value dispatch on, plus the report's other high-frequency keys.
            string[] names =
            [
                "kronikolVersion", "startTime", "endTime", "mergeableFormatVersion", "formatVersion", "suite", "kind", "message",
                "scenarioId", "name", "relativePath", "mediaType", "index", "text", "key", "value", "type",
                "method", "uri", "serviceName", "callerName", "statusCode", "statusText", "error", "timestamp", "requestResponseId",
                "traceId", "stepPath", "phase", "metaType", "dependencyCategory", "activityTraceId",
                "activitySpanId", "capturedBy", "isUserAction", "durationMs", "content", "keyword", "status",
                "durationSeconds", "failureMessage", "sourceFile", "sourceLine", "bypassReason", "docString", "assertion",
                "id", "stableId", "result", "isHappyPath", "notATest", "errorMessage", "errorStackTrace", "rule",
                "features", "scenarios", "httpInteractions", "annotations", "attachments", "diagnostics",
                "steps", "backgroundSteps", "subSteps", "headers", "tags", "labels", "categories", "exampleValues",
                "diagrams", "comments", "parameters", "attempt", "endedAt",
                // The first-call warm-up marks (plans/WARM_UP_PLAN.md).
                "warmUp", "warmUpSeconds", "shape", "baselineMs", "baselineCalls", "first",
                // Run identity (3.1.0). Interned for the same reason as the rest: the scanner
                // sees these on every report and an uninterned name allocates per document.
                "ciMetadata", "environment", "provider", "buildNumber", "branch", "commitSha",
                "pipelineUrl", "repository", "runId", "runAttempt", "os", "runtime",
                // Who each party is (#190).
                "serviceId", "parties", "kindSource", "note", "callerDependencyCategory", "attributionSource",
                // The run's templating rules (#192).
                "shapeTemplates", "pattern", "placeholder",
                "background", "interactions",
                // A compressed payload's keys (#85).
                "$h", "$n", "$z",
            ];
            var known = new Dictionary<string, string>(names.Length, StringComparer.Ordinal);
            foreach (var name in names)
                known[name] = name;
            return known;
        }

        private void SetProperty(ref Utf8JsonReader reader)
        {
            if (_containers.Count == 0)
                return;
            var top = _containers[^1];
            top.Property = PropertyName(ref reader);
            _containers[^1] = top;
        }

        private static string PropertyName(ref Utf8JsonReader reader)
        {
            // Unescaped chars never outnumber raw UTF-8 bytes, so a short raw value fits the buffer.
            var rawLength = reader.HasValueSequence ? reader.ValueSequence.Length : reader.ValueSpan.Length;
            if (rawLength <= 32)
            {
                Span<char> buffer = stackalloc char[32];
                var written = reader.CopyString(buffer);
                if (KnownNamesBySpan.TryGetValue(buffer[..written], out var known))
                    return known;
                return new string(buffer[..written]);
            }
            return reader.GetString() ?? "";
        }

        /// <summary>The path segment the current position contributes: a name, or null for an array index.</summary>
        private string? CurrentSegment()
        {
            if (_containers.Count == 0)
                return "$";
            var top = _containers[^1];
            return top.IsArray ? null : top.Property ?? "";
        }

        private void Advance()
        {
            if (_containers.Count == 0)
                return;
            var top = _containers[^1];
            if (top.IsArray)
            {
                top.Index++;
                _containers[^1] = top;
            }
        }

        /// <summary>The key of the value currently being read — its property name, or "" under an array.</summary>
        private string Key
        {
            get
            {
                if (_containers.Count == 0)
                    return "";
                var top = _containers[^1];
                return top.IsArray ? "" : top.Property ?? "";
            }
        }

        // Compares the last segments of the path; "#" means "any array index" (a null segment).
        private static bool Matches(string? segment, string tail) =>
            tail == "#" ? segment is null : segment == tail;

        private bool At(string a) =>
            _path.Count >= 1 && Matches(_path[^1], a);

        private bool At(string a, string b) =>
            _path.Count >= 2 && Matches(_path[^2], a) && Matches(_path[^1], b);

        private bool At(string a, string b, string c) =>
            _path.Count >= 3 && Matches(_path[^3], a) && Matches(_path[^2], b) && Matches(_path[^1], c);

        /// <summary>Inside one call of the root <c>background.interactions</c> array, and not deeper.</summary>
        private bool InBackgroundCall() => _path.Count == 4 && At("background", "interactions", "#");

        // ─── Entity lifecycle ──────────────────────────────────

        private void Enter()
        {
            if (At("features", "#"))
            {
                _featureName = "";
                _featureSourceFile = null;
                _featureTags = [];
                _pendingFeatureTags.Clear();
            }
            else if (At("scenarios", "#"))
            {
                _scenario = new ScenarioEntry { Ordinal = _scenarioOrdinal++, FeatureName = _featureName, FeatureTags = _featureTags, FeatureSourceFile = _featureSourceFile };
                _interactionOrdinal = 0;
                _stepStack.Clear();
            }
            else if (At("httpInteractions", "#"))
            {
                _interaction = new InteractionEntry { Ordinal = _interactionOrdinal++ };
            }
            // A call made outside every scenario, in the root background block: the parties verb reads them (5.16.0).
            else if (InBackgroundCall())
            {
                _interaction = new InteractionEntry { Ordinal = _backgroundOrdinal++ };
            }
            else if (At("annotations", "#"))
            {
                _annotation = new AnnotationEntry();
                index.Enriched = true;
            }
            else if (At("attachments", "#"))
            {
                _attachment = new AttachmentEntry();
            }
            else if (At("diagnostics", "#"))
            {
                _diagnostic = new ReportDiagnosticEntry();
            }
            // The root's parties block alone (#190): its rows are no report data, at any other depth or name.
            else if (_path.Count == 2 && _path[1] == "parties")
            {
                index.HasParties = true;
            }
            else if (_path.Count == 3 && At("parties", "#"))
            {
                _party = new ReportPartyEntry();
            }
            // The root's templating rules alone (#192), as the parties block is read.
            else if (_path.Count == 3 && At("shapeTemplates", "#"))
            {
                _template = (null, null);
            }
            else if (InStepArray())
            {
                var step = new StepEntry();
                if (_stepStack.Count > 0)
                    _stepStack[^1].SubSteps.Add(step);
                else if (At("backgroundSteps", "#"))
                    _scenario?.BackgroundSteps.Add(step);
                else
                    _scenario?.Steps.Add(step);
                _stepStack.Add(step);
            }
        }

        private void Leave()
        {
            if (At("features", "#"))
            {
                _featureTags = [];
            }
            else if (At("scenarios", "#"))
            {
                if (_scenario is not null)
                {
                    _scenario.FoldLegacyTags();
                    index.Scenarios.Add(_scenario);
                }
                _scenario = null;
            }
            else if (At("httpInteractions", "#"))
            {
                if (_interaction is not null && _scenario is not null)
                {
                    // A mark of a kind this build does not know is no mark, as the merge reader reads it: an unknown kind read
                    // as a first call (until 4.16.3).
                    if (_interaction.WarmUp is { Kind: not ("first" or "waited") })
                        _interaction.WarmUp = null;
                    _scenario.Interactions.Add(_interaction);
                    RecordBody(_interaction, _scenario);
                }
                _interaction = null;
            }
            else if (InBackgroundCall())
            {
                if (_interaction is not null)
                    index.BackgroundInteractions.Add(_interaction);
                _interaction = null;
            }
            else if (At("annotations", "#"))
            {
                if (_annotation is not null)
                    _scenario?.Annotations.Add(_annotation);
                _annotation = null;
            }
            else if (At("attachments", "#"))
            {
                if (_attachment is not null)
                {
                    if (_stepStack.Count > 0)
                        _stepStack[^1].Attachments.Add(_attachment);
                    else
                        _scenario?.Attachments.Add(_attachment);
                }
                _attachment = null;
            }
            else if (At("diagnostics", "#"))
            {
                if (_diagnostic is not null)
                    index.Diagnostics.Add(_diagnostic);
                _diagnostic = null;
            }
            else if (_path.Count == 3 && At("parties", "#"))
            {
                if (_party is { Name.Length: > 0 })
                    index.Parties.Add(_party);
                _party = null;
            }
            else if (_path.Count == 3 && At("shapeTemplates", "#"))
            {
                // A rule without a pattern is no rule; a missing placeholder is an empty one, as the run reads it.
                if (_template is { Pattern: { } pattern } template)
                    index.ShapeTemplates.Add(new History.HistoryShapeTemplate(pattern, template.Placeholder ?? ""));
                _template = null;
            }
            else if (InStepArray() && _stepStack.Count > 0)
            {
                _stepStack.RemoveAt(_stepStack.Count - 1);
            }
        }

        private bool InStepArray() =>
            At("steps", "#") || At("backgroundSteps", "#") || At("subSteps", "#");

        /// <summary>
        /// Whether the object starting here is a compressed payload: null when it is not, else whether it is a
        /// diagram. Only the places a writer puts one are recognised: an interaction's <c>content</c>, a scenario's or the
        /// root background block's (whose statement heads the service card reads, plans/SERVICE_CARD_PLAN.md A5), and an
        /// entry of its scenario's <c>diagrams</c>.
        /// </summary>
        private bool? StartsWrapper()
        {
            if (_interaction is not null && (At("httpInteractions", "#") || InBackgroundCall()) && Key == "content")
                return false;
            if (_scenario is not null && _interaction is null && At("scenarios", "#", "diagrams"))
                return true;
            return null;
        }

        private static void WrapperValue(Wrapper wrapper, string key, ref Utf8JsonReader reader)
        {
            switch (key)
            {
                case "$h": wrapper.Hash = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; break;
                case "$n": wrapper.Length = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var n) ? n : null; break;
                case "$z":
                    // Kronikol writes $h and $n first. Kept only when they did not come, which a wrapper written by
                    // something else may do, so that EndWrapper can work them out.
                    if ((wrapper.Hash is null || wrapper.Length is null) && reader.TokenType == JsonTokenType.String)
                        wrapper.Z = reader.GetString();
                    break;
            }
        }

        private void EndWrapper(long end)
        {
            var wrapper = _wrapper!;
            _wrapper = null;
            var slice = new Slice(wrapper.Start, (int)(end - wrapper.Start));

            if (wrapper.IsDiagram)
            {
                _scenario?.Diagrams.Add(slice);
                return;
            }

            if (_interaction is null)
                return;

            if ((wrapper.Hash is null || wrapper.Length is null) && wrapper.Z is not null)
            {
                try
                {
                    var text = Kronikol.Reports.ReportPayloads.Inflate(wrapper.Z);
                    wrapper.Hash ??= HashBody(Encoding.UTF8.GetBytes(text));
                    wrapper.Length ??= text.Length;
                }
                catch (Exception e) when (e is FormatException or InvalidDataException)
                {
                    // Not base64 of gzip: the body is recorded without an address, as a body that is not text is.
                }
            }

            _interaction.Body = slice;
            _interaction.BodyHash = wrapper.Hash;
            _interaction.BodyLength = wrapper.Length ?? 0;
        }

        private void RecordBody(InteractionEntry interaction, ScenarioEntry scenario)
        {
            if (interaction.BodyHash is null)
                return;

            if (!index.Bodies.TryGetValue(interaction.BodyHash, out var body))
            {
                body = new BodyEntry { Hash = interaction.BodyHash, Length = interaction.BodyLength, First = interaction.Body };
                index.Bodies[interaction.BodyHash] = body;
            }

            body.Occurrences.Add(interaction.Address(scenario));
        }

        // ─── Values ────────────────────────────────────────────

        private void Value(ref Utf8JsonReader reader, long windowStart)
        {
            var key = Key;

            if (_wrapper is not null)
            {
                if (_containers.Count == _wrapper.Depth)
                    WrapperValue(_wrapper, key, ref reader);
                return;
            }

            if (_path.Count == 1)
            {
                switch (key)
                {
                    case "formatVersion":
                        // Absent means "written before the shape was versioned", which is a real answer;
                        // present-but-not-an-integer means the file is not what it claims, and must not
                        // read the same as absent.
                        index.FormatVersion = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var format)
                            ? format
                            : UnreadableVersion;
                        return;
                    case "kronikolVersion": index.KronikolVersion = reader.GetString(); return;
                    case "suite": index.Suite = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; return;
                    case "serviceId": index.ServiceId = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; return;
                    case "startTime": index.StartTime = reader.GetString(); return;
                    case "endTime": index.EndTime = reader.GetString(); return;
                    case "mergeableFormatVersion":
                        index.Mergeable = true;
                        // Same rule. This used to be `reader.TryGetInt32(out var v) ? v : null`, so a
                        // string, a float or a null landed as null - indistinguishable from a file with
                        // no version at all - and the gate one layer up accepted it silently.
                        index.MergeableFormatVersion = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var version)
                            ? version
                            : UnreadableVersion;
                        return;
                }
            }

            // Run identity sits one level down, and before `features` - so it is in the index by the
            // time any scenario is, whatever the file's size.
            if (_path.Count == 2 && _path[^1] == "ciMetadata")
            {
                switch (key)
                {
                    case "provider": index.CiProvider = reader.GetString(); return;
                    case "branch": index.CiBranch = reader.GetString(); return;
                    case "commitSha": index.CiCommitSha = reader.GetString(); return;
                    case "buildNumber": index.CiBuildNumber = reader.GetString(); return;
                    case "runId": index.CiRunId = reader.GetString(); return;
                    case "runAttempt": index.CiRunAttempt = reader.GetString(); return;
                    case "repository": index.CiRepository = reader.GetString(); return;
                    case "pipelineUrl": index.CiPipelineUrl = reader.GetString(); return;
                }
            }
            else if (_path.Count == 2 && _path[^1] == "environment")
            {
                switch (key)
                {
                    case "os": index.EnvironmentOs = reader.GetString(); return;
                    case "runtime": index.EnvironmentRuntime = reader.GetString(); return;
                }
            }

            if (_template is { } rule && _path.Count == 3)
            {
                var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                switch (key)
                {
                    case "pattern": _template = (text, rule.Placeholder); return;
                    case "placeholder": _template = (rule.Pattern, text); return;
                }
                return;
            }

            if (_party is not null && _path.Count == 3)
            {
                var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                switch (key)
                {
                    case "name": _party.Name = text ?? ""; return;
                    case "id": _party.Id = text; return;
                    case "kind": _party.Kind = text; return;
                    case "kindSource": _party.KindSource = text; return;
                    case "note": _party.Note = text; return;
                }
                return;
            }

            if (_diagnostic is not null)
            {
                switch (key)
                {
                    case "kind": _diagnostic.Kind = reader.GetString() ?? ""; return;
                    case "message": _diagnostic.Message = reader.GetString() ?? ""; return;
                    case "scenarioId": _diagnostic.ScenarioId = reader.GetString(); return;
                }
                return;
            }

            if (_attachment is not null)
            {
                switch (key)
                {
                    case "name": _attachment.Name = reader.GetString() ?? ""; return;
                    case "relativePath": _attachment.RelativePath = reader.GetString() ?? ""; return;
                    case "mediaType": _attachment.MediaType = reader.GetString(); return;
                    case "problem": _attachment.Problem = reader.GetString(); return;
                }
                return;
            }

            if (_annotation is not null)
            {
                switch (key)
                {
                    case "index": _annotation.Index = reader.TryGetInt32(out var i) ? i : 0; return;
                    case "kind": _annotation.Kind = reader.GetString() ?? ""; return;
                    case "text": _annotation.Text = reader.GetString() ?? ""; return;
                }
                return;
            }

            if (_interaction is not null)
            {
                Interaction(_interaction, key, ref reader, windowStart);
                return;
            }

            if (_stepStack.Count > 0)
            {
                Step(_stepStack[^1], key, ref reader);
                return;
            }

            if (_scenario is not null)
            {
                Scenario(_scenario, key, ref reader, windowStart);
                return;
            }

            if (At("features", "#") && key == "name")
            {
                _featureName = reader.GetString() ?? "";
                return;
            }

            // Read before the scenarios array, so every scenario of the feature is built with it.
            if (At("features", "#") && key == "sourceFile")
            {
                _featureSourceFile = reader.GetString();
                return;
            }

            // tags, or labels in a file written before 5.0.0
            if (At("features", "#", "tags") || At("features", "#", "labels"))
            {
                _pendingFeatureTags.Add(reader.GetString() ?? "");
                _featureTags = Kronikol.Reports.ScenarioTags.Merge(_pendingFeatureTags);
            }
        }

        private void Interaction(InteractionEntry interaction, string key, ref Utf8JsonReader reader, long windowStart)
        {
            if (At("warmUp"))
            {
                var mark = interaction.WarmUp ??= new WarmUpEntry();
                switch (key)
                {
                    // Strings only where a string is written: a number here threw out of the whole query (until 4.16.3).
                    case "kind": mark.Kind = reader.TokenType == JsonTokenType.String ? reader.GetString() ?? "" : ""; break;
                    case "shape": mark.Shape = reader.TokenType == JsonTokenType.String ? reader.GetString() ?? "" : ""; break;
                    case "baselineMs": mark.BaselineMs = reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var baseline) ? baseline : 0; break;
                    case "baselineCalls": mark.BaselineCalls = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var calls) ? calls : 0; break;
                    case "first": mark.First = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; break;
                }
                return;
            }

            if (At("headers", "#") && key == "key")
            {
                interaction.HeaderCount++;
                if (!interaction.Headers.Exists)
                    interaction.Headers = TokenSlice(ref reader, windowStart);
                return;
            }

            // Only the call's own members from here, as a scenario's since 4.16.3: an object under a call, such as a
            // testDouble a capturer wrote as one, has members of its own, and a serviceName there renamed the call (#190).
            if (!At("httpInteractions", "#") && !InBackgroundCall())
                return;

            switch (key)
            {
                case "type": interaction.Type = reader.GetString() ?? ""; break;
                case "method": interaction.Method = reader.GetString(); break;
                case "uri": interaction.Uri = reader.GetString() ?? ""; break;
                case "serviceName": interaction.ServiceName = reader.GetString() ?? ""; break;
                case "callerName": interaction.CallerName = reader.GetString() ?? ""; break;
                // Both shapes. From 3.1.0 this is a Number and the label lives in statusText; before
                // that it was the enum NAME or a bare numeric string. GetString() throws
                // InvalidOperationException on a Number token, and the dispatch catch list does not
                // include it - so reading only the new shape would crash the tool on every old report
                // and reading only the old one would crash it on every new one.
                case "statusCode":
                    interaction.StatusCode = reader.TokenType == JsonTokenType.Number
                        ? (reader.TryGetInt32(out var code) ? code.ToString(CultureInfo.InvariantCulture) : null)
                        : reader.GetString();
                    break;
                case "statusText": interaction.StatusText = reader.GetString(); break;
                case "error": interaction.Error = reader.GetString(); break;
                case "timestamp": interaction.Timestamp = reader.GetString(); break;
                case "requestResponseId": interaction.RequestResponseId = NonEmptyId(reader.GetString()); break;
                case "traceId": interaction.TraceId = NonEmptyId(reader.GetString()); break;
                case "stepPath":
                    // Presence of the key, not of a value: a current report writes stepPath on every
                    // interaction and null is a legitimate answer (before the first step, in a step the
                    // report does not list, or attribution that could not be trusted). An older report has
                    // no such key at all.
                    interaction.StepPath = reader.GetString();
                    index.Enriched = true;
                    break;
                case "phase": interaction.Phase = Meaningful(reader.GetString(), "Unknown"); break;
                case "metaType": interaction.MetaType = Meaningful(reader.GetString(), "Default"); break;
                case "dependencyCategory": interaction.DependencyCategory = reader.GetString(); break;
                case "callerDependencyCategory": interaction.CallerDependencyCategory = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; break;
                case "attributionSource": interaction.AttributionSource = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; break;
                case "activityTraceId": interaction.ActivityTraceId = reader.GetString(); break;
                case "activitySpanId": interaction.ActivitySpanId = reader.GetString(); break;
                case "capturedBy": interaction.CapturedBy = reader.GetString(); break;
                case "testDouble": interaction.TestDouble = reader.TokenType == JsonTokenType.String ? reader.GetString() : null; break;
                case "isUserAction": interaction.IsUserAction = reader.TokenType == JsonTokenType.True; break;
                case "durationMs":
                    interaction.DurationMs = reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var ms) ? ms : null;
                    break;
                case "content":
                {
                    if (reader.TokenType != JsonTokenType.String)
                        break;

                    // Every payload in the file passes through here, and all this needs from one is two
                    // numbers. GetString() allocated a UTF-16 copy of the body and HashBody then allocated
                    // a UTF-8 copy of that, so indexing a 142 MB report produced over 300 MB of garbage
                    // before a single question had been answered - the text dropped again immediately,
                    // since what the index keeps is the byte range. Neither copy is needed: the hash is
                    // over exactly the bytes the reader is already sitting on, and the length is a count.
                    if (!reader.ValueIsEscaped && !reader.HasValueSequence)
                    {
                        interaction.BodyLength = Encoding.UTF8.GetCharCount(reader.ValueSpan);
                        interaction.BodyHash = HashBody(reader.ValueSpan);
                    }
                    else
                    {
                        // Escaped, or split across the read window. Decode once, into pooled buffers -
                        // the hash is over the same characters either way, so no `b:` address moves.
                        var raw = (int)(reader.HasValueSequence ? reader.ValueSequence.Length : reader.ValueSpan.Length);
                        var chars = ArrayPool<char>.Shared.Rent(raw);
                        try
                        {
                            var written = reader.CopyString(chars);
                            interaction.BodyLength = written;

                            var utf8 = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(written));
                            try
                            {
                                var encoded = Encoding.UTF8.GetBytes(chars.AsSpan(0, written), utf8);
                                interaction.BodyHash = HashBody(utf8.AsSpan(0, encoded));
                            }
                            finally
                            {
                                ArrayPool<byte>.Shared.Return(utf8);
                            }
                        }
                        finally
                        {
                            ArrayPool<char>.Shared.Return(chars);
                        }
                    }

                    interaction.Body = TokenSlice(ref reader, windowStart);
                    break;
                }
            }
        }

        private void Step(StepEntry step, string key, ref Utf8JsonReader reader)
        {
            if (At("comments"))
            {
                step.Comments.Add(reader.GetString() ?? "");
                return;
            }

            // Parameters are read as flat lines: their structure is deep and every consumer prints them.
            if (_path.Contains("parameters"))
            {
                if (reader.TokenType is JsonTokenType.String or JsonTokenType.Number && key is "name" or "value")
                {
                    // A number as written: ctrf and history quarantine scan outside the query's invariant scope, where
                    // GetDouble().ToString() wrote 1.10 as 1,1 on a German machine (until 4.16.3).
                    var text = reader.TokenType == JsonTokenType.String ? reader.GetString()
                        : reader.HasValueSequence ? Encoding.UTF8.GetString(reader.ValueSequence) : Encoding.UTF8.GetString(reader.ValueSpan);
                    if (!string.IsNullOrEmpty(text))
                        step.Parameters.Add(text);
                }
                return;
            }

            // A step with parameters is also written cut into segments for the HTML's highlighting, and each
            // segment has a `text` of its own (null for a value or a table reference). The step's own `text`
            // is the whole of it; read as the step's text, the last segment used to win.
            if (_path.Contains("textSegments"))
                return;

            switch (key)
            {
                case "keyword": step.Keyword = reader.GetString(); break;
                case "text": step.Text = reader.GetString() ?? ""; break;
                case "status": step.Status = reader.GetString(); break;
                case "durationSeconds":
                    step.DurationSeconds = reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var d) ? d : null;
                    break;
                case "failureMessage":
                    step.FailureMessage = reader.GetString();
                    index.Enriched = true;
                    break;
                case "sourceFile": step.SourceFile = reader.GetString(); break;
                case "sourceLine": step.SourceLine = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var line) ? line : null; break;
                case "assertion": step.Assertion = reader.TokenType == JsonTokenType.True; break;
                case "bypassReason": step.BypassReason = reader.GetString(); break;
                case "docString": step.DocString = reader.GetString(); break;
            }
        }

        private void Scenario(ScenarioEntry scenario, string key, ref Utf8JsonReader reader, long windowStart)
        {
            if (At("tags")) { scenario.Tags.Add(reader.GetString() ?? ""); return; }
            if (At("labels")) { scenario.LegacyLabels.Add(reader.GetString() ?? ""); return; }
            if (At("categories")) { scenario.LegacyCategories.Add(reader.GetString() ?? ""); return; }
            if (At("exampleValues"))
            {
                if (reader.TokenType == JsonTokenType.String)
                    scenario.ExampleValues[key] = reader.GetString() ?? "";
                return;
            }
            if (At("diagrams"))
            {
                if (reader.TokenType == JsonTokenType.String)
                    scenario.Diagrams.Add(TokenSlice(ref reader, windowStart));
                return;
            }
            // Only the scenario's own members from here: an object it holds, such as an outline's exampleFlatValues, has
            // the consumer's keys, and a column called result, name or durationSeconds replaced the scenario's own field
            // (until 4.16.3).
            if (!At("scenarios", "#"))
                return;

            switch (key)
            {
                case "id": scenario.Id = reader.GetString() ?? ""; break;
                case "stableId": scenario.StableId = reader.GetString() ?? ""; break;
                case "name": scenario.Name = reader.GetString() ?? ""; break;
                case "result": scenario.Result = reader.GetString() ?? ""; break;
                case "durationSeconds": scenario.DurationSeconds = reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var d) ? d : 0; break;
                case "warmUpSeconds": scenario.WarmUpSeconds = reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var w) && w > 0 ? w : null; break;
                case "isHappyPath": scenario.IsHappyPath = reader.TokenType == JsonTokenType.True; break;
                case "notATest": scenario.NotATest = reader.TokenType == JsonTokenType.True; break;
                case "errorMessage": scenario.ErrorMessage = reader.GetString(); break;
                case "errorStackTrace": scenario.ErrorStackTrace = reader.GetString(); break;
                case "rule": scenario.Rule = reader.GetString(); break;
                case "attempt": scenario.Attempt = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var attempt) ? attempt : null; break;
                case "sourceFile": scenario.SourceFile = reader.GetString(); break;
                case "sourceLine": scenario.SourceLine = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var scenarioLine) ? scenarioLine : null; break;
            }
        }

        private static string? Meaningful(string? value, string neutral) =>
            value is null || value == neutral ? null : value;

        /// <summary>
        /// An id worth matching on. Markers and user actions travel with the empty Guid
        /// (<c>InteractionMerger</c> shows both), which would pair everything with everything.
        /// </summary>
        private static string? NonEmptyId(string? id) =>
            string.IsNullOrEmpty(id) || id == "00000000-0000-0000-0000-000000000000" ? null : id;

        /// <summary>
        /// Where the token just read sits in the file. <c>BytesConsumed</c> lands immediately past a token,
        /// so the difference from its start is its exact raw length, quotes and escapes included.
        /// </summary>
        private static Slice TokenSlice(ref Utf8JsonReader reader, long windowStart) =>
            new(windowStart + reader.TokenStartIndex, (int)(reader.BytesConsumed - reader.TokenStartIndex));

    }
}
