using System.Text.RegularExpressions;
using Kronikol.Constants;
using Kronikol.Sql;

namespace Kronikol.Reports;

/// <summary>
/// Detects the one dead end a report cannot answer its way out of: a SQL statement captured with
/// placeholders and no parameter values. <c>WHERE id = @p0</c> tells a reader nothing about which order
/// was asked for, the values are not anywhere in the report, and no further query will find them — so
/// the only useful reply is "turn the capture on and run it again".
///
/// <para>The reply has to name <b>two</b> settings. <c>LogParameters</c> alone changes nothing: the
/// <c>-- Parameters:</c> block is appended only at <see cref="Sql.SqlTrackingVerbosityLevel.Raw"/> and the
/// default is <c>Detailed</c>. And the EF Core interceptor has no parameter capture at all while stamping
/// the same <c>SQL</c> category as Dapper, so the text says so rather than sending an EF Core user to a
/// property that does not exist.</para>
///
/// <para>For Spanner it names another (<see cref="MessageFor"/>): its package records the values by itself, and
/// <c>LogParameters</c> does nothing there. A statement that was sent without them says so, and has nothing to turn on.</para>
///
/// <para>Only a statement is asked. A Spanner commit's note lists the rows it writes, so a value in it can look like a placeholder
/// (<c>@ann</c>, <c>$100</c>), and a BigQuery call's is its body as it was sent, parameters and all.</para>
///
/// <para>The hint never appears on the console pointer or the CI annotation — those carry paths, counts,
/// stableIds and scenario names only (LLM_FRIENDLY_PLAN §3.3). Its homes are <c>Failures.md</c> and
/// <c>kronikol query failures</c>.</para>
/// </summary>
public static partial class ParameterCaptureHint
{
    /// <summary>What the report says when it finds an unparameterised statement. One sentence, two settings.</summary>
    public const string Message =
        "some SQL was captured with placeholders and no values (@p0, $1, :name, ?) — the arguments are not in this "
        + "report. Set both LogParameters = true and Verbosity = Raw on the tracker and re-run; the EF Core "
        + "interceptor captures no parameters at all, so its statements stay as they are.";

    /// <summary>What the report says of a Spanner statement: nothing has to be turned on for its values, only not turned off.</summary>
    private const string SpannerMessage =
        "some Spanner statements were captured with placeholders and no values (@p0, $1) — the arguments are not in this "
        + "report. Kronikol.Extensions.Spanner records them from 5.47.0 on, at Detailed and at Raw, unless MaxRequestRows is 0: "
        + "update it, or take the 0 out, and re-run.";

    /// <summary>What the report says of a call of this category that <see cref="Applies"/> is true of: what helps there.</summary>
    internal static string MessageFor(string? dependencyCategory) => IsSpanner(dependencyCategory) ? SpannerMessage : Message;

    /// <summary>
    /// The categories whose content is SQL-shaped. Deliberately a closed list: a <c>?</c> in a URI query
    /// string, a <c>:</c> in <c>host:8080</c>, an <c>@</c> in an email literal and a <c>$1</c> in shell-ish
    /// text would all trip a placeholder scan run over everything.
    /// </summary>
    private static readonly HashSet<string> SqlShaped = new(StringComparer.OrdinalIgnoreCase)
    {
        DependencyCategories.SQL, DependencyCategories.Database, DependencyCategories.PostgreSQL,
        DependencyCategories.SqlServer, DependencyCategories.MySQL, DependencyCategories.SQLite,
        DependencyCategories.Oracle, DependencyCategories.ClickHouse, DependencyCategories.Spanner,
        DependencyCategories.BigQuery
    };

    // @p0 / @orderId, $1, :name, and a bare ? used as a positional placeholder. `??` is excluded so a
    // C#-ish literal in a statement comment cannot trip it.
    private static readonly Regex Placeholder = new(
        @"(?<![\w@])@[A-Za-z_]\w*|(?<!\w)\$\d+|(?<![\w:]):[A-Za-z_]\w*|(?<![?\w])\?(?!\?)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Spanner's two dialects have the first two alone; its graph queries have labels that look like a third (-[:KNOWS]->).
    [GeneratedRegex(@"(?<![\w@])@[A-Za-z_]\w*|(?<!\w)\$\d+", RegexOptions.CultureInvariant)]
    private static partial Regex SpannerPlaceholder();

    /// <summary>Whether a Spanner statement names a parameter.</summary>
    internal static bool NamesASpannerParameter(string statement) => SpannerPlaceholder().IsMatch(statement);

    /// <summary>
    /// True when this captured statement names placeholders it never fills in. False for anything that is
    /// not SQL-shaped, anything carrying the captured-parameters block, and anything with its values inline.
    /// </summary>
    public static bool Applies(string? dependencyCategory, string? content) =>
        IsSqlShaped(dependencyCategory) && StatementIn(dependencyCategory, content) is { } statement && ContentLacksParameters(statement)
        && (!IsSpanner(dependencyCategory) || NamesASpannerParameter(statement));

    /// <summary>
    /// Whether this dependency category's content is SQL-shaped. Separate from
    /// <see cref="ContentLacksParameters"/> because <c>kronikol query</c> knows the category from its index
    /// but has to read the statement from disk, and the cheap half decides whether the expensive half runs.
    /// </summary>
    public static bool IsSqlShaped(string? dependencyCategory) =>
        dependencyCategory is not null && SqlShaped.Contains(dependencyCategory);

    private static bool IsSpanner(string? category) => string.Equals(category, DependencyCategories.Spanner, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The statement a call's note holds, or null where it holds none or has all that was sent. In most categories the note is the statement.
    /// </summary>
    private static string? StatementIn(string? category, string? content)
    {
        if (content is null)
            return null;
        if (IsSpanner(category))
            return NamesAndValues().IsMatch(content) ? null : content;
        return string.Equals(category, DependencyCategories.BigQuery, StringComparison.OrdinalIgnoreCase) && content.AsSpan().TrimStart() is ['{' or '[', ..] ? null : content;
    }

    /// <summary>
    /// A Spanner commit's or read's note: what it writes or reads by name on the first line and, from 5.47.0 on, the rows and the keys under it.
    /// A DML statement whose line breaks behind its table (<c>UPDATE Orders</c>, <c>SET ..</c>) is told from it by the second line.
    /// </summary>
    [GeneratedRegex(@"\A(?:Read table: |(?:(?:INSERT|UPDATE|UPSERT|REPLACE|DELETE) (?:`[^`]*`|[^\s;]+)|Unknown mutation)(?:; |\n(?:\{|key \(|keys |all keys)))", RegexOptions.CultureInvariant)]
    private static partial Regex NamesAndValues();

    /// <summary>Whether a captured statement names placeholders and never says what they were.</summary>
    public static bool ContentLacksParameters(string? content)
    {
        if (content is null || content.Length == 0)
            return false;
        if (content.Contains(SqlRowFormatter.ParametersMarker, StringComparison.Ordinal))
            return false;

        return Placeholder.IsMatch(content);
    }
}
