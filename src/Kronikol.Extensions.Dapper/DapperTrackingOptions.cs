using Kronikol.Constants;
namespace Kronikol;

/// <summary>
/// Configuration options for Dapper test tracking.
/// </summary>
public record DapperTrackingOptions
{
    public string ServiceName { get; set; } = "Database";

    /// <summary>The participant name for the calling service in diagrams.</summary>
    public string CallerName { get; set; } = TrackingDefaults.CallerName;

    /// <summary>Use <see cref="CallerName"/> instead.</summary>
    [Obsolete("Use CallerName instead. CallingServiceName will be removed in a future version.")]
    public string CallingServiceName { get => CallerName; set => CallerName = value; }

    public DapperTrackingVerbosity Verbosity { get; set; } = DapperTrackingVerbosity.Detailed;
    public Func<(string Name, string Id)?>? CurrentTestInfoFetcher { get; set; }

    /// <summary>
    /// Whether a statement's parameters stand under it, on a line of their own: <c>-- Parameters: id=7, name=null</c>. It takes effect
    /// at Raw verbosity alone, the base one or a phase's: at Detailed, the default, a statement shows its placeholders and nothing of
    /// what they stood for. Default: <c>false</c>.
    /// </summary>
    public bool LogParameters { get; set; }

    public bool LogSqlText { get; set; } = true;
    public HashSet<DapperOperation> ExcludedOperations { get; set; } = [];
    /// <summary>
    /// Has no effect: nothing in this package reads it. The HTTP handler's option of the same name drives its
    /// implicit start of the action phase, a step this tracker does not have. Its removal is an open question for
    /// v6 (plans/V6_PLAN.md).
    /// </summary>
    public Func<string?>? CurrentStepTypeFetcher { get; set; }
    public DapperTrackingVerbosity? SetupVerbosity { get; set; }
    public DapperTrackingVerbosity? ActionVerbosity { get; set; }
    public bool TrackDuringSetup { get; set; } = true;
    public bool TrackDuringAction { get; set; } = true;
    public Microsoft.AspNetCore.Http.IHttpContextAccessor? HttpContextAccessor { get; set; }

    /// <summary>
    /// Whether to include response content in diagrams. Default: true.
    /// When false, a query's or a scalar's response arrow has no note, and a command that changed rows still says how
    /// many, except at Summarised verbosity.
    /// </summary>
    public bool LogResponseContent { get; set; } = true;

    /// <summary>
    /// Maximum number of rows to include in response content. Default: 10.
    /// </summary>
    public int MaxResponseRows { get; set; } = 10;

    /// <summary>
    /// Maximum display length for individual cell values. Default: 500.
    /// </summary>
    public int MaxValueDisplayLength { get; set; } = 500;

    /// <summary>
    /// Level of detail for response content in diagram arrows.
    /// Default: <c>null</c> — the detail follows the effective verbosity: actual row data
    /// (FullRows) at Raw/Detailed, a count+columns summary at Summarised.
    /// Set explicitly to pin a level regardless of verbosity.
    /// </summary>
    public Sql.SqlResponseDetail? ResponseDetail { get; set; }
}