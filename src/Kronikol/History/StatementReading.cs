using System.Globalization;
using System.Text;
using System.Text.Json;
using Kronikol.Constants;
using Kronikol.PlantUml;
using Kronikol.Reports;
using Kronikol.Sql;

namespace Kronikol.History;

/// <summary>
/// A statement as fingerprint rule 13 reads it (plans/HISTORY_SIZE_PLAN.md 5.4, #246): its first line with a marker for each value in it,
/// however long the value is and whatever line it ends on. What a test sent is then in no call's line, and no part of what tells two
/// calls apart; what was sent it in, the names, the operators and a query's comments, is there as it stands.
/// </summary>
/// <remarks>
/// Rule 12 and those before it cut the statement at 2,000 characters first and then looked for closed quotes, by one dialect's rules
/// (<see cref="InteractionShape.TemplateStatement(string)"/>). A value the cut or the line's end left open was written as it was sent, and one
/// apostrophe in a name, a comment or an escape did the same to every value behind it. Here one pass goes over the statement with the
/// dialect its call's category names. Where the two cannot differ the statement is keyed as it was: the pass says so itself
/// (<see cref="Reading.Text"/> is null), so a move of the rule costs such a call nothing.
/// </remarks>
internal static class StatementReading
{
    /// <summary>What rule 13 made of a statement.</summary>
    /// <param name="Text">The statement with its markers, its ids and numbers not templated yet; null when it is read as rule 12 reads it.</param>
    /// <param name="Tells">Whether rule 12's line can hold text that this one leaves out.</param>
    internal readonly record struct Reading(string? Text, bool Tells);

    /// <summary>How much of a read statement is kept: more than its key can hold, whatever its ids and numbers template to.</summary>
    private const int Limit = 2000;

    /// <summary>Where the dialects differ in what ends a value, and in what is one.</summary>
    [Flags]
    private enum Dialect
    {
        None = 0,

        /// <summary>A backslash escapes the character behind it, in every string.</summary>
        Backslash = 1,

        /// <summary>A double-quoted string is a value.</summary>
        DoubleQuotedValues = 1 << 1,

        /// <summary>
        /// A double-quoted string is a name wherever it stands. In a dialect with neither trait it is one too, but where something is compared
        /// with it: SQLite has it for a value where no column has that name, and SQL Server by a setting.
        /// </summary>
        DoubleQuotedNames = 1 << 2,

        /// <summary><c>`name`</c>.</summary>
        Backticks = 1 << 3,

        /// <summary><c>[name]</c>.</summary>
        Brackets = 1 << 4,

        /// <summary><c>root["name"]</c>: a string behind a bracket is a property. And a provider that writes every value into the statement, a boolean too.</summary>
        Properties = 1 << 5,

        /// <summary><c>#a comment</c>, or only <c># a comment</c>; and <c>--</c> only before a space.</summary>
        HashComments = 1 << 6,
        SpacedHashes = 1 << 7,
        SpacedDashes = 1 << 8,

        /// <summary>A comment within a comment.</summary>
        NestedComments = 1 << 9,

        /// <summary><c>E'it\'s'</c>.</summary>
        EscapeStrings = 1 << 10,

        /// <summary><c>$tag$a value$tag$</c>.</summary>
        DollarQuotes = 1 << 11,

        /// <summary><c>q'[a value]'</c>.</summary>
        QuoteOperator = 1 << 12,

        /// <summary><c>'''a value'''</c> and <c>"""a value"""</c>.</summary>
        TripleQuotes = 1 << 13,

        /// <summary><c>INSERT INTO t FORMAT JSONEachRow {"a":1}</c>: what is behind the format is data.</summary>
        FormattedData = 1 << 14,

        /// <summary><c>FROM "an-index" | WHERE a == "x"</c>: a string in front of the first bar is a name.</summary>
        Piped = 1 << 15,

        /// <summary>The category names no dialect: a construct is read as the one dialect that has it reads it, where no other gives it a meaning.</summary>
        Unknown = 1 << 16,

        PostgreSql = DoubleQuotedNames | EscapeStrings | DollarQuotes | NestedComments
    }

    private static Dialect DialectOf(string? category, string statement) => category?.ToUpperInvariant() switch
    {
        "SQLSERVER" => Dialect.Brackets | Dialect.NestedComments,
        "POSTGRESQL" => Dialect.PostgreSql,
        "MYSQL" => Dialect.Backslash | Dialect.DoubleQuotedValues | Dialect.Backticks | Dialect.HashComments | Dialect.SpacedDashes,
        "SQLITE" => Dialect.Brackets | Dialect.Backticks,
        "ORACLE" => Dialect.DoubleQuotedNames | Dialect.QuoteOperator,
        "CLICKHOUSE" => Dialect.Backslash | Dialect.DoubleQuotedNames | Dialect.Backticks | Dialect.SpacedHashes | Dialect.NestedComments | Dialect.DollarQuotes | Dialect.FormattedData,
        "SPANNER" or "BIGQUERY" => Dialect.Backslash | Dialect.DoubleQuotedValues | Dialect.Backticks | Dialect.HashComments | Dialect.TripleQuotes,
        "COSMOSDB" => Dialect.Backslash | Dialect.DoubleQuotedValues | Dialect.Properties,
        // ES|QL and EQL have values in double quotes, and Elasticsearch's SQL has names.
        "ELASTICSEARCH" when !Array.Exists(OpeningsOfSql, word => Starts(statement, word)) => Dialect.Backslash | Dialect.DoubleQuotedValues | Dialect.Backticks | Dialect.TripleQuotes | Dialect.Piped,
        _ => Dialect.Unknown | Dialect.Backticks | Dialect.EscapeStrings | Dialect.DollarQuotes | Dialect.QuoteOperator | Dialect.NestedComments
    };

    private static readonly string[] OpeningsOfSql = ["SELECT", "WITH", "SHOW", "DESCRIBE", "DESC", "EXPLAIN"];

    private static bool Names(string? category, string known) => string.Equals(category, known, StringComparison.OrdinalIgnoreCase);

    private static bool Starts(ReadOnlySpan<char> statement, string word) =>
        statement.TrimStart() is var text && text.StartsWith(word, StringComparison.OrdinalIgnoreCase) && (text.Length == word.Length || !IsWord(text[word.Length]));

    /// <summary>The categories whose content is a document wherever it opens like one; in any other a bracket can open a name.</summary>
    private static bool HoldsDocuments(string? category) => category?.ToUpperInvariant() is "MONGODB" or "DYNAMODB" or "ELASTICSEARCH" or "ATLASDATAAPI" or "BIGTABLE" or "COSMOSDB";

