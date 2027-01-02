using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kronikol.Tracking;

namespace Kronikol.Ingestion;

/// <summary>
/// One line of the language-neutral NDJSON capture format: a single tracked request <em>or</em> response,
/// shaped exactly like the <c>httpInteraction</c> objects Kronikol already publishes in
/// the report data file (same property names), plus the attribution fields a capturer outside the
/// test process needs to supply (<see cref="TestId"/>, <see cref="TestName"/>) and a few optional extras.
/// Any capturer in any language that can write one JSON object per line can feed Kronikol via
/// <c>kronikol ingest</c> or <see cref="IngestPipeline"/>.
/// </summary>
/// <remarks>
/// <para>Property names are camelCase on the wire. Required: <c>type</c>, <c>uri</c>, <c>serviceName</c>,
/// <c>callerName</c>, <c>testId</c>. A request and its response are paired by <c>requestResponseId</c>
/// (any string — a UUID is conventional; non-UUID values are hashed to a stable <see cref="Guid"/>).
/// <c>traceId</c> groups the calls of one chain (defaults to <c>requestResponseId</c> when absent).</para>
/// <para>Unknown properties are ignored, so capturers may add their own diagnostics; Kronikol's
/// diagram note shows <c>content</c> and <c>headers</c>, so fold anything you want rendered into those.</para>
/// </remarks>
public sealed record InteractionRecord
{
    /// <summary>The serializer options used on the wire: camelCase, nulls omitted, enums as strings, case-insensitive reads.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary><c>"Request"</c> or <c>"Response"</c>.</summary>
    [JsonPropertyName("type")] public required string Type { get; init; }

    /// <summary>HTTP method (<c>GET</c>, <c>POST</c>, …) or any custom operation label (<c>Query</c>, <c>generate [gemma]</c>).</summary>
    [JsonPropertyName("method")] public string? Method { get; init; }

    /// <summary>
    /// The full URI of the call (the arrow's label uses its path and query), escaped, or as <see cref="System.Uri.ToString"/> writes it. A space
    /// at its end is the <c>%20</c> that method writes as one, and is read as part of the address. A relative one is read as the path of
    /// <c>http://unknown/</c>. A null, here and in the other texts a call needs, is an empty one.
    /// </summary>
    [JsonPropertyName("uri")] public required string Uri { get; init => field = value ?? ""; }

    /// <summary>The receiving participant.</summary>
    [JsonPropertyName("serviceName")] public required string ServiceName { get; init => field = value ?? ""; }

    /// <summary>The calling participant.</summary>
    [JsonPropertyName("callerName")] public required string CallerName { get; init => field = value ?? ""; }

    /// <summary>Request or response body (already decoded/capped by the capturer).</summary>
    [JsonPropertyName("content")] public string? Content { get; init; }

    /// <summary>Request or response headers. Secrets must be redacted by the capturer or by <see cref="RequestResponseLogger.Redaction"/> at ingest.</summary>
    [JsonPropertyName("headers")] public InteractionHeader[]? Headers { get; init => field = value is not null && Array.Exists(value, h => h is null) ? Array.FindAll(value, h => h is not null) : value; }

    /// <summary>Response status — an HTTP status number as text (<c>"200"</c>) or a custom label. Null on requests.</summary>
    [JsonPropertyName("statusCode")] public string? StatusCode { get; init; }

    /// <summary>
    /// Why the call failed when it threw instead of answering: the error's message chain (the outer message, then each
    /// inner one after <c>Caused by:</c>, as <see cref="RequestResponseLog.Error"/> holds it in-process). Write it on the
    /// response half, with the error's type behind a bang as the <see cref="StatusCode"/> (<c>!TypeError</c>); a response
    /// with an error and no status reads as <c>!Error</c>.
    /// </summary>
    [JsonPropertyName("error")]
    [JsonConverter(typeof(AnyJsonAsTextConverter))]
    public string? Error { get; init; }

    /// <summary>
    /// What answered the call in its service's place, when the capturer saw a test double answer it (#190): <c>MSW</c>,
    /// <c>WireMock</c>, a handler's type name. Write it on the half that knows, usually the response, which is when a mock
    /// library says it answered; a call either half of which carries it is marked. Leave it out when nothing said so: an
    /// unmarked call is unknown, never real. A value that is not a string is read as its text.
    /// </summary>
    [JsonPropertyName("testDouble")]
    [JsonConverter(typeof(AnyJsonAsTextConverter))]
    public string? TestDouble { get; init; }

    /// <summary>Chain/trace correlation id shared by every hop of one call chain. Defaults to <see cref="RequestResponseId"/>.</summary>
    [JsonPropertyName("traceId")] public string? TraceId { get; init; }

    /// <summary>Pairs a request with its response. Required for a pair to render as one arrow; an empty id pairs nothing.</summary>
    [JsonPropertyName("requestResponseId")] public string? RequestResponseId { get; init; }

