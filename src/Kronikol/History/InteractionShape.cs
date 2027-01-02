using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Kronikol.Constants;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.History;

/// <summary>One logical call a scenario made, reduced to what is comparable across runs.</summary>
/// <param name="Caller">Who made it.</param>
/// <param name="Service">What was called.</param>
/// <param name="Method">The verb, as captured.</param>
/// <param name="Uri">The templated path and query — or, for a statement-shaped call, the templated statement head.</param>
/// <param name="Status">The response status code or text, or null when no response was captured.</param>
public sealed record ShapeCall(string Caller, string Service, string Method, string Uri, string? Status)
{
    /// <summary>The one-line form the fingerprints hash.</summary>
    public override string ToString() => $"{Caller}>{Service} {Method} {Uri} {Status ?? "-"}";
}

/// <summary>
/// The interaction fingerprint: what a scenario did, hashed so two runs that did the same thing hash
/// the same (plans/CROSS_RUN_HISTORY_PLAN.md §2.4). Two hashes per scenario: a set fingerprint over
/// the calls regardless of order — the primary signal, because parallel steps reorder calls run to run
/// without anything having changed — and an ordered one for the reader who asked for reorders.
///
/// <para>The templater is what makes the fingerprint stable: ids, timestamps and bare numbers in a path
/// change every run and mean nothing, so they are replaced by placeholders before hashing. There is no
/// base64 rule, deliberately — measured, it templated route words like <c>customers</c> (§5.6).</para>
/// </summary>
public static partial class InteractionShape
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;

    /// <summary>
    /// The version of the templating rules below. It rides on every run line, because a fingerprint is
    /// comparable only with one the same rule made: across a change of rule the analyzer reads no
    /// behaviour verdict, and says so, rather than calling every scenario changed once. Move it when a
    /// rule changes. 1: 3.9.0 - ids, timestamps and numbers, the statement head cut before it was
    /// templated. 2: 3.14.0 - the head templated before it is cut, and what a statement carried as data
    /// (the values of a document, the literals of a query) dropped. 3: 3.15.0 - the set fingerprint is
    /// the set of distinct calls, so a retry cannot move it; how many times is the call count, which the
    /// analyzer judges on the scenario's own record. 4: 3.22.2 - a GUID is a GUID whatever separates its
    /// groups (<c>job_09c68d49_adcf_47be_...</c>), a hex run of eight to fifteen holding a digit and a letter is
    /// an id, and bytes captured as text are <c>{bin}</c> (#75). 5: 4.20.0 - no rule changed, but what MongoDB records
    /// as a request did: the command without the driver's fields in place of the bare filter, so every MongoDB call's
    /// statement head moved (#168 R2). 6: 4.20.5 - a document's booleans (<c>{b}</c>), the sign of its numbers and how
    /// many scalars a list of them holds are data too, so a test that generates its data does not write a new shape
    /// whenever a flag flips (#168 audit). 7: #190 R0 - no rule changed, but what the HTTP handler records did: a call
    /// nothing maps is named by its remote host and port, where 6 recorded <c>localhost:{port}</c> for every host.
    /// 8: #192 R1 - one operation key behind history, the warm-up marks and the component diagram
    /// (<see cref="CallOperation"/>): the path as the data file writes it, unescaped, with an entity a tracker writes in
    /// the authority kept (a Service Bus queue, an S3 bucket); <c>{bin}</c> for bytes written raw; the consumer's rules
    /// applied to that string; a GraphQL request's operation; and a statement's head past a <c>SET</c> prologue, or a
    /// document's query string rather than the document. 9: #125 R1 - no rule changed, but what the BigQuery and Cloud
    /// Storage handlers record did: a call is named from the API's own path wherever the client's base puts it, a call
    /// <c>Summarised</c> could not name is drawn as <c>Other</c> rather than dropped, and a send that throws is
    /// answered (<see cref="RequestResponseLog.RecordedBefore9"/> keeps how 8 and earlier read each such call). 10: F26
    /// (plans/CLIENT_FLOORS_PLAN.md) - no rule changed, but what the SQL trackers record for an Oracle data source did:
    /// the server and the service an EZConnect string or a connect descriptor names, where 9 and earlier recorded
    /// <c>localhost</c> and a database called <c>unknown</c> (<see cref="RequestResponseLog.RecordedBefore10"/>). 11: #125
    /// R2 - no rule changed, but what the Blob Storage and Storage Queues handlers record did: a call against Azurite is
    /// named from the container, blob or queue after the account wherever the URL puts it, a call <c>Summarised</c> could
    /// not name is drawn as <c>Other</c> rather than dropped, and a send that throws is answered
    /// (<see cref="RequestResponseLog.RecordedBefore11"/> keeps how 10 and earlier read each such call). 12: #232 - no rule
    /// changed, but what the trackers record for a call that fails did: every call ends with an answer, so a call that threw is
    /// answered with the exception's type where the status would be, a failure once answered with no status, as a success or
    /// with a status its tracker made up says it failed, and a call is filed under the test that made it
    /// (<see cref="RequestResponseLog.RecordedBefore12"/> keeps how 11 and earlier read each such call). 13: #246 R4
    /// (plans/HISTORY_SIZE_PLAN.md 5.4) - a statement is read whole and by its dialect, each value in it a marker however long
    /// it is and whatever line it ends on (<see cref="StatementReading"/>), where 12 and earlier looked for quotes in its first
    /// 2,000 characters and wrote what they did not find into the call's line; a fraction is a number like any other, a Redis
    /// value a value, a label the operation and what it is done to; and a user action is no call, where they keyed it by its
    /// label. A run bridged to one of those compares by their fingerprints and does not name such calls, or it would write the
    /// same text. 14: #203 R3 - no rule changed, but what the Spanner trackers record did: a batch of DML whose statement failed is
    /// answered with the failure, where it had no status, a synchronous call of the low-level client is recorded, and a
    /// <c>BatchWrite</c> and the calls that partition a query or a read are named for what they write and read
    /// (<see cref="RequestResponseLog.RecordedBefore14"/> keeps how 13 and earlier read each such call).
    /// <para>From 6 on, a released rule is kept as a function of the raw call (<see cref="KeptVersions"/>): while the
    /// window holds runs fingerprinted under one, each run also fingerprints its own calls under it, its
    /// <see cref="HistoryRun.Bridge"/>, so a move costs no quiet run (plans/CALL_OPERATION_AND_ORIGIN_PLAN.md §4.8, built
    /// for #190). A window holding runs under 5 or earlier compares from the next run, as before.</para>
    /// </summary>
    public const int Version = 14;

    /// <summary>
    /// The released rules a run can fingerprint its own calls under (<see cref="Calls(IEnumerable{RequestResponseLog}, HistoryShapeRules, int)"/>),
    /// the current one last. A rule is kept from 6 on: what each recorded is a function of what the current one records.
    /// </summary>
    internal static IReadOnlyList<int> KeptVersions { get; } = [6, 7, 8, 9, 10, 11, 12, 13, Version];

    /// <summary>
    /// The oldest kept rule that makes a call's line of what a data file holds of the call. The rules since record alike and read otherwise, but
    /// for the few Spanner calls that 14 records otherwise; what an older one recorded otherwise (<see cref="RequestResponseLog.RecordedBefore12"/>)
    /// is in no data file. Nor is what 13 did of those few (<see cref="RequestResponseLog.RecordedBefore14"/>), so a merged run that makes one reads
    /// it as changed, once: the other way round every merged run of every suite would read no verdict until its window had moved on.
    /// </summary>
    internal const int OldestReadFromADataFile = 12;

    /// <summary>How much of a statement's first line is templated, and how much of the templated head is kept.</summary>
    private const int HeadRaw = 2000;
    private const int HeadLength = 120;

    // Ids: GUIDs whose groups are joined by hyphens, by underscores or by nothing, hex runs of sixteen or
    // more, ULIDs, and short hex digests. Bounded by non-alphanumerics so an id embedded in a segment
    // (prefix_{id}_suffix) is found without eating the prefix. The order is the rule: the GUID is tried
    // before the short run, or its first group would match alone. The short run needs a digit AND a
    // letter - a plain number is already {n}, and a route word spelt in hex letters (facade, deadbeef)
    // has no digit. Measured over both repositories' sources, 628 distinct paths: it took nothing but
    // groups of whole GUIDs.
    [GeneratedRegex(@"(?<![0-9A-Za-z])(?:[0-9A-Fa-f]{8}(?<sep>[-_])[0-9A-Fa-f]{4}\k<sep>[0-9A-Fa-f]{4}\k<sep>[0-9A-Fa-f]{4}\k<sep>[0-9A-Fa-f]{12}|[0-9A-Fa-f]{16,}|[0-9A-HJKMNP-TV-Z]{26}|(?=[0-9A-Fa-f]*\d)(?=[0-9A-Fa-f]*[A-Fa-f])[0-9A-Fa-f]{8,15})(?![0-9A-Za-z])", Options)]
    private static partial Regex IdPattern();

    // A binary segment: bytes captured as text, which is what a hash in a cache key becomes. From the
    // delimiter before the first U+FFFD or C0 escape to the end of the path segment - walking back,
    // because a hash's leading bytes are printable about a third of the time and vary as the rest do.
    [GeneratedRegex(@"(?<=^|[/\-_:.])[^/\-_:.]*(?:%EF%BF%BD|%[01][0-9A-Fa-f])[^/]*", Options)]
    private static partial Regex BinaryPattern();

    // The same, for a path whose bytes are written as themselves: the data file's string unescapes a control character
    // and keeps U+FFFD as the character, where the escaped path had %0C and %EF%BF%BD.
    [GeneratedRegex(@"(?<=^|[/\-_:.])[^/\-_:.]*(?:%EF%BF%BD|%[01][0-9A-Fa-f]|[\u0000-\u001F\uFFFD])[^/]*", Options)]
    private static partial Regex RawBinaryPattern();

    // Timestamps: an ISO-8601 date, optionally with a time, fraction and zone.
    [GeneratedRegex(@"(?<![0-9A-Za-z])\d{4}-\d{2}-\d{2}(?:T\d{2}:\d{2}(?::\d{2}(?:\.\d+)?)?(?:Z|[+-]\d{2}:?\d{2})?)?(?![0-9A-Za-z])", Options)]
    private static partial Regex TimestampPattern();

    // Bare numbers: digit runs not touching a letter, so v2 and abc123 stay and 4711 and cust-4711 do not.
    [GeneratedRegex(@"(?<![0-9A-Za-z])\d+(?![0-9A-Za-z])", Options)]
    private static partial Regex NumberPattern();

    // A double-quoted string, escapes and all: a key or a value in a document, a name or a literal in a query.
    [GeneratedRegex(@"""(?:[^""\\]|\\.)*""", Options)]
    private static partial Regex DoubleQuotedPattern();

    // A single-quoted literal, with the doubled-quote escape SQL uses.
    [GeneratedRegex(@"'(?:[^']|'')*'", Options)]
    private static partial Regex SingleQuotedPattern();

    // What sits on the left of a literal in a query: a comparison, LIKE, or the opening of an IN list.
    [GeneratedRegex(@"(?:=|<>|!=|<|>|\bLIKE|\bIN\s*\()\s*\z", Options | RegexOptions.IgnoreCase)]
    private static partial Regex ComparisonBeforePattern();

    /// <summary>The templated form of a path (with an optional query) or a statement head.</summary>
    public static string Template(string text) => Template(text, null);

    /// <summary>
    /// The templated form of a path, the consumer's rules applied to it first
    /// (<see cref="ReportConfigurationOptions.HistoryShapeTemplates"/>): the built-in rules then see what
    /// those left. The query string is not offered to them; its values are dropped whatever they hold.
    /// </summary>
    public static string Template(string text, HistoryShapeRules? rules) => Template(text, rules, rawBytes: true);

    /// <summary>
    /// <see cref="Template(string, HistoryShapeRules?)"/>, with <paramref name="rawBytes"/> saying whether bytes written
    /// as themselves are <c>{bin}</c> as well as their escapes: the data file's string unescapes them, the escaped path
    /// rules 6 and 7 read did not.
    /// </summary>
    internal static string Template(string text, HistoryShapeRules? rules, bool rawBytes)
    {
        if (string.IsNullOrEmpty(text))
            return "";

        var query = text.IndexOf('?');
        var path = query < 0 ? text : text[..query];
        if (rules is not null)
            path = rules.Apply(path);
        var binary = rawBytes ? RawBinaryPattern() : BinaryPattern();
        var templated = NumberPattern().Replace(TimestampPattern().Replace(IdPattern().Replace(binary.Replace(path, "{bin}"), "{id}"), "{ts}"), "{n}");

        if (query < 0)
            return templated;

        var keys = QueryKeys(text[(query + 1)..]);
        return keys.Length == 0 ? templated : templated + "?" + string.Join("&", keys);
    }

    // Keys kept and sorted, values dropped: which parameters were sent is behaviour, what they held
    // is data.
    private static string[] QueryKeys(string query) => query
        .Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(pair => pair.Split('=', 2)[0])
        .Where(key => key.Length > 0)
        .Distinct(StringComparer.Ordinal)
        .OrderBy(key => key, StringComparer.Ordinal)
        .ToArray();

    /// <summary>
    /// A raw call's path with its query's keys alone, which is all <see cref="Template(string)"/> reads of a query under
    /// any rule. A value kept here went into the fragment, a file CI hands from job to job, for nothing to read, and it
    /// could be a credential (#221).
    /// </summary>
    private static string WithoutQueryValues(string path)
    {
        var query = path.IndexOf('?');
        if (query < 0)
            return path;
        var keys = QueryKeys(path[(query + 1)..]);
        return keys.Length == 0 ? path[..query] : path[..(query + 1)] + string.Join("&", keys);
    }

    /// <summary>
    /// A statement head templated: ids, timestamps and numbers as in a path, and what the statement carried
    /// as data reduced to a marker - the values of a document (<c>{v}</c>), the literals of a query
    /// (<c>'{s}'</c>, or <c>"{v}"</c> on the right of a comparison, which is where Cosmos DB puts a string
    /// literal and a quoted identifier never sits alone). Which fields and parameters were sent is what
    /// the fingerprint compares, not what they held: the rule the query string already follows. A
    /// <c>?</c> here is a parameter, not the start of a query string.
    /// </summary>
    public static string TemplateStatement(string text) => TemplateStatement(text, null);

    /// <summary><see cref="TemplateStatement(string)"/> with the consumer's rules applied to the head first.</summary>
    public static string TemplateStatement(string text, HistoryShapeRules? rules)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        if (rules is not null)
            text = rules.Apply(text);

        string valued;
        var trimmed = text.TrimStart();
        var isDocument = trimmed.StartsWith('{') || trimmed.StartsWith('[');
        if (isDocument)
        {
            // A document: every string that is not a key is a value.
            valued = DoubleQuotedPattern().Replace(text, match => IsKey(text, match) ? match.Value : "\"{v}\"");
        }
        else
        {
            // A query: single-quoted literals, and a double-quoted one compared against - not the quoted
            // identifiers PostgreSQL and EF Core write everywhere else.
            var statement = SingleQuotedPattern().Replace(text, "'{s}'");
            valued = DoubleQuotedPattern().Replace(statement, match => IsComparedLiteral(statement, match) ? "\"{v}\"" : match.Value);
        }

        var templated = NumberPattern().Replace(TimestampPattern().Replace(IdPattern().Replace(valued, "{id}"), "{ts}"), "{n}");
        if (!isDocument)
            return templated;

        // A document's booleans, the signs of its numbers and the length of a list of scalars are what it carried, as its
        // strings and numbers are: a test that generates its data wrote a new shape whenever a flag flipped, a number went
        // negative or a list grew. A null stays, since a null filter matches what a valued one does not, and so does a
        // key: a flag the statement sets (upsert) is there or not.
        return Scalars(templated);
    }

    private static string Scalars(string templated) =>
        RepeatedScalarPattern().Replace(SignPattern().Replace(BooleanPattern().Replace(templated, "{b}"), ""), "${scalar}");

    /// <summary>A JSON boolean: every string of a document is <c>"{v}"</c> by now, so one left bare is a literal.</summary>
    [GeneratedRegex(@"(?<![0-9A-Za-z_$])(?:true|false)(?![0-9A-Za-z_])", Options)]
    private static partial Regex BooleanPattern();

    /// <summary>A number's minus sign, once the number is <c>{n}</c>.</summary>
    [GeneratedRegex(@"-(?=\{n\})", Options)]
    private static partial Regex SignPattern();

    /// <summary>A run of one templated scalar in a list (<c>[{n}, {n}, {n}]</c>), each a whole element.</summary>
    [GeneratedRegex(@"(?<=[\[,]\s*)(?<scalar>""\{v\}""|\{b\}|null|\{id\}|\{ts\}|\{n\}(?:\.\{n\})?)(?:\s*,\s*\k<scalar>(?=\s*[,\]]))+(?=\s*[,\]])", Options)]
    private static partial Regex RepeatedScalarPattern();

    private static bool IsKey(string text, Match match)
    {
        var i = match.Index + match.Length;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        return i < text.Length && text[i] == ':';
    }

    private static bool IsComparedLiteral(string text, Match match)
    {
        var after = match.Index + match.Length;
        if (after < text.Length && text[after] == '.')
            return false;   // "o"."Id": an identifier chain
        return ComparisonBeforePattern().IsMatch(text[..match.Index]);
    }

    /// <summary>
    /// The calls in a log stream, in request order, each paired with its response by
    /// <see cref="RequestResponseLog.RequestResponseId"/>. Markers and ignored records are not calls.
    /// </summary>
    public static IReadOnlyList<ShapeCall> Calls(IEnumerable<RequestResponseLog?> logs) => Calls(logs, null);

    /// <summary><see cref="Calls(IEnumerable{RequestResponseLog})"/> with the consumer's templating rules applied before the built-in ones.</summary>
    public static IReadOnlyList<ShapeCall> Calls(IEnumerable<RequestResponseLog?> logs, HistoryShapeRules? rules) => Calls(logs, rules, Version);

    /// <summary>
    /// The calls as a released rule recorded them (<see cref="KeptVersions"/>): under 6, a callee the HTTP handler named
    /// by its remote host (<see cref="RequestResponseLog.NamedByRemoteHostFallback"/>) is <c>localhost:{port}</c>, as it
    /// was then; under 6 and 7, a call reads as its tracker recorded it before 8 (<see cref="RequestResponseLog.RecordedBefore8"/>),
    /// or is no call, and its target is the escaped path rather than the operation key.
    /// </summary>
    internal static IReadOnlyList<ShapeCall> Calls(IEnumerable<RequestResponseLog?> logs, HistoryShapeRules? rules, int version) =>
        Calls(RawCalls(logs), rules, version);

    /// <summary>
    /// The calls of <see cref="Calls(IEnumerable{RequestResponseLog}, HistoryShapeRules, int)"/> as a rule takes them in,
    /// before any rule (<see cref="HistoryRawCall"/>): what a fragment carries, so <c>history record</c> fingerprints a
    /// run under rules the run did not know. <paramref name="heads"/> holds what a statement's head templates to, for a
    /// caller that reads one run's calls under rule after rule.
    /// </summary>
    internal static IReadOnlyList<ShapeCall> Calls(IReadOnlyList<HistoryRawCall> calls, HistoryShapeRules? rules, int version, StatementHeads? heads = null)
    {
        ArgumentNullException.ThrowIfNull(calls);
        if (!KeptVersions.Contains(version))
            throw new ArgumentOutOfRangeException(nameof(version), version, "only a kept rule can be applied to a call");

        var shaped = new List<ShapeCall>(calls.Count);
        foreach (var made in calls)
        {
            // Under 13 and every older rule, the call as its tracker recorded it before 14, or none (RequestResponseLog.RecordedBefore14).
            if (version < 14 && made.Absent13)
                continue;
            var call = version < 14 ? made.Before14 ?? made : made;

            if (version >= 13)
            {
                if (!call.UserAction)
                    shaped.Add(new ShapeCall(call.Caller, call.Service, call.Method13 ?? call.Method,
                        CallOperation.Key((call.Path, call.Head, call.Operation, new StatementReading.Reading(call.Head13, call.Tells12)), rules, heads), call.Status));
                continue;
            }

            // Under 12 and every older rule a user action was a call, and a statement its first line with what it found quoted in it.
            if (version == 12)
            {
                shaped.Add(new ShapeCall(call.Caller, call.Service, call.Method, CallOperation.Key((call.Path, call.Head, call.Operation, default), rules, heads), call.Status));
                continue;
            }

            // Under 11, the call as its tracker recorded it before 12, or none, and its response's status then
            // (RequestResponseLog.RecordedBefore12). Every older rule reads that status too.
            var status11 = call.Status11 ?? call.Status;
            if (version == 11)
            {
                if (call.Absent11)
                    continue;
                shaped.Add(new ShapeCall(call.Caller, call.Service, call.Method, CallOperation.Key((call.Path, call.Head, call.Operation, default), rules, heads),
                    call.Unanswered11 ? null : status11));
                continue;
            }

            // Under 10, the call as its tracker recorded it before 11, or none (RequestResponseLog.RecordedBefore11).
            if (version == 10)
            {
                if (call.Absent10)
                    continue;
                shaped.Add(new ShapeCall(call.Caller, call.Service, call.Method10 ?? call.Method,
                    CallOperation.Key((call.Path10 ?? call.Path, call.Head, call.Operation, default), rules, heads), call.Unanswered10 ? null : status11));
                continue;
            }

            // Under 9, the call as its tracker recorded it before 10 (RequestResponseLog.RecordedBefore10), or before 11
            // for a tracker that changed only then, or none.
            if (version == 9)
            {
                if (call.Absent9)
                    continue;
                shaped.Add(new ShapeCall(call.Caller, call.Service, call.Method9 ?? call.Method,
                    CallOperation.Key((call.Path9 ?? call.Path, call.Head, call.Operation, default), rules, heads), call.Unanswered9 ? null : status11));
                continue;
            }

            // Under 8, the call as its tracker recorded it before 9, or none (RequestResponseLog.RecordedBefore9).
            if (version == 8)
            {
                if (call.Absent8)
                    continue;
                shaped.Add(new ShapeCall(call.Caller, call.Service, call.Method8 ?? call.Method,
                    CallOperation.Key((call.Path8 ?? call.Path, call.Head, call.Operation, default), rules, heads), call.Unanswered8 ? null : status11));
                continue;
            }

            // Under 6 and 7, the call as its tracker recorded it then, or none, and the escaped path and the statement's
            // own first line rather than the operation key.
            if (call.Absent7)
                continue;
            var target = Template(call.Path7 ?? call.Path, rules, rawBytes: false);
            if ((call.Head7 ?? call.Head) is { } head)
                target += " " + (heads?.Of(head, rules) ?? StatementHead(head, rules));
            shaped.Add(new ShapeCall(call.Caller, version < 7 ? call.Service6 ?? call.Service : call.Service, call.Method7 ?? call.Method, target,
                call.Unanswered8 ? null : status11));
        }
        return shaped;
    }

    /// <summary>
    /// Whether <paramref name="version"/> reads every call of <paramref name="positions"/> as the current rule does, so that
    /// a run's fingerprints under it are its own and no call need be keyed to find that out. From 8 on the rules key a call
    /// alike, and differ only at one that carries a mark: how its tracker recorded it before the rule moved
    /// (<see cref="RequestResponseLog.RecordedBefore9"/> to <see cref="RequestResponseLog.RecordedBefore12"/>). Rules 6 and 7
    /// key every call in their own way.
    /// </summary>
    internal static bool ReadsAsTheCurrentRule(int version, IEnumerable<IReadOnlyList<HistoryRawCall>> positions)
    {
        if (version < 8)
            return false;
        foreach (var calls in positions)
            foreach (var call in calls)
                if (Marked(call, version))
                    return false;
        return true;
    }

    /// <summary>
    /// Whether a kept rule from 8 to 11 makes of every call what 12 makes of it, so that a run's bridge to the one is its bridge to the other:
    /// they read alike, and differ in what a tracker recorded.
    /// </summary>
    internal static bool ReadsAsRule12(int version, IEnumerable<IReadOnlyList<HistoryRawCall>> positions) =>
        version is >= 8 and < 12 && !positions.Any(calls => calls.Any(call => !call.Absent13 && RecordedOtherwise(call.Before14 ?? call, version)));

    private static bool Marked(HistoryRawCall call, int version) =>
        version < 14 && (call.Absent13 || call.Before14 is not null) ||
        version < 13 && (call.UserAction || call.Head13 is not null || call.Method13 is not null) || RecordedOtherwise(call, version);

    private static bool RecordedOtherwise(HistoryRawCall call, int version) => version switch
    {
        Version or 13 or 12 => false,
        11 => call.Absent11 || call.Unanswered11 || call.Status11 is not null,
        10 => call.Absent10 || call.Unanswered10 || call.Status11 is not null || call.Method10 is not null || call.Path10 is not null,
        9 => call.Absent9 || call.Unanswered9 || call.Status11 is not null || call.Method9 is not null || call.Path9 is not null,
        8 => call.Absent8 || call.Unanswered8 || call.Status11 is not null || call.Method8 is not null || call.Path8 is not null,
        _ => throw new ArgumentOutOfRangeException(nameof(version), version, "what a kept rule reads otherwise is written here when the rule moves")
    };

    /// <summary>
    /// Whether a rule before 13 writes text of the test's own into this call's line: a label, or a value it read as something else, where that
    /// is in its key and not behind the cut. A run bridged to one leaves its calls unnamed there (<see cref="HistoryBridges.Under"/>).
    /// </summary>
    internal static bool TellsWhatWasSent(HistoryRawCall call, HistoryShapeRules? rules, int version, StatementHeads heads)
    {
        if (version >= 13 || call.Absent13)
            return false;
        call = call.Before14 ?? call;
        // A label that is only templated leaves nothing out.
        if (call.UserAction || (call.Method13 is not null && StatementReading.Label(call.Method13, null) is var label && TemplateLabel(call.Method).Replace(" (×{n})", "", StringComparison.Ordinal) != label))
            return true;
        if (!(version < 8 ? call.Tells7 : call.Tells12) || call.Head is null)
            return false;
        var then = heads.Of(version < 8 ? call.Head7 ?? call.Head : call.Head, rules);
        return !string.Equals(then, CallOperation.HeadOf((call.Path, call.Head, call.Operation, new StatementReading.Reading(call.Head13, call.Tells12)), rules, heads), StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether a call's line of a rule before 13 surely holds nothing a test sent: its label is one rule 13 would leave as it is, and behind its
    /// path there is nothing, a GraphQL operation, or a statement with no quote in it, whose first word is in capitals, since a text can begin with
    /// one of those words too. Of any other a reader cannot say what in it was sent, so no report of a later run repeats it.
    /// </summary>
    internal static bool HoldsNothingSent(string line)
    {
        var (path, status) = (line.IndexOf(" /", StringComparison.Ordinal), line.LastIndexOf(' '));
        // One without a status can be a user action, whose label is free text.
        if (path < 0 || status <= path || line.EndsWith(" -", StringComparison.Ordinal) || line.AsSpan().ContainsAny('\'', '"', '\\') || line.Replace("${n}", "", StringComparison.Ordinal).Contains('$', StringComparison.Ordinal))
            return false;
        var (front, target) = (line[..path], line[(path + 1)..status]);
        if (StatementReading.WithoutWhatWasSent(front, null) != front)
            return false;
        if (target.IndexOf(' ') is not (>= 0 and var end))
            return true;
        var said = target[(end + 1)..];
        return GraphQlLine().IsMatch(said) || (StatementReading.OpensAStatement(said) && char.IsAsciiLetterUpper(said[0]) && said.Length > 1 && char.IsAsciiLetterUpper(said[1]));
    }

    // How CallOperation writes a GraphQL request's operation behind its path.
    [GeneratedRegex(@"^(?:(?:query|mutation|subscription)(?: [_A-Za-z][_0-9A-Za-z]*)?|batch)$", Options)]
    private static partial Regex GraphQlLine();

    /// <summary>
    /// The calls in a log stream before any rule (<see cref="HistoryRawCall"/>), in request order, each paired with its
    /// response by <see cref="RequestResponseLog.RequestResponseId"/>. Markers and ignored records are not calls.
    /// </summary>
    internal static IReadOnlyList<HistoryRawCall> RawCalls(IEnumerable<RequestResponseLog?> logs, StatementHeads? heads = null)
    {
        ArgumentNullException.ThrowIfNull(logs);

        var responses = new Dictionary<Guid, RequestResponseLog>();
        var requests = new List<RequestResponseLog>();
        foreach (var log in logs)
        {
            if (log is null || log.TrackingIgnore || log.IsDiagramMarker)
                continue;
            if (log.Type == RequestResponseType.Response)
                responses.TryAdd(log.RequestResponseId, log);
            else
                requests.Add(log);
        }

        var calls = new List<HistoryRawCall>(requests.Count);
        foreach (var request in requests)
        {
            responses.TryGetValue(request.RequestResponseId, out var response);
            var call = RawCall(request, response, heads);
            if (request.RecordedBefore14 is { Absent: true })
                call = call with { Absent13 = true };
            else if (Before14(request, response) is var (asked, answered) && RawCall(asked, answered, heads) is var then && then != call)
                call = call with { Before14 = then };
            calls.Add(call);
        }
        return calls;
    }

    /// <summary>The path a rule from 8 on keys a call by, read from the address its tracker recorded it at then.</summary>
    private static string PathThen(RecordedBefore before, RequestResponseLog request) =>
        WithoutQueryValues(CallOperation.PathOf(before.Uri.ToString(), request.DependencyCategory, queryKeys: true));

    /// <summary>A call as its tracker recorded it before 14 (<see cref="RequestResponseLog.RecordedBefore14"/>), when it says it was another.</summary>
    private static (RequestResponseLog Request, RequestResponseLog? Response)? Before14(RequestResponseLog request, RequestResponseLog? response)
    {
        if (request.RecordedBefore14 is null && response?.RecordedBefore14 is null)
            return null;
        if (request.RecordedBefore14 is { } then)
            request = request with { Method = then.Method, Uri = then.Uri, Content = then.WithoutContent ? null : request.Content };
        if (response?.RecordedBefore14 is { Absent: true })
            response = response with { StatusCode = null };
        return (request, response);
    }

    private static HistoryRawCall RawCall(RequestResponseLog request, RequestResponseLog? response, StatementHeads? heads)
    {
        var (code, text) = InteractionStatus.Split(response?.StatusCode);
        var status = code?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? text;
        var method = MethodOf(request);
        var (path, head, operation, read) = CallOperation.Untemplated(method, request.Uri.ToString(), request.DependencyCategory, request.Content, queryKeys: true, heads);
        path = WithoutQueryValues(path);
        var method13 = DependencyCategories.IsStatementShaped(request.DependencyCategory) ? StatementReading.Label(method, request.DependencyCategory) : method;
        var call = new HistoryRawCall(request.CallerName, request.ServiceName, method, path, operation, head, status)
        {
            Head13 = read.Text, Tells12 = read.Tells, Method13 = method13 == method ? null : method13, UserAction = request.IsUserAction
        };

        // Rule 11 reads no call where the call was not recorded under this test before 12 (RequestResponseLog.RecordedBefore12),
        // no response where its tracker recorded none or one with no status then, and the status it recorded then where that
        // differs; the older rules read that status too.
        if (request.RecordedBefore12 is { Absent: true })
            call = call with { Absent11 = true };
        if (response?.RecordedBefore12 is { Absent: true })
        {
            call = call with { Unanswered11 = true };
        }
        else if (response?.RecordedBefore12 is { Status: { } then })
        {
            var (codeThen, textThen) = InteractionStatus.Split(then);
            var status11 = codeThen?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? textThen;
            if (status11 != status)
                call = call with { Status11 = status11 };
        }

        // Rule 10 reads a call as its tracker recorded it before 11 (RequestResponseLog.RecordedBefore11), or no call;
        // and no response when its tracker recorded none then.
        if ((request.RecordedBefore11 ?? request.RecordedBefore12) is { Absent: true })
        {
            call = call with { Absent10 = true };
        }
        else if (request.RecordedBefore11 is { } before11)
        {
            var method10 = MethodOf(before11.Method);
            var path10 = PathThen(before11, request);
            call = call with
            {
                Method10 = method10 == method ? null : method10,
                Path10 = path10 == path ? null : path10
            };
        }
        if ((response?.RecordedBefore11 ?? response?.RecordedBefore12) is { Absent: true })
            call = call with { Unanswered10 = true };

        // Rule 9 reads a call as its tracker recorded it before 10 (RequestResponseLog.RecordedBefore10), which 10
        // never left out, or, for a tracker that changed only at 11, as it recorded it before 11; or no call; and no
        // response when its tracker recorded none then.
        var before10 = request.RecordedBefore10 ?? request.RecordedBefore11 ?? request.RecordedBefore12;
        if (before10 is { Absent: true })
        {
            call = call with { Absent9 = true };
        }
        else if (before10 is not null)
        {
            var method9 = MethodOf(before10.Method);
            var path9 = PathThen(before10, request);
            call = call with
            {
                Method9 = method9 == method ? null : method9,
                Path9 = path9 == path ? null : path9
            };
        }
        if ((response?.RecordedBefore10 ?? response?.RecordedBefore11 ?? response?.RecordedBefore12) is { Absent: true })
            call = call with { Unanswered9 = true };

        // Rule 8 reads a call as its tracker recorded it before 9 (RequestResponseLog.RecordedBefore9), or, for a
        // tracker that changed only at 10 or 11, as it recorded it before then; or no call; and no response when its
        // tracker recorded none then.
        var before9 = request.RecordedBefore9 ?? request.RecordedBefore10 ?? request.RecordedBefore11 ?? request.RecordedBefore12;
        if (before9 is { Absent: true })
        {
            call = call with { Absent8 = true };
        }
        else if (before9 is not null)
        {
            var method8 = MethodOf(before9.Method);
            var path8 = PathThen(before9, request);
            call = call with
            {
                Method8 = method8 == method ? null : method8,
                Path8 = path8 == path ? null : path8
            };
        }
        if ((response?.RecordedBefore9 ?? response?.RecordedBefore10 ?? response?.RecordedBefore11 ?? response?.RecordedBefore12) is { Absent: true })
            call = call with { Unanswered8 = true };

        // Rules 6 and 7 read a call as its tracker recorded it before 8 (RequestResponseLog.RecordedBefore8), or, for
        // a tracker that changed only at 9, 10 or 11, as it recorded it before then; or no call, with its escaped path
        // and its statement's own first line; 6 named a host by its address localhost.
        var service6 = ServiceNameUnder(request, 6);
        var before8 = request.RecordedBefore8 ?? request.RecordedBefore9 ?? request.RecordedBefore10 ?? request.RecordedBefore11
                      ?? request.RecordedBefore12;
        if (before8 is { Absent: true })
        {
            call = call with { Absent7 = true };
        }
        else
        {
            var uri = before8?.Uri ?? request.Uri;
            var path7 = WithoutQueryValues(uri.IsAbsoluteUri ? uri.PathAndQuery : uri.OriginalString);
            var method7 = before8 is { } before ? MethodOf(before.Method) : method;
            var head7 = head is null ? null : StatementLine(request.Content!);
            call = call with
            {
                Method7 = method7 == method ? null : method7,
                Path7 = path7 == path ? null : path7,
                Head7 = head7 == head ? null : head7,
                Tells7 = head7 is not null && (head7 == head ? read.Tells : StatementReading.Of(request.Content!, request.DependencyCategory, method, head7, asItStands: true).Tells)
            };
        }
        return service6 == request.ServiceName ? call : call with { Service6 = service6 };
    }

    /// <summary>The callee's name as <paramref name="version"/> recorded it.</summary>
    private static string ServiceNameUnder(RequestResponseLog log, int version) =>
        version < 7 && log.NamedByRemoteHostFallback && log.Uri.IsAbsoluteUri
            ? "localhost:" + log.Uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : log.ServiceName;

    private static string MethodOf(RequestResponseLog log) => MethodOf(log.Method);

    private static string MethodOf(OneOf<HttpMethod, string> method) => method.Value switch
    {
        HttpMethod http => http.Method,
        var other => other?.ToString() ?? ""
    };

    /// <summary>
    /// The templated first line of a statement as rules 6 to 12 read it, cut to a length a shape can carry: what tells one statement on a
    /// connection from another (the warm-up rule's shapes use the current rule's too, <see cref="Reports.WarmUpCalls"/>).
    /// </summary>
    /// <param name="content">The statement, or its head already (<see cref="StatementLine"/>).</param>
    /// <param name="rules">The consumer's templating rules.</param>
    internal static string StatementHead(string content, HistoryShapeRules? rules)
    {
        if (HeadCounter.Value is { } counter)
            Interlocked.Increment(ref counter.Value);
        // Templated before it is cut: cut first, an id straddling the limit kept its first characters, and
        // a scenario writing a fresh id read as behaviour-changed on every run.
        return FailureText.Truncate(TemplateStatement(StatementLine(content), rules), HeadLength);
    }

    /// <summary>
    /// The key of a statement rule 13 has read (<see cref="StatementReading"/>): what it left of it templated, with no quote looked for, since
    /// each value is a marker already and what is quoted still is a name.
    /// </summary>
    internal static string ReadHead(string text, HistoryShapeRules? rules)
    {
        if (HeadCounter.Value is { } counter)
            Interlocked.Increment(ref counter.Value);
        return FailureText.Truncate(ReadLine(text, rules), HeadLength);
    }

    /// <summary>A label with its ids, dates and numbers as a path has them.</summary>
    internal static string TemplateLabel(string label) => NumberPattern().Replace(TimestampPattern().Replace(IdPattern().Replace(label, "{id}"), "{ts}"), "{n}");

    private static string ReadLine(string text, HistoryShapeRules? rules)
    {
        if (rules is not null)
            text = rules.Apply(text);
        var templated = NumberPattern().Replace(TimestampPattern().Replace(IdPattern().Replace(text, "{id}"), "{ts}"), "{n}");
        return StatementReading.OpensADocument(text) ? Scalars(templated) : templated;
    }

    /// <summary>
    /// Whether the rules before 13 make of a statement's head the key rule 13 makes of what it <paramref name="read"/>. Where their line can hold
    /// what was sent the two are compared as whole lines (<paramref name="whole"/>): a pattern of the consumer's can shorten the line, and what
    /// stands behind the cut comes into the key.
    /// </summary>
    internal static bool ReadAlike(string head, string read, bool whole)
    {
        var (then, now) = (TemplateStatement(head), ReadLine(read, null));
        return whole ? then == now : FailureText.Truncate(then, HeadLength) == FailureText.Truncate(now, HeadLength);
    }

    /// <summary>Counts the statement heads templated in the flow that set it, for the facts that hold a run to one for each.</summary>
    internal static readonly AsyncLocal<System.Runtime.CompilerServices.StrongBox<int>?> HeadCounter = new();

    /// <summary>
    /// The part of a statement <see cref="StatementHead"/> templates: its first line, cut. Read again it is unchanged,
    /// so a fragment carries this rather than the statement (<see cref="HistoryRawCall.Head"/>).
    /// </summary>
    internal static string StatementLine(string content) => FailureText.Truncate(FailureText.FirstLine(content), HeadRaw);

    /// <summary>
    /// A call's line (<see cref="ShapeCall"/>) as a reader can see it, from its path on (<see cref="RecordedUri.Visible"/>): a call with no
    /// method leaves two spaces before the path, which are no part of an address.
    /// </summary>
    internal static string Shown(string line)
    {
        var path = line.IndexOf(" /", StringComparison.Ordinal);
        // An address with no slash before it, a relative one or a urn:, is not told from the words before it but by its last segment: what
        // stands between the last slash or space in it and the status, which is the line's last word.
        if (path < 0 && line.LastIndexOf(' ') is > 0 and var status)
            path = Math.Max(0, line.AsSpan(0, status).TrimEnd(' ').LastIndexOfAny(' ', '/'));
        return path < 0 ? line : line[..path] + RecordedUri.Visible(line[path..]);
    }

    /// <summary>The two fingerprints and the call count for a scenario's calls.</summary>
    public static (string ShapeSet, string ShapeOrdered, int Calls) Fingerprint(IReadOnlyList<ShapeCall> calls)
    {
        ArgumentNullException.ThrowIfNull(calls);
        var lines = calls.Select(c => c.ToString()).ToArray();
        var ordered = string.Join("\n", lines);
        // Distinct: which calls were made. A retry against a throttled emulator, or a consumer's work
        // landing in whichever scenario is running, repeats a call without changing what the scenario does.
        var set = string.Join("\n", lines.Distinct(StringComparer.Ordinal).OrderBy(l => l, StringComparer.Ordinal));
        return (Hash8(set), Hash8(ordered), calls.Count);
    }

    /// <summary>The distinct <c>caller&gt;service</c> pairs in a log stream, sorted.</summary>
    public static IReadOnlyList<string> Dependencies(IEnumerable<RequestResponseLog?> logs)
    {
        ArgumentNullException.ThrowIfNull(logs);
        var pairs = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var log in logs)
        {
            if (log is null || log.TrackingIgnore || log.IsDiagramMarker)
                continue;
            if (!string.IsNullOrEmpty(log.CallerName) && !string.IsNullOrEmpty(log.ServiceName))
                pairs.Add(log.CallerName + ">" + log.ServiceName);
        }
        return pairs.ToArray();
    }

    /// <summary>
    /// The <c>caller&gt;service</c> pairs a released rule recorded differently from the current one: each pair as it is
    /// recorded now, mapped to the pair <paramref name="version"/> recorded. Empty when the rule renames nothing here.
    /// </summary>
    internal static IReadOnlyDictionary<string, string> RenamedDependencies(IEnumerable<RequestResponseLog?> logs, int version)
    {
        ArgumentNullException.ThrowIfNull(logs);
        var renamed = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var log in logs)
        {
            if (log is null || log.TrackingIgnore || log.IsDiagramMarker || string.IsNullOrEmpty(log.CallerName) || string.IsNullOrEmpty(log.ServiceName))
                continue;
            var then = ServiceNameUnder(log, version);
            if (!string.Equals(then, log.ServiceName, StringComparison.Ordinal))
                renamed[log.CallerName + ">" + log.ServiceName] = log.CallerName + ">" + then;
        }
        return renamed;
    }

    /// <summary>The first eight hex of SHA-256 over <paramref name="text"/> — the ledger's short hash.</summary>
    public static string Hash8(string text)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text ?? ""));
        return Convert.ToHexString(hash)[..8].ToLowerInvariant();
    }
}