    /// <summary>
    /// Reads the content of a statement-shaped call. <paramref name="head"/> is what rule 12 reads of it
    /// (<see cref="InteractionShape.StatementLine"/>), <paramref name="method"/> the call's label, which says whether a Redis value is a hash's.
    /// </summary>
    /// <param name="content">The request's content.</param>
    /// <param name="category">The call's category (<see cref="DependencyCategories"/>).</param>
    /// <param name="method">The call's label.</param>
    /// <param name="head">Rule 12's head, or for <paramref name="asItStands"/> that of rules 6 and 7.</param>
    /// <param name="asItStands">Whether the content is read from its start, with no prologue left out and no query taken from a document: what rules 6 and 7 did.</param>
    /// <param name="buffer">What to write in, for a caller that reads many.</param>
    public static Reading Of(string content, string? category, string? method, string head, bool asItStands = false, StringBuilder? buffer = null)
    {
        var statement = content;
        bool other = false, tells = false;
        if (Names(category, DependencyCategories.Redis))
        {
            if (Document(content) is not { } document)
            {
                statement = Value(content, method);
                return statement == content.Trim() ? default : new Reading(statement, !IsNumber(content.AsSpan().Trim()));
            }
            // What a capture says behind a value it cut is no part of it.
            (statement, other) = (document, document.Length < content.Length);
        }

        if (!asItStands)
        {
            var (query, refused) = QueryOf(content, category, method);
            if (query is not null)
                statement = query;
            tells = refused;
        }
        other |= tells;
        var sent = ReferenceEquals(statement, content) ? statement.IndexOf(SqlRowFormatter.ParametersMarker, StringComparison.Ordinal) : -1;
        // What a statement was sent with is whatever a test sent, and no part of it: a quote in a parameter closed what another dialect had left open in
        // the statement, and the value behind it went into the key.
        if (sent >= 0 && !statement.AsSpan(0, sent).IsWhiteSpace())
            statement = statement[..sent];
        else
            sent = -1;

        var scan = new Scan(statement, DialectOf(category, statement), buffer?.Clear() ?? new StringBuilder(256)) { SentWithParameters = sent >= 0 };
        if (HoldsDocuments(category) ? statement.AsSpan().TrimStart() is ['{' or '[', ..] : OpensADocument(statement))
        {
            scan.Document();
        }
        else
        {
            // Rule 12 took whatever opens with a bracket for a document, and looked for no single quote in it.
            other = tells |= head.StartsWith('{') || head.StartsWith('[');
            scan.Recognise();
            if (!asItStands)
                scan.PastThePrologue();
            scan.Statement();
            // What rule 12 read of a batch whose SET has no semicolon: the SET, or what stands behind a later one.
            tells |= scan.Unended && head.AsSpan().ContainsAny('\'', '"');
        }

        (other, tells) = (other || scan.Other, tells || scan.Tells);
        if (!other)
            return default;
        var text = FailureText.Truncate(scan.Text, Limit);
        return InteractionShape.ReadAlike(head, text, whole: tells) ? default : new Reading(text, tells && head.Length > 0);
    }

    /// <summary>
    /// A label of a statement-shaped call: the operation and what it is done to. Some trackers put more behind it at their raw verbosity, a
    /// filter, a row's key or a document's id, and a procedure's arguments where a line break stands behind its name; the call's own statement
    /// has them. How many it wrote (<c>Insert (×3) → orders</c>) is what was sent, and an index can be named by the day or by an id.
    /// </summary>
    public static string Label(string method, string? category) => InteractionShape.TemplateLabel(WithoutWhatWasSent(method, category)).Replace(" (×{n})", "", StringComparison.Ordinal);

    /// <summary>A label without what can be a value in it.</summary>
    internal static string WithoutWhatWasSent(string method, string? category)
    {
        var end = method.AsSpan().IndexOfAny(['\'', '"', '{', '\t', '\r', '\n']);
        var label = end < 0 ? method : method[..end].TrimEnd();
        // Elasticsearch's `IndexDocument /orders/5`.
        if (Names(category, DependencyCategories.Elasticsearch) && label.IndexOf(" /", StringComparison.Ordinal) is > 0 and var index
            && label.IndexOf('/', index + 2) is > 0 and var id && !label.AsSpan(id).StartsWith("/_"))
            return label[..id];
        // MongoDB's `Find shop.users filter=` and Bigtable's `ReadRows table=t row=`.
        if (label.IndexOf(" filter=", StringComparison.Ordinal) is > 0 and var filter)
            return label[..filter];
        return label.IndexOf(" table=", StringComparison.Ordinal) is > 0 and var table && label.IndexOf(" row=", table, StringComparison.Ordinal) is > 0 and var row ? label[..row] : label;
    }

    // ─── What a call's content is ────────────────────────────────

    /// <summary>Whether a text is JSON's object or list, and not a name in brackets (<c>[dbo].[P]</c>) or an escape (<c>{call p('x')}</c>).</summary>
    internal static bool OpensADocument(string text)
    {
        var rest = text.AsSpan().TrimStart();
        if (rest is not ['{' or '[', ..])
            return false;
        var inside = rest[1..].TrimStart();
        if (rest[0] == '{')
            return inside is [] or ['"' or '}', ..];
        return inside is [] or ['{' or '[' or '"' or ']' or '-' or (>= '0' and <= '9'), ..] || StartsWithLiteral(inside);

        static bool StartsWithLiteral(ReadOnlySpan<char> value)
        {
            foreach (var literal in (string[])["true", "false", "null"])
                if (value.StartsWith(literal, StringComparison.Ordinal) && value[literal.Length..].TrimStart() is [',' or ']', ..])
                    return true;
            return false;
        }
    }

    /// <summary>A Redis value that is JSON's object or list to its end, or to where the capture cut it; null for any other: a line of a log can open like one.</summary>
    private static string? Document(string content)
    {
        if (!OpensADocument(content))
            return null;
        var (text, _) = PlantUmlCreator.SplitTruncationMarker(content);
        // A line break within a string is no JSON, and what a test can send.
        return PlantUmlCreator.IsJsonPrefix(text.Replace('\r', ' ').Replace('\n', ' ')) ? text : null;
    }

    /// <summary>
    /// A Redis command's content, which is the value it wrote: a number, an id or a time by its marker, and any other as one value. A
    /// hash's fields are its shape, as a document's are, and what they hold are values.
    /// </summary>
    private static string Value(string content, string? method)
    {
        var text = content.Trim();
        if (InteractionShape.StatementHead(InteractionShape.StatementLine(text), null) is "{n}" or "{id}" or "{ts}" && !text.AsSpan().ContainsAny('\r', '\n'))
            return text;
        if (IsNumber(text))
            return "{n}";
        if (method is null || !(method.Contains("hash", StringComparison.OrdinalIgnoreCase) || method.Contains("hset", StringComparison.OrdinalIgnoreCase)
                || method.Contains("hmset", StringComparison.OrdinalIgnoreCase) || method.Contains("mset", StringComparison.OrdinalIgnoreCase)))
            return "{v}";
        var fields = new List<string>();
        foreach (var pair in text.Split(", "))
            if (pair.IndexOf('=') is > 0 and <= 80 and var at && pair.AsSpan(0, at).IndexOfAnyExcept(FieldCharacters) < 0 && fields.Count < 20)
                fields.Add(pair[..at] + "={v}");
        return fields.Count == 0 ? "{v}" : string.Join(", ", fields);
    }

    /// <summary>Whether a text is a number, whatever its sign and spelling: <c>-5</c>, <c>19.99</c>, <c>1E+20</c>.</summary>
    private static bool IsNumber(ReadOnlySpan<char> text)
    {
        if (text is ['-' or '+', ..])
            text = text[1..];
        var digits = 0;
        while (digits < text.Length && char.IsAsciiDigit(text[digits])) digits++;
        return digits > 0 && Fraction(text, digits) == text.Length;
    }

    private static readonly System.Buffers.SearchValues<char> FieldCharacters =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_.:-");

