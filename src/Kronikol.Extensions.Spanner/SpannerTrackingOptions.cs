using Kronikol.Constants;
namespace Kronikol.Extensions.Spanner;

/// <summary>
/// Configuration options for Google Cloud Spanner test tracking.
/// </summary>
public record SpannerTrackingOptions
{
    public string ServiceName { get; set; } = "Spanner";

    /// <summary>The participant name for the calling service in diagrams.</summary>
    public string CallerName { get; set; } = TrackingDefaults.CallerName;

    /// <summary>Use <see cref="CallerName"/> instead.</summary>
    [Obsolete("Use CallerName instead. CallingServiceName will be removed in a future version.")]
    public string CallingServiceName { get => CallerName; set => CallerName = value; }

    public SpannerTrackingVerbosity Verbosity { get; set; } = SpannerTrackingVerbosity.Detailed;
    public Func<(string Name, string Id)>? CurrentTestInfoFetcher { get; set; }
    /// <summary>
    /// Has no effect: nothing in this package reads it. The HTTP handler's option of the same name drives its
    /// implicit start of the action phase, a step this tracker does not have. Its removal is an open question for
    /// v6 (plans/V6_PLAN.md).
    /// </summary>
    public Func<string?>? CurrentStepTypeFetcher { get; set; }
    /// <summary>
    /// Whether a statement's SQL text is a request's content at Detailed verbosity, through the ADO.NET command, the gRPC
    /// interceptor and the server observer alike. Raw verbosity always shows it, and Summarised never does. Default true.
    /// With it off nothing that a call carried is shown at Detailed: a statement's parameters go with it, and a commit and a
    /// read name their tables and leave out the rows, the columns and the keys.
    /// </summary>
    public bool LogSqlText { get; set; } = true;

    /// <summary>
    /// The most that a request's note lists of what the call carried, at Detailed and at Raw verbosity: the rows a commit
    /// writes and the keys it deletes, counted over the whole commit, since a client sends one mutation a row; the keys of a
    /// read; and the statements of a batch whose parameters are shown. The last line says how many more there were. The
    /// parameters of one statement are listed up to 10,000 characters. Default: 10. Set to 0 to leave out every value: a
    /// statement then keeps its placeholders, and a commit and a read the names of their tables. Negative values are treated
    /// as 0.
    /// </summary>
    public int MaxRequestRows { get; set; } = 10;

    [Obsolete("A statement's parameters are recorded with it, unless MaxRequestRows is 0. This property is no longer used.")]
    public bool LogParameters { get; set; }
    public HashSet<SpannerOperation> ExcludedOperations { get; set; } = [];
    public SpannerTrackingVerbosity? SetupVerbosity { get; set; }
    public SpannerTrackingVerbosity? ActionVerbosity { get; set; }
    public bool TrackDuringSetup { get; set; } = true;
    public bool TrackDuringAction { get; set; } = true;

    /// <summary>
    /// Whether to include response content in diagrams. Default: true.
    /// When true, response arrows show payload data (row counts, column names, etc.) at all verbosity levels.
    /// When false, through the ADO.NET command a query's or a scalar's response arrow has no note, and a command that
    /// changed rows still says how many, except at Summarised verbosity; through the gRPC interceptor no response has a
    /// note, at any verbosity; and a call that fails keeps status Error, with its message except at Summarised verbosity.
    /// </summary>
    public bool LogResponseContent { get; set; } = true;

    /// <summary>
    /// Maximum number of rows to include in response content.
    /// Default: 10. Set to 0 for row count only (overrides ResponseDetail for row data).
    /// Negative values are treated as 0.
    /// </summary>
    public int MaxResponseRows { get; set; } = 10;

    /// <summary>
    /// Level of detail for response content in diagram arrows.
    /// Default: <c>null</c> — the detail follows the effective verbosity: actual row data
    /// (FullRows) at Raw/Detailed, a count+columns summary at Summarised.
    /// Set explicitly to pin a level regardless of verbosity.
    /// </summary>
    public SpannerResponseDetail? ResponseDetail { get; set; }

    /// <summary>
    /// Resolves the scenario from the test-tracking request headers when a statement runs inside a host's request
    /// pipeline (a host <c>WebApplicationFactory</c> starts, or any other host in the test process). Pass the host's own
    /// (<c>sp.GetService&lt;IHttpContextAccessor&gt;()</c>): ASP.NET Core fills an accessor only in a host that registers
    /// one (<c>AddHttpContextAccessor</c>, which <c>TrackDependenciesForDiagrams</c> calls).
    /// <see cref="SpannerServiceCollectionExtensions.AddSpannerTestTracking"/> uses the container's when this is null, and
    /// an accessor passed to a constructor, or to the <c>WithTestTracking</c> overload that takes one, takes precedence.
    /// </summary>
    public Microsoft.AspNetCore.Http.IHttpContextAccessor? HttpContextAccessor { get; set; }

    /// <summary>The effective response detail, applying any phase verbosity overrides in effect.</summary>
    internal SpannerResponseDetail ResolveResponseDetail() =>
        ResolveResponseDetail(Tracking.PhaseConfiguration.GetEffectiveVerbosity(Verbosity, SetupVerbosity, ActionVerbosity));

    /// <summary>The response detail of a note drawn at <paramref name="verbosity"/>.</summary>
    internal SpannerResponseDetail ResolveResponseDetail(SpannerTrackingVerbosity verbosity) =>
        ResponseDetail ?? (verbosity == SpannerTrackingVerbosity.Summarised
            ? SpannerResponseDetail.RowCountAndColumns
            : SpannerResponseDetail.FullRows);

    /// <summary>
    /// The detail a call's rows are kept at: the most that any verbosity its notes may be drawn at
    /// (<see cref="Tracking.PhaseConfiguration.DrawnAt{T}"/>) resolves to, so each note is made at its own from one read.
    /// </summary>
    internal SpannerResponseDetail ResolveKeptResponseDetail() =>
        Tracking.PhaseConfiguration.DrawnAt(Verbosity, SetupVerbosity, ActionVerbosity)
            .Max(verbosity => ResolveResponseDetail(verbosity));
}