/// <summary>
/// What each statement met in one piece of work templates to, under each set of the consumer's rules. A run reads its calls
/// under every rule Kronikol keeps, and those rules differ in much, but not in what a statement's head templates to: worked
/// out again for each rule it was most of what a run of 59,078 calls spent on its history at its end
/// (plans/HISTORY_SIZE_PLAN.md 5.1 b).
/// </summary>
internal sealed class StatementHeads
{
    private readonly Dictionary<(string Head, string? Rules, bool Read), string> _heads = [];
    private readonly Dictionary<(string Content, string? Category, string? Method), (string Head, StatementReading.Reading Read)> _read = [];
    private readonly StringBuilder _buffer = new(4096);

    /// <summary>
    /// <see cref="InteractionShape.StatementHead"/> of <paramref name="head"/> under <paramref name="rules"/>, or for one rule 13 has read
    /// (<paramref name="read"/>) <see cref="InteractionShape.ReadHead"/>, worked out once.
    /// </summary>
    public string Of(string head, HistoryShapeRules? rules, bool read = false)
    {
        var key = (head, rules?.Hash, read);
        if (!_heads.TryGetValue(key, out var templated))
            _heads[key] = templated = read ? InteractionShape.ReadHead(head, rules) : InteractionShape.StatementHead(head, rules);
        return templated;
    }

    /// <summary><see cref="CallOperation.Statement"/> of a call's content, read once however many calls sent it.</summary>
    public (string Head, StatementReading.Reading Read) Read(string content, string? category, string? method)
    {
        // Only a Redis value and what Elasticsearch is sent are read by the call's label as well.
        var key = (content, category, category?.ToUpperInvariant() is "REDIS" or "ELASTICSEARCH" ? method : null);
        if (!_read.TryGetValue(key, out var statement))
            _read[key] = statement = CallOperation.Statement(content, category, method, _buffer);
        return statement;
    }
}