    /// <summary>
    /// The statement a document carries as a string, as Cosmos DB's, BigQuery's and Elasticsearch's query bodies do; and whether it has a
    /// <c>query</c> that is none. A document of a test's own can have a field of that name, and what is in it was sent like the rest of it: one
    /// that is stored, by its database or its call's label, one with an <c>id</c>, which every document of Cosmos DB has and no query, one with
    /// a field that no request of Elasticsearch's has, or one whose text opens with no word a statement opens with.
    /// </summary>
    private static (string? Query, bool Refused) QueryOf(string content, string? category, string? method)
    {
        if (content.AsSpan().TrimStart() is not ['{', ..] || !content.Contains("\"query\"", StringComparison.Ordinal))
            return (null, false);
        string? query = null;
        var elastic = Names(category, DependencyCategories.Elasticsearch);
        var stored = elastic ? Array.Exists(Stores, word => method?.StartsWith(word, StringComparison.Ordinal) == true)
            : category?.ToUpperInvariant() is "MONGODB" or "DYNAMODB" or "ATLASDATAAPI" or "BIGTABLE" or "REDIS";
        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(content), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                return (null, false);
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString()!;
                if (!reader.Read())
                    break;
                stored |= name == "id" || (elastic && !AskedWith.Contains(name));
                if (name == "query" && query is null)
                    query = reader.TokenType == JsonTokenType.String && reader.GetString() is { Length: > 0 } found ? found : "";
                reader.Skip();
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // Cut where it was captured. What was read of it stands: rule 12 stopped at the query as well.
        }
        // EQL opens with the name of a kind of event: `process where process.name == "x"`.
        var asked = query is { Length: > 0 } && (OpensAStatement(query) || (elastic && (Starts(query, "TS") || query.Contains(" where ", StringComparison.Ordinal))));
        return query is not { Length: > 0 } ? (null, false) : stored || !asked ? (null, true) : (query, false);
    }

    /// <summary>How the labels of Elasticsearch's calls begin that write a document.</summary>
    private static readonly string[] Stores = ["Index", "Create", "Update", "Bulk", "Put"];

    /// <summary>The fields of the bodies its SQL and its ES|QL are asked with. The client's <c>CreateAsync</c> writes a document under the label those have.</summary>
    private static readonly HashSet<string> AskedWith = new(StringComparer.Ordinal)
    {
        "query", "params", "filter", "columnar", "locale", "time_zone", "version", "profile", "pragma", "tables", "accept_pragma_risks", "include_ccs_metadata", "include_execution_metadata",
        "allow_partial_results", "allow_partial_search_results", "project_routing", "wait_for_completion_timeout", "keep_on_completion", "keep_alive", "fetch_size", "cursor", "catalog", "mode",
        "client_id", "binary_format", "size", "fields", "timestamp_field", "event_category_field", "tiebreaker_field", "result_position", "case_sensitive", "page_timeout", "request_timeout", "field_multi_value_leniency", "index_using_frozen", "index_include_frozen", "runtime_mappings"
    };

    private static readonly HashSet<string> Openings = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "WITH", "FROM", "INSERT", "UPDATE", "DELETE", "MERGE", "REPLACE", "UPSERT", "CREATE", "ALTER", "DROP", "TRUNCATE", "EXEC", "EXECUTE", "CALL", "DECLARE",
        "BEGIN", "SET", "SHOW", "DESCRIBE", "EXPLAIN", "EXPORT", "LOAD", "GRANT", "REVOKE", "ASSERT", "ROW"
    };

    /// <summary>The same behind a <c>SET</c>, where a word of a batch's own can stand.</summary>
    private static readonly HashSet<string> OpeningsOfABatch = new([.. Openings, "IF", "WHILE", "USE", "PRINT", "COMMIT", "ROLLBACK"], StringComparer.OrdinalIgnoreCase);

    /// <summary>What can stand right in front of a literal's quote.</summary>
    private static readonly HashSet<string> OfALiteral = new(StringComparer.OrdinalIgnoreCase) { "N", "E", "B", "X", "R", "RB", "BR", "Q", "NQ", "U", "DATE", "TIME", "DATETIME", "TIMESTAMP", "INTERVAL", "JSON", "NUMERIC" };

    /// <summary>What a value stands behind and nothing is taken from, and what no column is called.</summary>
    private static readonly HashSet<string> BeforeAValue = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "DISTINCT", "ALL", "WHERE", "HAVING", "ON", "AND", "OR", "NOT", "BETWEEN", "LIKE", "WHEN", "THEN", "ELSE", "CASE", "BY", "RETURN"
    };

    internal static bool OpensAStatement(string text)
    {
        var rest = text.AsSpan().TrimStart();
        if (rest is ['(' or '#', ..] || rest.StartsWith("--") || rest.StartsWith("/*"))
            return true;
        var word = 0;
        while (word < rest.Length && char.IsAsciiLetter(rest[word])) word++;
        return word > 0 && Openings.Contains(rest[..word].ToString());
    }

    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c is '_' or '@';

    // ─── The pass ────────────────────────────────────────────────

    /// <summary>What the innermost bracket opened.</summary>
    private enum Within { Nothing, List, Row, Array, Index, Object }

    /// <summary>
    /// What a list has between two commas, where that is one value or one numbered parameter: its kind and where it ends, a parameter's name
    /// without the number, and whether rule 12 wrote text of it.
    /// </summary>
    private readonly record struct Item(char Kind, int End, int At, int Length, bool Tells);

    /// <summary>Behind the fraction, the exponent and the suffix of the number whose digits end at a place, or the place when it has none of them.</summary>
    private static int Fraction(ReadOnlySpan<char> text, int at)
    {
        var end = at;
        while (end + 1 < text.Length && text[end] == '.' && char.IsAsciiDigit(text[end + 1]))
            for (end++; end < text.Length && char.IsAsciiDigit(text[end]);) end++;
        if (end < text.Length && text[end] is 'e' or 'E')
        {
            var power = end + 1;
            if (power < text.Length && text[power] is '+' or '-') power++;
            if (power < text.Length && char.IsAsciiDigit(text[power]))
            {
                while (power < text.Length && char.IsAsciiDigit(text[power])) power++;
                end = power;
            }
        }
        // Oracle's `1.5E0d` and `2.5f`.
        if (end > at && end < text.Length && text[end] is 'd' or 'D' or 'f' or 'F' && (end + 1 == text.Length || !IsWord(text[end + 1])))
            end++;
        return end < text.Length && IsWord(text[end]) ? at : end;
    }

    /// <summary>One pass over a statement or a document, which writes what it reads and knows where rule 12 can have read otherwise.</summary>
    private ref struct Scan(string source, Dialect dialect, StringBuilder buffer)
    {
        private readonly ReadOnlySpan<char> _text = source;
        private readonly StringBuilder _to = buffer;
        private int _at;
        private int _start;
        private bool _space;

        // What stands in front: the last word when nothing is behind it, and the last other character.
        private (int At, int Length) _word;
        private char _last;
        private string? _code;

        // The word the statement opened with, and whether the one in front is a name for where it stands, as in `INSERT INTO Value (`.
        private (int At, int Length) _first;
        private bool _named;

        // What has been read: a SELECT, the first bar, a row of VALUES that has just ended.
        private bool _selects, _piped, _row;

        // What the brackets open are, three bits for each and the innermost lowest, and in a list what stands in front of the next comma.
        private ulong _open;
        private Item _item;

        /// <summary>Whether rule 12 can have read the statement otherwise, so that the two are to be compared.</summary>
        public bool Other { get; private set; }

        /// <summary>Whether its line can then hold what was sent.</summary>
        public bool Tells { get; private set; }

        /// <summary>Whether a SET in front of the statement ends without a semicolon, which rule 12 looked for.</summary>
        public bool Unended { get; private set; }

        /// <summary>Whether the note lists what the statement was sent with behind it, which is not read.</summary>
        public bool SentWithParameters { get; init; }

        public readonly string Text => _to.ToString();

        private readonly bool Has(Dialect trait) => (dialect & trait) != 0;

        private readonly Within Inside => (Within)(_open & 7);

        // `ARRAY['a', 'b']` opens as an index does, which has no comma in it.
        private readonly bool Listed => Inside is Within.List or Within.Array or Within.Index;

        private void Differs(bool tells = true)
        {
            Other = true;
            Tells |= tells;
        }

        // Past what rule 12 kept of the statement, whose cut can have fallen anywhere.
        private void Differs(int at)
        {
            if (at - _start > Limit)
                Differs(tells: false);
        }

        // Rule 12 reads the first line with each run of white space as one space, and so does this.
        private void Put(char c)
        {
            if (_space && _to.Length > 0)
                _to.Append(' ');
            _space = false;
            _to.Append(c);
        }

        private void Put(ReadOnlySpan<char> text)
        {
            foreach (var c in text)
                if (char.IsWhiteSpace(c)) _space = true;
                else Put(c);
        }

        private void PutMarker(string marker)
        {
            if (_space && _to.Length > 0)
                _to.Append(' ');
            _space = false;
            _to.Append(marker);
        }

        /// <summary>
        /// Takes from the statement what it says of its dialect. A table in double quotes: they hold names, as under MySQL's ANSI_QUOTES and in
        /// Spanner's PostgreSQL dialect. And where the category names none, a name in backticks: MySQL's, whose double quotes hold values. Whether
        /// a backslash escapes a quote there is asked of the statement as a whole, of which only one of the two readings makes sense.
        /// </summary>
        public void Recognise()
        {
            var unknown = Has(Dialect.Unknown);
            var (plain, escaped) = (0, 0);
            if (unknown && (_text.IndexOf("\\'") >= 0 || _text.IndexOf("\\\"") >= 0))
            {
                plain = Faults();
                dialect |= Dialect.Backslash;
                escaped = Faults();
                if (escaped >= plain)
                    dialect &= ~Dialect.Backslash;
            }
            if (unknown ? !_text.Contains('`') : !Has(Dialect.DoubleQuotedValues) || Has(Dialect.Properties | Dialect.Piped) || !_text.Contains('"'))
                return;
            var (depth, table, ticks) = (0, false, false);
            for (var at = 0; at < _text.Length;)
            {
                var c = _text[at];
                if (char.IsWhiteSpace(c))
                {
                    at++;
                }
                else if (IsWord(c))
                {
                    var from = at;
                    while (at < _text.Length && IsWord(_text[at])) at++;
                    _word = (from, at - from);
                    // A function has a FROM of its own, `EXTRACT(YEAR FROM "2026-01-01")`.
                    table = depth == 0 && (Is("FROM") || Is("JOIN") || Is("INTO") || Is("UPDATE") || Is("TABLE"));
                }
                else if (c is '-' or '/' or '#' && Comment(at) is > 0 and var comment)
                {
                    at = comment;
                }
                else if (c == '"' && table)
                {
                    dialect = unknown ? dialect : Has(Dialect.TripleQuotes) ? Dialect.PostgreSql : dialect & ~Dialect.DoubleQuotedValues;
                    ticks = false;
                    break;
                }
                else
                {
                    (table, ticks) = (false, ticks || c == '`');
                    depth += c == '(' ? 1 : c == ')' ? -1 : 0;
                    at = Past(at);
                }
            }
            if (ticks && unknown)
                dialect |= Dialect.DoubleQuotedValues | Dialect.HashComments | (escaped <= plain ? Dialect.Backslash : Dialect.None);
            _word = default;
        }

        /// <summary>
        /// How little sense a statement makes as its dialect reads it: 2 where a string has a word right in front or right behind, or a backslash
        /// stands in none, as in text that is taken for the statement, 1 where a string or a comment does not end or has a quote in it, and 0
        /// otherwise.
        /// </summary>
        private int Faults()
        {
            var worst = 0;
            for (var at = 0; at < _text.Length;)
            {
                var c = _text[at];
                if (IsWord(c))
                {
                    var from = at;
                    while (at < _text.Length && IsWord(_text[at])) at++;
                    _word = (from, at - from);
                    continue;
                }
                if (c == '\\')
                    return 2;
                var end = Past(at);
                if (c is '\'' or '"')
                {
                    // `N'a'` and MySQL's `_utf8'a'`.
                    if (c == '\'' && _word.Length > 0 && _word.At + _word.Length == at && _text[_word.At] != '_' && !OfALiteral.Contains(_text.Slice(_word.At, _word.Length).ToString()))
                        return 2;
                    Quoted(at, Prefix(at), out var closed, out _);
                    if (closed && end < _text.Length && IsWord(_text[end]))
                        return 2;
                    worst |= closed ? 0 : 1;
                }
                else if (c is '/' or '-' && end > at + 1 && (c == '/' ? end == _text.Length && !_text.EndsWith("*/") : _text[at..end].Contains('\'')))
                {
                    // A comment to the end of the line with a quote in it, as of a test of injection: `'\' OR 1=1 --x'`.
                    worst = 1;
                }
                at = end;
            }
            return worst;
        }

        /// <summary>
        /// Goes past the <c>SET</c> statements EF Core opens every batch with. A batch of nothing else, or of nothing but the parameters a
        /// tracker lists below it, is what it is.
        /// </summary>
        public void PastThePrologue()
        {
            var end = 0;
            // Rule 12 ended a statement at the first semicolon, in a value as well, and nowhere without one.
            var other = false;
            while (true)
            {
                var at = end;
                while (at < _text.Length && char.IsWhiteSpace(_text[at])) at++;
                if (at + 3 >= _text.Length || !_text.Slice(at, 3).Equals("SET", StringComparison.OrdinalIgnoreCase) || !char.IsWhiteSpace(_text[at + 3]))
                    break;
                // `SET NOCOUNT ON` needs none: it ends where a word that opens a statement stands behind a value, and in no bracket.
                var (depth, valued, open) = (0, false, false);
                for (at += 3; at < _text.Length && _text[at] != ';';)
                {
                    var c = _text[at];
                    if (IsWord(c))
                    {
                        var from = at;
                        while (at < _text.Length && IsWord(_text[at])) at++;
                        // MySQL's `SET CHARACTER SET utf8mb4` is one.
                        if (valued && depth == 0 && OpeningsOfABatch.Contains(_text[from..at].ToString()) && !_text[..from].TrimEnd().EndsWith("CHARACTER", StringComparison.OrdinalIgnoreCase))
                        {
                            (at, open) = (from, true);
                            break;
                        }
                        valued = true;
                        continue;
                    }
                    var comment = c is '-' or '/' or '#' ? Comment(at) : 0;
                    var past = comment > 0 ? comment : c is '\'' or '"' or '`' or '[' or '$' ? Past(at) : at + 1;
                    other |= _text[at..past].Contains(';');
                    depth += c == '(' ? 1 : c == ')' ? -1 : 0;
                    if (comment == 0 && !char.IsWhiteSpace(c))
                        valued = c is '\'' or '"' or '`' or ')' or ']' || past > at + 1;
                    at = past;
                }
                if (at >= _text.Length)
                    break;
                end = open ? at : at + 1;
                Unended |= open;
            }
            if (end == 0 && !other)
                return;
            var rest = _text[end..].TrimStart();
            // Rule 12 took the parameters' line for the statement of a batch that had nothing else behind its settings.
            var listed = rest.IsEmpty && SentWithParameters;
            if (listed || other || Unended)
                Differs(tells: listed || other);
            _at = _start = rest.IsEmpty || listed ? 0 : end;
        }

        /// <summary>Behind the value, the name or the comment at a place, or behind the character when none opens there.</summary>
        private int Past(int at) => _text[at] switch
        {
            '\'' or '"' => Quoted(at, Prefix(at), out _, out _),
            '`' when Has(Dialect.Backticks) => Named(at, '`'),
            '[' when Bracketed(at) => Named(at, ']'),
            '$' when Dollar(at) is { } tag => Closing(at + tag.Length, tag),
            '-' or '/' or '#' => Comment(at) is > 0 and var comment ? comment : at + 1,
            _ => at + 1
        };

        /// <summary>A query or a command.</summary>
        public void Statement()
        {
            while (_at < _text.Length && _to.Length <= Limit)
            {
                var c = _text[_at];
                if (c is '\r' or '\n')
                {
                    // Rule 12 took what is in front of the first line break, though it was nothing.
                    if (_to.Length > 0)
                        break;
                    Differs(tells: false);
                    _at++;
                }
                else if (char.IsWhiteSpace(c))
                {
                    _space = true;
                    _at++;
                }
                else if (c is '-' or '/' or '#' && Comment(_at) is > 0 and var comment)
                {
                    if (!Commented(comment))
                        break;
                }
                else
                {
                    if (!Token(c))
                        break;
                }
            }
            Differs(at: _at);
        }

        /// <summary>What stands at the place, a space or a comment aside; false when the line ends in it.</summary>
        private bool Token(char c)
        {
            var row = _row;
            _row = false;
            switch (c)
            {
                case >= '0' and <= '9':
                    Number();
                    return true;
                case var letter when IsWord(letter):
                    Word();
                    return !(Has(Dialect.FormattedData) && Is("FORMAT") && !_named && !_selects && Opens("INSERT") && Data());
                case '\'' or '"':
                    if (!Quote(c)) return false;
                    break;
                case '`' when Has(Dialect.Backticks):
                    if (!Copy(Named(_at, '`'))) return false;
                    break;
                case '[' when Bracketed(_at):
                    if (!Copy(Named(_at, ']'))) return false;
                    c = ']';
                    break;
                case '$' when Dollar(_at) is { } tag:
                    DollarQuoted(tag);
                    break;
                case ',' when Listed && Again():
                    return true;
                case '-' when Signs():
                    // A number's sign, and a value's: `> -0.1` is `> 51.5`. What is behind it stands by itself.
                    Differs(tells: false);
                    _space |= _word.Length > 0;
                    _at++;
                    return true;
                default:
                    if (c == '(') Open(Is("IN") ? Within.List : Is("VALUES") || (Is("VALUE") && !_named) || (row && _last == ',') ? Within.Row : Within.Nothing);
                    else if (c == '[') Open(_at > 0 && (IsWord(_text[_at - 1]) || _text[_at - 1] is ']' or ')' or '}' or '"') ? Within.Index : Within.Array);
                    else if (c == '{') Open(Within.Object);
                    else if (c is ')' or ']' or '}') Close();
                    else if (c == ',') _row = row;
                    else if (c == '|') _piped = true;
                    Put(c);
                    _at++;
                    break;
            }
            (_word, _last) = (default, c);
            return true;
        }

        private void Open(Within what)
        {
            _open = _open << 3 | (uint)what;
            _item = Listed ? Element(_at + 1) : default;
        }

        private void Close()
        {
            _row = Inside == Within.Row;
            _open >>= 3;
            _item = default;
        }

        /// <summary>Whether a word opens the statement.</summary>
        private readonly bool Opens(string word) => _text.Slice(_first.At, _first.Length).Equals(word, StringComparison.OrdinalIgnoreCase);

        /// <summary>Whether a word stands right in front.</summary>
        private readonly bool Is(string word) => _word.Length == word.Length && _text.Slice(_word.At, _word.Length).Equals(word, StringComparison.OrdinalIgnoreCase);

        /// <summary>Behind the GUID that stands at a place without quotes, or the place when none does: a group of one can look like a number (<c>550e8400</c>).</summary>
        private readonly int Guid(int at)
        {
            const int length = 36;
            if (at + length > _text.Length || _text[at + 8] is not ('-' or '_'))
                return at;
            var text = _text.Slice(at, length);
            for (var i = 0; i < length; i++)
                if (i is 8 or 13 or 18 or 23 ? text[i] != text[8] : !char.IsAsciiHexDigit(text[i]))
                    return at;
            return at + length;
        }

        private void Word()
        {
            var from = _at;
            _at = Guid(_at);
            while (_at < _text.Length && (IsWord(_text[_at]) || (_text[_at] is '$' or '#' && Comment(_at) == 0))) _at++;
            var word = _text[from.._at];
            if (Has(Dialect.Properties) && word is "true" or "false" && _last != '.' && !Is("WHERE"))
            {
                Differs(tells: false);
                PutMarker("{b}");
                (_word, _last) = (default, 'b');
                return;
            }
            Put(word);
            _named = _last == '.' || Is("INTO") || Is("TABLE");
            var opens = _last == '(';
            (_word, _last) = ((from, _at - from), '\0');
            if (_first.Length == 0)
                _first = _word;
            // `(a, b) IN (SELECT "a", "b" FROM t)`: what stands in the brackets is no list.
            if (opens && Inside == Within.List && (Is("SELECT") || Is("WITH")))
                _open &= ~7UL;
            _selects |= Is("SELECT");
        }

        private void Number()
        {
            var (end, kind) = NumberAt(_at);
            if (kind is 'n' or 'x')
            {
                Differs(tells: kind == 'x');
                PutMarker(kind == 'x' ? "{bin}" : "{n}");
            }
            else
            {
                Put(_text[_at..end]);
            }
            _at = end;
            (_word, _last) = (default, '0');
        }

        /// <summary>
        /// Behind what stands at a place and begins with a digit, and what it is: <c>x</c> bytes, <c>n</c> a number with more to it than digits,
        /// <c>d</c> digits alone, <c>i</c> an id, <c>w</c> a word. The patterns find the last three.
        /// </summary>
        private readonly (int End, char Kind) NumberAt(int from)
        {
            var at = Guid(from);
            while (at < _text.Length && char.IsAsciiDigit(_text[at])) at++;
            if (at == from + 1 && _text[from] == '0' && at < _text.Length && _text[at] is 'x' or 'X')
            {
                var bytes = at + 1;
                while (bytes < _text.Length && char.IsAsciiHexDigit(_text[bytes])) bytes++;
                if (bytes == _text.Length || !IsWord(_text[bytes]))
                    return (bytes, 'x');
            }
            // An id's short hex can be `12345e78`, and has eight characters at the least.
            if (Fraction(_text, at) is var end && end > at && (_text[at] == '.' || !char.IsAsciiDigit(_text[at + 1]) || end - from < 8))
                return (end, 'n');
            var word = at;
            while (word < _text.Length && IsWord(_text[word])) word++;
            return (word, word > at ? 'w' : at - from < 16 ? 'd' : 'i');
        }

        /// <summary>Whether a minus sign is a number's own, and not between two: no operand stands in front of it.</summary>
        private readonly bool Signs()
        {
            if (_at + 1 >= _text.Length || !char.IsAsciiDigit(_text[_at + 1]))
                return false;
            // `EXEC p -5`: a procedure's arguments are no sums.
            return _word.Length > 0 ? Opens("EXEC") || Opens("EXECUTE") || (Has(Dialect.Properties) && Is("VALUE") && !_named) || BeforeAValue.Contains(_text.Slice(_word.At, _word.Length).ToString()) : _last is '(' or '[' or ',' or '=' or '<' or '>' or ':' or '+' or '-' or '*' or '/' or '%' or '|' or '?';
        }

        /// <summary>
        /// Goes past the comma of a list and what stands behind it, where that is of the kind of what is in front of it. Each run of one kind is
        /// once, as in a document's list, since how many there are is what was sent too.
        /// </summary>
        private bool Again()
        {
            var item = Element(_at + 1);
            if (item.Kind == '\0' || item.Kind != _item.Kind || !_text.Slice(item.At, item.Length).SequenceEqual(_text.Slice(_item.At, _item.Length)))
            {
                _item = item;
                return false;
            }
            Differs(item.Tells);
            // A list of one has no space in front of a comma.
            (_at, _space) = (item.End, false);
            return true;
        }

        private readonly Item Element(int at)
        {
            while (at < _text.Length && char.IsWhiteSpace(_text[at])) at++;
            if (at >= _text.Length)
                return default;
            var (kind, end, named, tells, c) = ('\0', at, 0, false, _text[at]);
            var prefix = 0;
            while (prefix < 2 && at + prefix < _text.Length && char.IsAsciiLetter(_text[at + prefix])) prefix++;
            var quote = at + prefix < _text.Length ? _text[at + prefix] : c;
            if (quote == '\'' || (quote == '"' && (Has(Dialect.DoubleQuotedValues) || (prefix == 0 && Inside == Within.List && !Has(Dialect.DoubleQuotedNames)))))
            {
                end = Quoted(at + prefix, _text.Slice(at, prefix), out var closed, out var odd);
                // In double quotes rule 12 had only the first of a list for a value.
                (kind, tells) = quote == '"' ? ('v', true) : ('s', Otherwise(at + prefix, end, closed, odd));
            }
            else if (char.IsAsciiDigit(c) || (c == '-' && at + 1 < _text.Length && char.IsAsciiDigit(_text[at + 1])))
            {
                (end, var what) = NumberAt(c == '-' ? at + 1 : at);
                (kind, tells) = (what switch { 'd' => 'n', 'w' => '\0', _ => what }, what == 'x');
            }
            else if (c == '$' && Dollar(at) is { } tag)
            {
                (end, kind, tells) = (Closing(at + tag.Length, tag), 's', true);
            }
            else if (c is '@' or ':' or '$' or '?' or '%')
            {
                for (end++; end < _text.Length && IsWord(_text[end]);) end++;
                named = end - at;
                while (named > 1 && char.IsAsciiDigit(_text[at + named - 1])) named--;
                kind = c == '?' || end > at + 1 ? 'p' : '\0';
            }
            else if (char.IsAsciiLetter(c))
            {
                while (end < _text.Length && IsWord(_text[end])) end++;
                kind = _text[at..end] switch { "null" or "NULL" => '0', "true" or "false" when Has(Dialect.Properties) => 'b', _ => '\0' };
            }
            if (kind == '\0')
                return default;
            var behind = end;
            while (behind < _text.Length && char.IsWhiteSpace(_text[behind])) behind++;
            return behind < _text.Length && _text[behind] is ',' or ')' or ']' ? new Item(kind, end, at, named, tells) : default;
        }

        /// <summary>A string: a marker where it is a value, and itself where it is a name; false when the line ends in it.</summary>
        private bool Quote(char quote)
        {
            var end = Quoted(_at, Prefix(_at), out var closed, out var odd);
            var inside = _text[_at..end];
            // What rule 12 had for a value in double quotes: what something is compared with, and the first of an IN list.
            var compared = _last is '=' or '<' or '>' || Is("LIKE") || (_last == '(' && Inside == Within.List);
            var chained = end < _text.Length && _text[end] == '.';
            if (IsAName(quote == '\'', compared, chained, closed && IsKey(end)))
            {
                // Rule 12 paired an apostrophe in a name with the next one, and read a backslash in one as an escape.
                if (inside.ContainsAny('\'', '\\') || !closed)
                    Differs();
                else if (compared && !chained)
                    Differs(tells: false);
                return Copy(end);
            }

            // An apostrophe in a double-quoted value opened one to rule 12, and a doubled quote closed it.
            if (Otherwise(_at, end, closed, odd) || (quote == '"' && (!compared || chained || inside.Contains('\'') || inside[1..^1].Contains('"'))))
                Differs();
            PutMarker(quote == '\'' ? "'{s}'" : "\"{v}\"");
            _at = end;
            return true;
        }

        private readonly bool IsAName(bool single, bool compared, bool chained, bool keyed)
        {
            // `root["a"]`, and the field of an object: `{"a": 1}`.
            if (Has(Dialect.Properties) && _last == '[' && Inside == Within.Index)
                return true;
            if (keyed && Inside == Within.Object && _last is '{' or ',' && (!single || Has(Dialect.Properties)))
                return true;
            if (single)
                return false;
            // An alias is a name in MySQL too: `SELECT 1 AS "Value"`.
            if (Has(Dialect.DoubleQuotedValues))
                return Is("AS") || (Has(Dialect.Piped) && !_piped && (Opens("FROM") || Opens("TS")));
            if (Has(Dialect.DoubleQuotedNames) || chained)
                return true;
            // In a list, a row, the braces of a map (`{name: "a"}`).
            var listed = (Inside is Within.List or Within.Row && _last is '(' or ',') || (Inside == Within.Object && _last == ':');
            return !(compared || listed || IsAnArgument());
        }

        /// <summary>Whether what stands behind the name of a procedure that is called stands here: no column can.</summary>
        private readonly bool IsAnArgument() =>
            _last != '.' && (Opens("CALL") || Opens("EXEC") || Opens("EXECUTE")) && !(Is("CALL") || Is("EXEC") || Is("EXECUTE"));

        /// <summary>Whether rule 12 can have ended a single-quoted string elsewhere than here, or not have seen it end.</summary>
        private readonly bool Otherwise(int at, int end, bool closed, bool odd) =>
            odd || !closed || end - _start > Limit || _text[at..end].ContainsAny('\r', '\n', '\\');

        /// <summary>The letter or two that stand right in front of a quote and say how it is read (<c>N'</c>, <c>E'</c>, <c>nq'</c>).</summary>
        private readonly ReadOnlySpan<char> Prefix(int at) => _word.Length is 1 or 2 && _word.At + _word.Length == at ? _text.Slice(_word.At, _word.Length) : default;

        /// <summary>
        /// Behind the string that opens at a place. <paramref name="odd"/> when it is of a kind rule 12 did not know, which ended every string at the
        /// next quote that is not doubled.
        /// </summary>
        private readonly int Quoted(int at, ReadOnlySpan<char> prefix, out bool closed, out bool odd)
        {
            var quote = _text[at];
            (closed, odd) = (true, false);
            if (Has(Dialect.TripleQuotes) && at + 2 < _text.Length && _text[at + 1] == quote && _text[at + 2] == quote)
            {
                odd = true;
                for (var i = at + 3; i < _text.Length; i++)
                    if (_text[i] == '\\') i++;
                    else if (_text[i] == quote && i + 2 < _text.Length && _text[i + 1] == quote && _text[i + 2] == quote)
                        return i + 3;
                closed = false;
                return _text.Length;
            }

            if (Has(Dialect.QuoteOperator) && quote == '\'' && at + 1 < _text.Length && (prefix.Equals("q", StringComparison.OrdinalIgnoreCase) || prefix.Equals("nq", StringComparison.OrdinalIgnoreCase)))
            {
                odd = true;
                var ends = _text[at + 1] switch { '[' => ']', '(' => ')', '{' => '}', '<' => '>', var same => same };
                for (var i = at + 2; i + 1 < _text.Length; i++)
                    if (_text[i] == ends && _text[i + 1] == '\'')
                        return i + 2;
                closed = false;
                return _text.Length;
            }

            var backslash = Has(Dialect.Backslash) || (Has(Dialect.EscapeStrings) && prefix.Equals("E", StringComparison.OrdinalIgnoreCase));
            for (var i = at + 1; i < _text.Length;)
            {
                var next = _text[i..].IndexOfAny(quote, '\\');
                if (next < 0)
                    break;
                i += next;
                if (_text[i] == '\\')
                {
                    i += backslash ? 2 : 1;
                    continue;
                }
                if (i + 1 < _text.Length && _text[i + 1] == quote)
                {
                    i += 2;
                    continue;
                }
                return i + 1;
            }
            closed = false;
            return _text.Length;
        }

        /// <summary>Behind the name that opens at a place, a doubled bracket or backtick being part of it.</summary>
        private int Named(int at, char close)
        {
            for (var i = Next(close, at + 1); i < _text.Length; i = Next(close, i + 2))
                if (i + 1 >= _text.Length || _text[i + 1] != close)
                    return i + 1;
            return at + 1;
        }

        // Where the next closing bracket or backtick stands, so that a line full of opening ones is not searched to its end for each.
        private (char Of, int From, int At) _next;

        private int Next(char close, int from)
        {
            if (from >= _text.Length)
                return _text.Length;
            if (_next.Of != close || from < _next.From || from > _next.At)
                _next = (close, from, _text[from..].IndexOf(close) is >= 0 and var at ? from + at : _text.Length);
            return _next.At;
        }

        /// <summary>
        /// Whether a bracket opens a name. Where the dialect is not known it can open a list or an index as well (<c>ARRAY['a']</c>,
        /// <c>x['a']</c>), and what is in it says which: in a name the first quote stands behind a word (<c>[Owner's]</c>), which is none that
        /// a literal opens with, and a comment in one does not end in it.
        /// </summary>
        private bool Bracketed(int at)
        {
            if (Has(Dialect.Brackets))
                return true;
            // SQL Server's names have 128 characters at the most.
            if (!Has(Dialect.Unknown) || Next(']', at) is var end && (end == _text.Length || end - at > 256))
                return false;
            var inside = _text[(at + 1)..end];
            if (inside.ContainsAny('\r', '\n'))
                return false;
            for (var i = 0; i < inside.Length; i++)
            {
                var rest = inside[i..];
                if (rest[0] is '\'' or '"')
                {
                    var word = i;
                    while (word > 0 && char.IsLetterOrDigit(inside[word - 1])) word--;
                    return i > word && !OfALiteral.Contains(inside[word..i].ToString());
                }
                if (rest.StartsWith("--"))
                    return true;
                if (rest.StartsWith("/*"))
                    return rest.IndexOf("*/") < 0;
            }
            return false;
        }

        /// <summary>Behind the comment that opens at a place, which is at the most the end of the line; 0 when none does.</summary>
        private readonly int Comment(int at)
        {
            var rest = _text[at..];
            var line = rest[0] switch
            {
                '#' => Has(Dialect.HashComments) || (Has(Dialect.SpacedHashes) && rest.Length > 1 && rest[1] is ' ' or '!'),
                '-' => rest.StartsWith("--") && !(Has(Dialect.SpacedDashes) && rest.Length > 2 && !char.IsWhiteSpace(rest[2])),
                _ => false
            };
            if (line)
                return at + (rest.IndexOfAny('\r', '\n') is >= 0 and var end ? end : rest.Length);
            if (!rest.StartsWith("/*"))
                return 0;
            var depth = 1;
            for (var i = 2; i + 1 < rest.Length; i++)
            {
                if (rest[i] == '*' && rest[i + 1] == '/')
                {
                    i++;
                    if (--depth == 0)
                        return at + i + 1;
                }
                else if (Has(Dialect.NestedComments) && rest[i] == '/' && rest[i + 1] == '*')
                {
                    i++;
                    depth++;
                }
            }
            return _text.Length;
        }

        /// <summary>
        /// Writes a comment as it stands, but for a string behind a <c>=</c>: a library that tags the calls it makes writes other ones into each
        /// (<c>/*traceparent='00-..',tracestate='..'*/</c>). False when the line ends in it.
        /// </summary>
        private bool Commented(int end)
        {
            for (var at = _at; at + 1 < end && _text[at] is not ('\r' or '\n'); at++)
            {
                if (_text[at] != '=' || _text[at + 1] is not ('\'' or '"'))
                    continue;
                var quote = _text[at + 1];
                var close = at + 2;
                while (close < end && _text[close] != quote) close += _text[close] == '\\' ? 2 : 1;
                if (close >= end)
                    break;
                var front = _text[_at..(at + 1)];
                if (front.ContainsAny('\'', '"') || Otherwise(at + 1, close + 1, closed: true, odd: false) || (quote == '"' && _text[(at + 1)..close].Contains('\'')))
                    Differs();
                Put(front);
                PutMarker(quote == '\'' ? "'{s}'" : "\"{v}\"");
                (_at, at) = (close + 1, close);
            }
            return Copy(end);
        }

        /// <summary>Writes a name or a comment as it stands; false when its line ends in it, which is where the head ends.</summary>
        private bool Copy(int end)
        {
            var part = _text[_at..end];
            if (part.ContainsAny('\'', '"') && _text[_at] != '"')
                Differs();
            var line = part.IndexOfAny('\r', '\n');
            Put(line < 0 ? part : part[..line]);
            _at = end;
            return line < 0;
        }

        /// <summary><c>$$</c> or <c>$tag$</c>; null when a dollar opens neither, as in <c>$1</c>.</summary>
        private readonly string? Dollar(int at)
        {
            if (!Has(Dialect.DollarQuotes))
                return null;
            var end = at + 1;
            while (end < _text.Length && IsWord(_text[end])) end++;
            return end < _text.Length && _text[end] == '$' ? _text[at..(end + 1)].ToString() : null;
        }

        private readonly int Closing(int from, string tag) => _text[from..].IndexOf(tag, StringComparison.Ordinal) is >= 0 and var at ? from + at + tag.Length : _text.Length;

        /// <summary>A dollar-quoted value; or the code of a block or a function, which is a statement like the one around it.</summary>
        private void DollarQuoted(string tag)
        {
            if (_code == tag || (_code is null && (Opens("DO") || (Opens("CREATE") && Is("AS")))))
            {
                _code = _code is null ? tag : null;
                Put(tag);
                _at += tag.Length;
                return;
            }
            _at = Closing(_at + tag.Length, tag);
            Differs();
            PutMarker("'{s}'");
        }

        /// <summary>What stands behind <c>FORMAT name</c>: a document as one, and any other data as a value. False when nothing does.</summary>
        private bool Data()
        {
            var from = _at;
            while (from < _text.Length && char.IsWhiteSpace(_text[from])) from++;
            var end = from;
            while (end < _text.Length && IsWord(_text[end])) end++;
            var name = _text[from..end];
            var rest = _text[end..].TrimStart();
            if (name.IsEmpty)
                return false;
            _space = true;
            Put(name);
            _at = end;
            if (rest.IsEmpty || rest[0] == ';' || name.Equals("Values", StringComparison.OrdinalIgnoreCase))
            {
                (_word, _last) = (default, 'a');
                return false;
            }
            Differs();
            _space = true;
            if (rest[0] is '{' or '[')
            {
                while (char.IsWhiteSpace(_text[_at])) _at++;
                Document();
            }
            else
            {
                PutMarker("{v}");
            }
            return true;
        }

        /// <summary>
        /// A document: its fields as they stand, and what they hold by kind. In a list each run of one kind is once, since how many there are is
        /// what was sent too.
        /// </summary>
        public void Document()
        {
            // The kind of the list's element in front, and whether only a comma has come since.
            var (kind, comma) = ('\0', false);
            // MongoDB's `{ "$oid" : ".." }` is one value too: its kind, and where the one that is being read ends.
            var (of, ends) = ('\0', -1);
            var from = _to.Length;
            while (_at < _text.Length && _to.Length <= Limit)
            {
                var c = _text[_at];
                if (c is '\r' or '\n')
                {
                    if (_to.Length > from)
                        break;
                    Differs(tells: false);
                    _at++;
                    continue;
                }
                if (char.IsWhiteSpace(c))
                {
                    _space |= !comma;
                    _at++;
                    if (comma) _gap = true;
                    continue;
                }
                if (c == ',' && !comma)
                {
                    (comma, _gap, _before, _space) = (true, false, _space, false);
                    _at++;
                    continue;
                }

                if (c == '{' && Extended(_at) is { Kind: not '\0' } value)
                {
                    if (comma && kind == value.Kind)
                    {
                        Differs(value.Tells);
                        (_at, comma, _space) = (value.End, false, false);
                        continue;
                    }
                    // One within another is part of it.
                    if (_at >= ends)
                        (of, ends) = (value.Kind, value.End);
                }

                // In JSON a single quote is always in a string. A document written as a shell has it can have strings of them.
                if (c is '"' or '\'')
                {
                    if (c == '\'')
                        Differs();
                    var end = String(_at, out var closed);
                    var inside = _text[_at..end];
                    if (closed && IsKey(end))
                    {
                        Comma(ref comma);
                        // Rule 12 has a quote in a key's text escaped like any other.
                        Put(inside);
                        kind = '\0';
                    }
                    else
                    {
                        if (!closed || end - _start > Limit || inside.ContainsAny('\r', '\n'))
                            Differs();
                        Scalar(c == '"' ? 's' : 'q', ref kind, ref comma, c == '"' ? "\"{v}\"" : "'{s}'");
                    }
                    _at = end;
                    continue;
                }

                // A number, with its sign where it is one: a date a shell writes without quotes has two.
                if (char.IsAsciiDigit(c) || (c == '-' && _at + 1 < _text.Length && char.IsAsciiDigit(_text[_at + 1]) && !(_at > 0 && IsWord(_text[_at - 1]))))
                {
                    var digits = c == '-' ? _at + 1 : _at;
                    var end = digits;
                    while (end < _text.Length && char.IsAsciiDigit(_text[end])) end++;
                    var fraction = Fraction(_text, end);
                    if (fraction > end)
                    {
                        Differs(tells: false);
                        Scalar('n', ref kind, ref comma, "{n}");
                        _at = fraction;
                    }
                    else if (end < _text.Length && IsWord(_text[end]))
                    {
                        while (end < _text.Length && IsWord(_text[end])) end++;
                        Comma(ref comma);
                        Put(_text[_at..end]);
                        (kind, _at) = ('\0', end);
                    }
                    else
                    {
                        // Sixteen digits are an id to the patterns, which keep a sign in front of one.
                        var id = end - digits >= 16;
                        Scalar(!id ? 'n' : c == '-' ? 'j' : 'i', ref kind, ref comma, _text[(id ? _at : digits)..end].ToString());
                        _at = end;
                    }
                    continue;
                }

                if (char.IsLetter(c))
                {
                    var end = _at;
                    while (end < _text.Length && IsWord(_text[end])) end++;
                    var word = _text[_at..end];
                    if (word is "true" or "false") Scalar('b', ref kind, ref comma, "{b}");
                    else if (word is "null") Scalar('0', ref kind, ref comma, "null");
                    else
                    {
                        Comma(ref comma);
                        Put(word);
                        kind = '\0';
                    }
                    _at = end;
                    continue;
                }

                Comma(ref comma);
                Put(c);
                _at++;
                kind = _at == ends ? of : '\0';
            }
            if (comma)
                Comma(ref comma);
            Differs(at: _at);
        }

        /// <summary>
        /// The value in MongoDB's extended JSON that opens at a place, <c>{ "$oid" : ".." }</c> or <c>{ "$date" : { "$numberLong" : ".." } }</c>: a kind for each
        /// name, and where it ends; no kind where none does.
        /// </summary>
        private readonly Item Extended(int at)
        {
            int Behind(int i, ReadOnlySpan<char> text) { while (i < text.Length && char.IsWhiteSpace(text[i])) i++; return i; }
            var name = Behind(at + 1, _text);
            if (name + 1 >= _text.Length || _text[name] != '"' || _text[name + 1] != '$')
                return default;
            var colon = String(name, out var named);
            // Not an operator with a value: `{ "$gt" : 5 }`.
            var kind = _text[name..colon] switch
            {
                "\"$oid\"" => 'o', "\"$uuid\"" => 'u', "\"$date\"" => 'd', "\"$numberLong\"" => 'l', "\"$numberInt\"" => 'm', "\"$numberDouble\"" => 'f', "\"$numberDecimal\"" => 'c', _ => '\0'
            };
            colon = Behind(colon, _text);
            if (kind == '\0' || !named || colon >= _text.Length || _text[colon] != ':')
                return default;
            var held = Behind(colon + 1, _text);
            if (held >= _text.Length)
                return default;
            var (end, tells) = (held, false);
            if (_text[held] == '{')
            {
                (end, tells) = Extended(held) is { Kind: not '\0' } inner ? (inner.End, inner.Tells) : (held, false);
            }
            else if (_text[held] == '"')
            {
                end = String(held, out var closed);
                tells = !closed || end - _start > Limit || _text[held..end].ContainsAny('\r', '\n');
            }
            else
            {
                while (end < _text.Length && (IsWord(_text[end]) || _text[end] is '-' or '+' or '.')) end++;
            }
            var close = Behind(end, _text);
            return end > held && close < _text.Length && _text[close] == '}' ? new Item(kind, close + 1, 0, 0, tells) : default;
        }

        private bool _gap, _before;

        // The comma in front of what comes now, with the space that stood on either side of it.
        private void Comma(ref bool comma)
        {
            if (!comma)
                return;
            _space = _before;
            Put(',');
            (_space, comma) = (_gap, false);
        }

        private void Scalar(char now, ref char kind, ref bool comma, string marker)
        {
            if (comma && kind == now)
            {
                (comma, _space) = (false, false);
                return;
            }
            Comma(ref comma);
            PutMarker(marker);
            kind = now;
        }

        private readonly int String(int at, out bool closed)
        {
            var quote = _text[at];
            for (var i = at + 1; i < _text.Length;)
            {
                var next = _text[i..].IndexOfAny(quote, '\\');
                if (next < 0)
                    break;
                i += next;
                if (_text[i] == quote)
                {
                    closed = true;
                    return i + 1;
                }
                i += 2;
            }
            closed = false;
            return _text.Length;
        }

        private readonly bool IsKey(int end)
        {
            while (end < _text.Length && char.IsWhiteSpace(_text[end])) end++;
            return end < _text.Length && _text[end] == ':';
        }
    }
}