    /// <summary>When the request was sent / the response received (ISO-8601). Used for ordering and loop durations.</summary>
    [JsonPropertyName("timestamp")] public DateTimeOffset? Timestamp { get; init; }

    /// <summary>The scenario this call belongs to — must equal <c>Scenario.Id</c> byte-for-byte. For browser-driven E2E runs this is conveniently the test's W3C trace id.</summary>
    [JsonPropertyName("testId")] public required string TestId { get; init => field = value ?? ""; }

    /// <summary>Display name of the test (cosmetic; the tests file wins when both are present).</summary>
    [JsonPropertyName("testName")] public string? TestName { get; init; }

    /// <summary>A <c>Kronikol.Constants.DependencyCategories</c> value (<c>BigQuery</c>, <c>AI</c>, …) for participant shape/colour. Null = plain HTTP service.</summary>
    [JsonPropertyName("dependencyCategory")] public string? DependencyCategory { get; init; }

    /// <summary>Dependency category of the caller, when the caller itself is a dependency (rare).</summary>
    [JsonPropertyName("callerDependencyCategory")] public string? CallerDependencyCategory { get; init; }

    /// <summary><c>Setup</c>, <c>Action</c> or <c>Unknown</c>.</summary>
    [JsonPropertyName("phase")] public string? Phase { get; init; }

    /// <summary><c>Default</c> (a call) or <c>Event</c> (an operation that moves a message: it hands one to a broker, reads one from it or delivers one to a consumer).</summary>
    [JsonPropertyName("metaType")] public string? MetaType { get; init; }

    /// <summary>
    /// What this record is. Absent/<c>interaction</c> = a request or response (the default).
    /// <c>ui</c> = a user action on the system (a browser click, navigation, keystroke…): renders as a single
    /// one-way arrow from <see cref="CallerName"/> (an actor, normally "User") to <see cref="ServiceName"/>
    /// labelled <see cref="Method"/>, with <see cref="Content"/> as its note; <see cref="DurationMs"/> is the
    /// span during which the calls it caused happened (they nest under it in call-tree order).
    /// <c>step</c> / <c>assertion</c> = diagram markers — a step delimiter bar or a ✓/✗ assertion note at
    /// <see cref="Timestamp"/> (see <see cref="Text"/>, <see cref="Keyword"/>, <see cref="Passed"/>, <see cref="Message"/>).
    /// The tests NDJSON (<see cref="TestRunRecord"/>) is the usual source of markers; this lets an interaction
    /// capturer emit them too.
    /// <c>marker</c> = one half of a raw diagram marker as the in-process store held it (see
    /// <see cref="MarkerKind"/>, <see cref="PlantUml"/>, <see cref="MarkerEnd"/>): what <see cref="FromLog"/>
    /// writes for a <see cref="RequestResponseLog.IsDiagramMarker"/> log, so a store projected through
    /// <see cref="NdjsonInteractionWriter"/> replays to the diagram it drew. Structure stays primary for
    /// anything that has it; this is the fallback for the kinds that have none.
    /// </summary>
    [JsonPropertyName("kind")] public string? Kind { get; init; }

    /// <summary>How long this record's activity lasted (ms). For <c>ui</c> records: the interval the action owns — calls starting inside it nest under it.</summary>
    [JsonPropertyName("durationMs")] public double? DurationMs { get; init; }

    /// <summary>Markers: the step text or the assertion text.</summary>
    [JsonPropertyName("text")] public string? Text { get; init; }

    /// <summary>Step markers: optional Given/When/Then keyword shown before the text.</summary>
    [JsonPropertyName("keyword")] public string? Keyword { get; init; }

    /// <summary>Step markers: a Gherkin data table — the first row is the header. Drawn inside the step's delimiter bar.</summary>
    [JsonPropertyName("table")] public string[][]? Table { get; init; }

    /// <summary>Step markers: a Gherkin doc-string argument, drawn under the step text inside the delimiter bar.</summary>
    [JsonPropertyName("docString")] public string? DocString { get; init; }

    /// <summary>Assertion markers: whether it passed (default <c>true</c>).</summary>
    [JsonPropertyName("passed")] public bool? Passed { get; init; }

    /// <summary>Assertion markers: the failure message shown under a failed assertion.</summary>
    [JsonPropertyName("message")] public string? Message { get; init; }

    /// <summary>
    /// Assertion markers: the file the assertion is written in, as the tests feed's <c>assertion</c> record carries
    /// it. With <see cref="SourceLine"/> it gives the note the source comment an in-process assertion's note has
    /// (the file name only), which the report's source links read. It had none (SHOULDLY_ASSERTIONS_PLAN section 8,
    /// item 4).
    /// </summary>
    [JsonPropertyName("sourceFile")] public string? SourceFile { get; init; }

    /// <summary>Assertion markers: the line in <see cref="SourceFile"/>.</summary>
    [JsonPropertyName("sourceLine")] public int? SourceLine { get; init; }

    /// <summary>Record kinds (<see cref="Kind"/>).</summary>
    public static class Kinds
    {
        public const string Interaction = "interaction";
        public const string Ui = "ui";
        public const string Step = "step";
        public const string Assertion = "assertion";
        /// <summary>One half of a raw diagram marker, as the in-process store held it (3.29.0).</summary>
        public const string Marker = "marker";
    }

    /// <summary>
    /// <c>marker</c> records: what the marker stands for, a <see cref="DiagramMarkerKind"/> by name
    /// (<c>Custom</c>, <c>Row</c>, <c>Step</c>, <c>Assertion</c>, <c>Phase</c>), the same strings
    /// <c>annotations[].kind</c> writes. Absent, or anything that is not one member (an unknown name, an
    /// undefined number, a list), reads as <c>Custom</c>, the enum's own value for an unclassified marker.
    /// </summary>
    [JsonPropertyName("markerKind")] public string? MarkerKind { get; init; }

    /// <summary>
    /// <c>marker</c> records: the PlantUML fragment verbatim, as <see cref="RequestResponseLog.PlantUml"/>
    /// held it, buffering newlines included, so the diagram source is byte-identical after replay. Absent
    /// when the half carries none (the usual closing half, and the <c>Phase</c> boundary).
    /// </summary>
    [JsonPropertyName("plantUml")] public string? PlantUml { get; init; }

    /// <summary>
    /// <c>marker</c> records: <c>true</c> for the closing half of an override pair
    /// (<see cref="RequestResponseLog.IsOverrideEnd"/>). Absent means the opening half, or for
    /// <c>Phase</c> the Setup/Action boundary.
    /// </summary>
    [JsonPropertyName("markerEnd")] public bool? MarkerEnd { get; init; }

    /// <summary><see cref="Kind"/> is <c>marker</c>: one override half, restored as it was.</summary>
    [JsonIgnore] public bool IsRawMarker => string.Equals(Kind, Kinds.Marker, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// <see cref="MarkerKind"/> as the replay reads it, for every reader that must agree with the replay
    /// (the pipeline's steps-twice rule among them).
    /// </summary>
    internal DiagramMarkerKind ResolvedMarkerKind => ParseMember(MarkerKind, DiagramMarkerKind.Custom);

    /// <summary><see cref="Phase"/> as the replay reads it: a member by name or number, else <see cref="TestPhase.Unknown"/>.</summary>
    internal TestPhase ResolvedPhase => ParseMember(Phase, TestPhase.Unknown);

    /// <summary>
    /// The step ingest decided this call was made in, or the row a bar it drew opens (#240): an id of the ingested tree, 0 for
    /// no step, null where nothing was decided. The replay copies it to the logged call's <see cref="RequestResponseLog.OpenStep"/>.
    /// Never written.
    /// </summary>
    [JsonIgnore] internal int? IngestStep { get; init; }

    /// <summary>
    /// Which of the test's top-level steps this belongs to, in start order: a bar's own, a note's assertion's, a call's and its reply's,
    /// or else the last one that had begun, before its instant for a note of the capture's own (#240, F43). For the replay's order of
    /// what shares an instant alone, and never written.
    /// </summary>
    [JsonIgnore] internal int? Place { get; init; }

    /// <summary>
    /// The time of the bar of the step a call or a note belongs to, where whole milliseconds put it before that bar: drawn below it
    /// (#240, F35). For the replay's order alone, and never written.
    /// </summary>
    [JsonIgnore] internal DateTimeOffset? BelowBar { get; init; }

    /// <summary>The id the replay pairs this record by (<see cref="ToLog"/>): its requestResponseId, else its test, URI and time.</summary>
    [JsonIgnore] internal Guid PairKey => ToGuid(RequestResponseId is { Length: > 0 } pairId ? pairId : $"{TestId}|{Uri}|{Timestamp:O}");

    /// <summary><see cref="Kind"/> is <c>ui</c>.</summary>
    [JsonIgnore] public bool IsUserAction => string.Equals(Kind, Kinds.Ui, StringComparison.OrdinalIgnoreCase);

    /// <summary><see cref="Kind"/> is <c>step</c>, <c>assertion</c> or <c>marker</c>: a zero-length diagram marker, never a request.</summary>
    [JsonIgnore] public bool IsMarker =>
        string.Equals(Kind, Kinds.Step, StringComparison.OrdinalIgnoreCase)
        || string.Equals(Kind, Kinds.Assertion, StringComparison.OrdinalIgnoreCase)
        || IsRawMarker;

    /// <summary>
    /// W3C trace id of the distributed trace this call belongs to (cross-link to Tempo/Jaeger): for a capturer that also
    /// exports spans (<see cref="IngestRequest.Spans"/>, <c>kronikol ingest --spans</c>), the trace of the span the call
    /// was made under, which joins the call to the spans its internal flow is drawn from. 32 hex digits; read lowercased,
    /// and an empty one as none.
    /// </summary>
    [JsonPropertyName("activityTraceId")] public string? ActivityTraceId { get; init; }

    /// <summary>
    /// W3C span id of this call: the span it was made under (an MSW listener's active span, an HTTP server hook's), which
    /// tells a call's spans from another test's when two tests' calls share a trace. 16 hex digits; read lowercased, and
    /// an empty one as none.
    /// </summary>
    [JsonPropertyName("activitySpanId")] public string? ActivitySpanId { get; init; }

    /// <summary>When true the entry is stored but excluded from diagrams (mirrors the <c>test-tracking-ignore</c> header).</summary>
    [JsonPropertyName("trackingIgnore")] public bool? TrackingIgnore { get; init; }

    /// <summary>
    /// Which capture path produced this record, when the capturer says: <c>wire</c> (a capturer that decoded the
    /// protocol), <c>span</c> (an OpenTelemetry receiver), or <c>wire + span</c> once <see cref="InteractionMerger"/> has
    /// folded both views of the same call together. Optional, and Kronikol's own taps do not set it: the merge infers the
    /// source from the presence of a span id and a body.
    /// </summary>
    [JsonPropertyName("capturedBy")] public string? CapturedBy { get; init; }

    /// <summary>Serialises this record as one NDJSON line (no trailing newline).</summary>
    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Parses one NDJSON line.</summary>
    public static InteractionRecord FromJson(string json) =>
        JsonSerializer.Deserialize<InteractionRecord>(JsonText.Readable(json), JsonOptions)
        ?? throw new JsonException("The line did not contain an interaction object.");

    /// <summary>
    /// Maps a tracked log entry to its wire representation. A diagram marker (an override half or the
    /// Setup/Action boundary) becomes a <c>kind: marker</c> record carrying its kind, its fragment verbatim
    /// and which half it is; until 3.29.0 every marker was written as an empty request line, which an
    /// ingest then listed and drew (#93).
    /// </summary>
    public static InteractionRecord FromLog(RequestResponseLog log) => new()
    {
        Type = log.Type.ToString(),
        // A control record has neither a method nor a body: the empty strings the store holds are restored
        // by ToLogs, not written, so the line reads as what it is.
        Method = log.IsDiagramMarker ? null : log.Method.Value?.ToString(),
        Uri = log.Uri.ToString(),
        ServiceName = log.ServiceName,
        CallerName = log.CallerName,
        Content = log.IsDiagramMarker ? null : log.Content,
        Headers = log.Headers.Length == 0 ? null : log.Headers.Select(h => new InteractionHeader(h.Key, h.Value)).ToArray(),
        StatusCode = log.StatusCode?.Value switch
        {
            null => null,
            HttpStatusCode code => ((int)code).ToString(),
            var other => other.ToString(),
        },
        // A failed send's message chain (3.18.0); on the wire from 4.3.0, where it was the first of the gaps 14.1 pinned.
        Error = log.Error,
        TestDouble = log.TestDouble,
        TraceId = log.TraceId.ToString(),
        RequestResponseId = log.RequestResponseId.ToString(),
        Timestamp = log.Timestamp,
        TestId = log.TestId,
        TestName = log.TestName,
        DependencyCategory = log.DependencyCategory,
        CallerDependencyCategory = log.CallerDependencyCategory,
        Phase = log.Phase == TestPhase.Unknown ? null : log.Phase.ToString(),
        MetaType = log.MetaType == RequestResponseMetaType.Default ? null : log.MetaType.ToString(),
        ActivityTraceId = log.ActivityTraceId,
        ActivitySpanId = log.ActivitySpanId,
        TrackingIgnore = log.TrackingIgnore ? true : null,
        CapturedBy = log.CapturedBy,
        Kind = log.IsUserAction ? Kinds.Ui : log.IsDiagramMarker ? Kinds.Marker : null,
        // A capturer's own measurement: the report believes it over the timestamp delta, and ToLog restores
        // it, so the writer has to carry it (#94: dropped here from 3.0.47 to 3.27.3).
        DurationMs = log.DurationMs,
        MarkerKind = log.IsDiagramMarker ? log.MarkerKind.ToString() : null,
        PlantUml = log.IsDiagramMarker ? log.PlantUml : null,
        MarkerEnd = log.IsOverrideEnd ? true : null,
    };

    /// <summary>
    /// Maps this record to a <see cref="RequestResponseLog"/> ready for <see cref="RequestResponseLogger.Log"/>.
    /// <paramref name="testNameOverride"/> replaces <see cref="TestName"/> (used by the ingest pipeline
    /// to apply the name from the tests file consistently across every hop of one test).
    /// </summary>
    public RequestResponseLog ToLog(string? testNameOverride = null)
    {
        var type = string.Equals(Type, "Response", StringComparison.OrdinalIgnoreCase)
            ? RequestResponseType.Response
            : RequestResponseType.Request;

        // An empty id pairs nothing, as a missing one, the way every ingest pass reads it: hashed, it made every record
        // that carried one a half of the same call, so each call read as answered by the first response.
        var requestResponseId = ToGuid(RequestResponseId is { Length: > 0 } pairId ? pairId : $"{TestId}|{Uri}|{Timestamp:O}");
        var traceId = string.IsNullOrEmpty(TraceId) ? requestResponseId : ToGuid(TraceId);

        OneOf<HttpStatusCode, string>? status = null;
        if (!string.IsNullOrWhiteSpace(StatusCode))
        {
            status = int.TryParse(StatusCode, out var numeric)
                ? (HttpStatusCode)numeric
                : StatusCode;
        }
        else if (type == RequestResponseType.Response && !string.IsNullOrWhiteSpace(Error))
        {
            // The in-process path always writes the exception's type behind a bang beside the error. A response that
            // says only that it failed is marked failed, so every surface that reads the status treats it as one.
            status = UnnamedFailureStatus;
        }

        var phase = ResolvedPhase;
        var metaType = ParseMember(MetaType, RequestResponseMetaType.Default);

        var uri = AddressOf(Uri, out var mended);

        return new RequestResponseLog(
            testNameOverride ?? TestName ?? TestIdentityScope.UnknownTestName,
            TestId,
            ParseMethod(Method),
            Content,
            uri,
            Headers is null ? [] : Headers.Select(h => (h.Key, h.Value)).ToArray(),
            ServiceName,
            CallerName,
            type,
            traceId,
            requestResponseId,
            TrackingIgnore ?? false,
            status,
            metaType,
            DependencyCategory,
            // A user action's caller is a person: default it to the User category so it renders as an actor.
            CallerDependencyCategory ?? (IsUserAction ? Constants.DependencyCategories.User : null))
        {
            Timestamp = Timestamp,
            Phase = phase,
            // Lowercase hex, as an activity writes them and as the spans a call joins are read; an empty one is none.
            ActivityTraceId = LowerHexOrNull(ActivityTraceId),
            ActivitySpanId = LowerHexOrNull(ActivitySpanId),
            IsUserAction = IsUserAction,
            CapturedBy = CapturedBy,
            // One that measures nothing is none, and the report takes the time between the call's two records (#240, F45).
            DurationMs = IngestTime.Duration(DurationMs) is null ? null : DurationMs,
            Error = string.IsNullOrWhiteSpace(Error) ? null : Error,
            TestDouble = string.IsNullOrWhiteSpace(TestDouble) ? null : TestDouble,
            RecordedBefore8 = mended ? new RecordedBefore(ParseMethod(Method), new Uri(AtUnknown(Uri))) : null,
            ReadFromRecord = true,
        };
    }

    /// <summary>
    /// The address a record's text stands for (<see cref="RecordedUri.Read"/>), always an absolute one: a relative address, or a text that is
    /// none, is the path of <c>http://unknown/</c>, and one that leaves out its scheme alone (<see cref="Schemed"/>) an <c>http</c> one. One whose scheme holds what no scheme may (an OpenTelemetry system name's underscore,
    /// <c>aws_sqs</c>) is <paramref name="mended"/>, read with hyphens in its place; until #192 R1 it was kept as the path of
    /// <c>http://unknown/</c> too, which history's rules 6 and 7 read.
    /// </summary>
    internal static Uri AddressOf(string uri, out bool mended)
    {
        mended = false;
        if (RecordedUri.Read(Schemed(uri)) is { IsAbsoluteUri: true } read)
            return read;
        var hyphened = SchemeMended(uri);
        mended = hyphened is not null;
        return hyphened ?? RecordedUri.Read(AtUnknown(uri))!;
    }

    /// <summary>
    /// A text that leaves its scheme out, <c>//svc/orders</c>, with <c>http:</c> before it. <see cref="System.Uri"/> takes one for a file on a
    /// server, <c>file://svc/orders</c>, and escapes its query into the path; any other text as it is.
    /// </summary>
    internal static string Schemed(string uri) => uri.StartsWith("//", StringComparison.Ordinal) ? "http:" + uri : uri;

    /// <summary>A text as the path of <c>http://unknown/</c>.</summary>
    private static string AtUnknown(string uri) => "http://unknown" + (uri.StartsWith('/') ? uri : "/" + uri);

    /// <summary>
    /// <paramref name="uri"/> with the underscores of its scheme as hyphens (<c>aws_sqs://</c> to <c>aws-sqs://</c>), or
    /// null when what stands before its <c>://</c> is not a scheme but for its underscores (a relative address holding an
    /// absolute one in its query, say) or the address still does not parse.
    /// </summary>
    private static Uri? SchemeMended(string uri)
    {
        var colon = uri.IndexOf("://", StringComparison.Ordinal);
        if (colon <= 0 || !char.IsAsciiLetter(uri[0]) || !uri[..colon].All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.' or '_'))
            return null;
        return RecordedUri.Read(uri[..colon].Replace('_', '-') + uri[colon..]) is { IsAbsoluteUri: true } mended ? mended : null;
    }

    private static string? LowerHexOrNull(string? id) => string.IsNullOrWhiteSpace(id) ? null : id.Trim().ToLowerInvariant();

    /// <summary>The status a response gets when it carries an <see cref="Error"/> and no <see cref="StatusCode"/>.</summary>
    public const string UnnamedFailureStatus = "!Error";

    /// <summary>
    /// Maps this record to the log entries it stands for: one <see cref="RequestResponseLog"/> for requests,
    /// responses and user actions; for <c>step</c> / <c>assertion</c> markers, the override pair that injects
    /// the delimiter bar or assertion note into the sequence diagram (the same PlantUML Kronikol's step and
    /// assertion tracking emit, so the report's Show/Hide Steps and Show/Hide Assertions toggles apply);
    /// for a <c>marker</c> record, exactly the one override half it stands for, restored as the store held it.
    /// </summary>
    public IEnumerable<RequestResponseLog> ToLogs(string? testNameOverride = null)
    {
        if (!IsMarker)
        {
            yield return ToLog(testNameOverride);
            yield break;
        }

        var name = testNameOverride ?? TestName ?? TestIdentityScope.UnknownTestName;

        if (IsRawMarker)
        {
            // One record is one half: the fragment verbatim, the kind by name (anything that is not one member
            // is Custom, the enum's own value for an unclassified marker), the Phase boundary as IsActionStart,
            // and the ids carried through rather than minted, so a record and its log stay one thing.
            var kind = ResolvedMarkerKind;
            var half = MarkerLog(name, kind);
            if (kind == DiagramMarkerKind.Phase)
            {
                half.IsActionStart = true;
                half.PlantUml = PlantUml;
            }
            else
            {
                half.IsOverrideStart = MarkerEnd != true;
                half.IsOverrideEnd = MarkerEnd == true;
                half.PlantUml = PlantUml;
            }
            yield return half;
            yield break;
        }

        var isStep = string.Equals(Kind, Kinds.Step, StringComparison.OrdinalIgnoreCase);
        var plantUml = isStep
            ? StepDelimiterPlantUml(Keyword, Text, Table, DocString)
            : AssertionNotePlantUml(Text, Passed ?? true, Message) + SourceComment();
        // Classified at the source, as the in-process emitters classify theirs: step attribution advances
        // its cursor on Step, the annotation export lists Row and Custom, and the Setup partition treats a
        // narration marker differently from a boundary. Unclassified, every one of them read as Custom.
        var markerKind = isStep ? DiagramMarkerKind.Step : DiagramMarkerKind.Assertion;

        yield return OverrideLog(name, TestId, isStart: true, plantUml, markerKind);
        yield return OverrideLog(name, TestId, isStart: false, null, markerKind);
    }

    /// <summary>
    /// A marker log with everything else the line carried, restored as <see cref="ToLog"/> restores a call's
    /// (the writer writes those members for every log, so dropping them here lost them unseen until 3.29.1),
    /// except what a marker never has: a method and a body, which are the store's empty strings. The ids
    /// are carried through or minted, never derived from the uri and the time as a call's are: two halves
    /// logged in one tick would share them.
    /// </summary>
    private RequestResponseLog MarkerLog(string testName, DiagramMarkerKind kind)
    {
        var requestResponseId = RequestResponseId is { Length: > 0 } pair ? ToGuid(pair) : Guid.NewGuid();
        var traceId = TraceId is { Length: > 0 } trace ? ToGuid(trace) : requestResponseId;
        return ToLog(testName) with
        {
            Method = "",
            Content = "",
            TraceId = traceId,
            RequestResponseId = requestResponseId,
            MarkerKind = kind,
            // The line does not say how the fragment was put in. Kronikol puts a step's, an assertion's and a row's in whole.
            IsWhole = kind is DiagramMarkerKind.Step or DiagramMarkerKind.Assertion or DiagramMarkerKind.Row,
        };
    }

    /// <summary>
    /// One member of <typeparamref name="TEnum"/>, by name in any case or by its number, as the reader has
    /// always accepted them; anything that is not one member (an unknown name, an undefined number, or a
    /// list, which <see cref="Enum.TryParse{TEnum}(string?, bool, out TEnum)"/> would OR into another value)
    /// is <paramref name="fallback"/>, so an undefined value never reaches the log or the report.
    /// </summary>
    private static TEnum ParseMember<TEnum>(string? value, TEnum fallback) where TEnum : struct, Enum =>
        value is not null && !value.Contains(',')
        && Enum.TryParse<TEnum>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : fallback;

    /// <summary>
    /// The step delimiter bar Kronikol's step tracking draws: <c>hnote across &lt;&lt;stepDelimiter&gt;&gt;</c>.
    /// A step carrying a data <paramref name="table"/> (first row = header), a
    /// <paramref name="docString"/>, or multi-line text takes the styled body form —
    /// see <see cref="PlantUml.StepBarPlantUml"/> for both shapes and their caps.
    /// </summary>
    public static string StepDelimiterPlantUml(string? keyword, string? text, string[][]? table = null, string? docString = null)
    {
        // With a keyword the bar already starts with a capital ("Given the mock is armed") and the
        // author's casing after it is meaningful; without one the text is all the reader sees.
        var label = string.IsNullOrWhiteSpace(keyword)
            ? Reports.StepText.CapitaliseIfEnabled(text) ?? "step"
            : $"{keyword} {text}";

        // Qualified: the record's own PlantUml member (the wire name #93 asked for) shadows the namespace here.
        return Kronikol.PlantUml.StepBarPlantUml.Build(label,
            table is { Length: > 0 } ? [new Kronikol.PlantUml.StepBarTable(null, table)] : null,
            docString);
    }

    /// <summary>The source comment Track puts after an assertion's note, from the record's file and line, or nothing.</summary>
    private string SourceComment() =>
        SourcePaths.FileName(SourceFile) is { Length: > 0 } file && SourceLine is > 0 and var line
            ? $"\n'__^*__:{file}:L{line}"
            : "";

    /// <summary>
    /// The assertion note Kronikol's assertion tracking draws: green ✓ / red ✗ <c>hnote across &lt;&lt;assertionNote&gt;&gt;</c>. The text
    /// keeps the markup its author gave it, as a step's does; the message is captured, and drawn as it was written.
    /// </summary>
    public static string AssertionNotePlantUml(string? text, bool passed, string? message)
    {
        var color = passed ? Track.PassColor : Track.FailColor;
        var symbol = passed ? Track.PassSymbol : Track.FailSymbol;
        var body = Kronikol.PlantUml.DiagramWidth.WrapBlockNoteBody($"{symbol} {Reports.StepText.CapitaliseIfEnabled(text) ?? "assertion"}");
        if (!passed && !string.IsNullOrWhiteSpace(message))
            body += "\n" + Kronikol.PlantUml.DiagramWidth.WrapCapturedNoteText("", message!.Trim());
        return $"hnote across <<assertionNote>> {color}\n{body}\nend note";
    }

    private RequestResponseLog OverrideLog(string testName, string testId, bool isStart, string? plantUml, DiagramMarkerKind kind) =>
        new(testName, testId, "", "", new Uri("http://override.com"), [], "", "",
            RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false)
        {
            IsOverrideStart = isStart,
            IsOverrideEnd = !isStart,
            IsWhole = true,
            MarkerKind = kind,
            PlantUml = plantUml is null ? null : $"\n{plantUml}\n\n",
            Timestamp = Timestamp,
        };

    /// <summary>A user action (<c>kind: ui</c>): one arrow from <paramref name="callerName"/> (an actor) to <paramref name="serviceName"/>.</summary>
    public static InteractionRecord UserAction(
        string testId, string label, string? pageUrl, DateTimeOffset timestamp, double? durationMs = null,
        string? detail = null, string callerName = "User", string serviceName = "web", string? testName = null) => new()
    {
        Kind = Kinds.Ui,
        Type = "Request",
        Method = label,
        Uri = pageUrl ?? "http://unknown/",
        ServiceName = serviceName,
        CallerName = callerName,
        CallerDependencyCategory = Constants.DependencyCategories.User,
        Content = detail,
        Timestamp = timestamp,
        DurationMs = durationMs,
        TestId = testId,
        TestName = testName,
        RequestResponseId = Guid.NewGuid().ToString("N"),
    };

    /// <summary>A step delimiter marker (<c>kind: step</c>).</summary>
    public static InteractionRecord StepMarker(string testId, string text, DateTimeOffset timestamp, string? keyword = null, string? testName = null,
        string[][]? table = null, string? docString = null) => new()
    {
        Kind = Kinds.Step,
        Type = "Request",
        Uri = "http://override.com/",
        ServiceName = "",
        CallerName = "",
        Text = text,
        Keyword = keyword,
        Table = table,
        DocString = docString,
        Timestamp = timestamp,
        TestId = testId,
        TestName = testName,
    };

    /// <summary>An assertion note marker (<c>kind: assertion</c>).</summary>
    public static InteractionRecord AssertionMarker(string testId, string text, bool passed, DateTimeOffset timestamp, string? message = null, string? testName = null) => new()
    {
        Kind = Kinds.Assertion,
        Type = "Request",
        Uri = "http://override.com/",
        ServiceName = "",
        CallerName = "",
        Text = text,
        Passed = passed,
        Message = message,
        Timestamp = timestamp,
        TestId = testId,
        TestName = testName,
    };

    /// <summary>
    /// The pair the other <c>Pair</c> builds, for a call a test double answered (#190): both halves carry
    /// <paramref name="testDouble"/>, what answered in the service's place.
    /// </summary>
    public static (InteractionRecord Request, InteractionRecord Response) Pair(
        string testId,
        string? testName,
        string method,
        string uri,
        string serviceName,
        string callerName,
        string? requestContent,
        string? responseContent,
        string? statusCode,
        InteractionHeader[]? requestHeaders,
        InteractionHeader[]? responseHeaders,
        DateTimeOffset? requestTimestamp,
        DateTimeOffset? responseTimestamp,
        string? requestResponseId,
        string? traceId,
        string? dependencyCategory,
        string? phase,
        string? activityTraceId,
        string? activitySpanId,
        string? testDouble)
    {
        var (request, response) = Pair(testId, testName, method, uri, serviceName, callerName, requestContent, responseContent, statusCode,
            requestHeaders, responseHeaders, requestTimestamp, responseTimestamp, requestResponseId, traceId, dependencyCategory, phase,
            activityTraceId, activitySpanId);
        return (request with { TestDouble = testDouble }, response with { TestDouble = testDouble });
    }

    /// <summary>
    /// Builds the Request/Response pair for one synchronous call — the shape every capturer needs most.
    /// Both records share <paramref name="requestResponseId"/> (and <paramref name="traceId"/>, which
    /// defaults to it).
    /// </summary>
    public static (InteractionRecord Request, InteractionRecord Response) Pair(
        string testId,
        string? testName,
        string method,
        string uri,
        string serviceName,
        string callerName,
        string? requestContent = null,
        string? responseContent = null,
        string? statusCode = null,
        InteractionHeader[]? requestHeaders = null,
        InteractionHeader[]? responseHeaders = null,
        DateTimeOffset? requestTimestamp = null,
        DateTimeOffset? responseTimestamp = null,
        string? requestResponseId = null,
        string? traceId = null,
        string? dependencyCategory = null,
        string? phase = null,
        string? activityTraceId = null,
        string? activitySpanId = null)
    {
        requestResponseId ??= Guid.NewGuid().ToString();
        traceId ??= requestResponseId;
        var request = new InteractionRecord
        {
            Type = "Request",
            Method = method,
            Uri = uri,
            ServiceName = serviceName,
            CallerName = callerName,
            Content = requestContent,
            Headers = requestHeaders,
            TraceId = traceId,
            RequestResponseId = requestResponseId,
            Timestamp = requestTimestamp,
            TestId = testId,
            TestName = testName,
            DependencyCategory = dependencyCategory,
            Phase = phase,
            ActivityTraceId = activityTraceId,
            ActivitySpanId = activitySpanId,
        };
        var response = request with
        {
            Type = "Response",
            Content = responseContent,
            Headers = responseHeaders,
            StatusCode = statusCode,
            Timestamp = responseTimestamp ?? requestTimestamp,
        };
        return (request, response);
    }

    /// <summary>Parses a method label: well-known HTTP verbs become <see cref="HttpMethod"/>, anything else stays a custom string.</summary>
    public static OneOf<HttpMethod, string> ParseMethod(string? method)
    {
        if (string.IsNullOrWhiteSpace(method))
            return "CALL";

        var trimmed = method.Trim();
        return trimmed.ToUpperInvariant() switch
        {
            "GET" => HttpMethod.Get,
            "POST" => HttpMethod.Post,
            "PUT" => HttpMethod.Put,
            "DELETE" => HttpMethod.Delete,
            "PATCH" => HttpMethod.Patch,
            "HEAD" => HttpMethod.Head,
            "OPTIONS" => HttpMethod.Options,
            "TRACE" => HttpMethod.Trace,
            "CONNECT" => HttpMethod.Connect,
            _ => trimmed,
        };
    }

    /// <summary>Converts any id string to a <see cref="Guid"/>: parsed when it already is one (any format, including 32-hex W3C trace ids), otherwise a stable hash of the text.</summary>
    public static Guid ToGuid(string id)
    {
        if (Guid.TryParse(id, out var guid))
            return guid;
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes(id));
        return new Guid(bytes);
    }
}

/// <summary>A header name/value pair on the wire (<c>{ "key": "...", "value": "..." }</c>).</summary>
public sealed record InteractionHeader(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("value")] string? Value);

/// <summary>
/// Reads any JSON value as text: a string as it is, anything else (an object, an array, a number) as its JSON. A
/// capturer may have put an error object where the contract asks for its message, and a member that took strings only
/// would turn the whole line into a malformed one. Writes a string.
/// </summary>
internal sealed class AnyJsonAsTextConverter : JsonConverter<string?>
{
    /// <inheritdoc />
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return reader.GetString();
        using var value = JsonDocument.ParseValue(ref reader);
        return value.RootElement.ValueKind == JsonValueKind.Null ? null : value.RootElement.GetRawText();
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value is null)
            writer.WriteNullValue();
        else
            writer.WriteStringValue(value);
    }
}
