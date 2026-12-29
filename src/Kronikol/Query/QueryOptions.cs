using System.Globalization;

namespace Kronikol.Query;

/// <summary>
/// The flags every <c>kronikol query</c> command shares, plus the positional arguments each one reads for
/// itself. Parsed once so that <c>--max-bytes</c>, <c>--offset</c> and <c>--out</c> mean the same thing
/// everywhere — a budget an agent has to re-learn per command is a budget it will get wrong.
/// </summary>
internal sealed class QueryOptions
{
    public string? File { get; private set; }
    public List<string> Positional { get; } = [];

    public int MaxBytes { get; private set; } = DefaultMaxBytes;
    public int Offset { get; private set; }
    public int Limit { get; private set; } = int.MaxValue;
    public bool Count { get; private set; }

    /// <summary>
    /// One JSON envelope instead of text, on the listing verbs. Not the default and not what an agent
    /// reading a terminal wants: the same answer costs roughly twice the tokens. It is for scripts, and
    /// for the MCP wrapper that has to hand structure to a caller that never sees the terminal.
    /// </summary>
    public bool Json { get; private set; }

    public string? Out { get; private set; }

    public string? Result { get; private set; }
    public string? Feature { get; private set; }
    /// <summary><c>--tag</c>, or <c>--label</c>, its name before 5.0.0 (plans/TAGS_PLAN.md Q2).</summary>
    public string? Tag { get; private set; }
    public string? Service { get; private set; }
    public string? Status { get; private set; }

    /// <summary><c>--kind</c>: the parties of one kind (#190).</summary>
    public string? Kind { get; private set; }

    /// <summary><c>--phase</c>: the calls made in one phase of a test, <c>setup</c>, <c>action</c> or <c>unknown</c> (#192).</summary>
    public string? Phase { get; private set; }
    public string? Method { get; private set; }
    public string? Grep { get; private set; }
    public string? Step { get; private set; }

    /// <summary>
    /// Narrows to a step path that arrived as part of the positional address rather than through
    /// <c>--step</c>. A null does nothing, so a caller can hand over whatever the address resolver gave
    /// it; an explicit <c>--step</c> wins, because a caller that passed both said the narrower thing
    /// twice and the flag is the one they can see.
    /// </summary>
    internal void ScopeToStep(string? stepPath) => Step ??= stepPath;
    public string? Sort { get; private set; }
    public string? Path { get; private set; }
    public string? In { get; private set; }
    public double? SlowerThan { get; private set; }
    public (int From, int To)? LineRange { get; private set; }

    /// <summary>Repeatable body-content predicates; they compose as AND.</summary>
    public List<string> Where { get; } = [];
    public string? GroupBy { get; private set; }
    public string? Tolerance { get; private set; }

    /// <summary>The call a cross-run <c>diff --body s3/i47</c> names, resolved in the old report (distinct from the bare <c>--body</c> bool). Only <c>diff</c> gives the flag a value.</summary>
    public string? BodyAddress { get; private set; }

    public bool Failed { get; private set; }
    public bool ErrorsOnly { get; private set; }
    public bool Headers { get; private set; }
    public bool Body { get; private set; }
    public bool Keys { get; private set; }
    public bool Values { get; private set; }
    public bool Group { get; private set; }
    public bool Stats { get; private set; }
    public bool Request { get; private set; }
    public bool Both { get; private set; }
    public bool Number { get; private set; }

    /// <summary>
    /// <c>diff --baseline</c>: the report named on the command line is the CURRENT run and the one to
    /// compare against is found by convention. Diff-only - it is not in <see cref="RerunPrefix"/>
    /// because <c>diff</c> does not page.
    /// </summary>
    public bool Baseline { get; private set; }

    /// <summary>
    /// <c>diff --baseline-run ID</c>: the report named on the command line is the CURRENT run and the one to
    /// compare against is a run kept under its <c>runs/</c>, named as <see cref="Run"/> names one. Diff-only,
    /// like <see cref="Baseline"/>.
    /// </summary>
    public string? BaselineRun { get; private set; }

    /// <summary><c>history --history FILE</c>: the ledger, instead of the one resolved from the environment or the report's repository.</summary>
    public string? HistoryPath { get; private set; }

    /// <summary><c>history --flaky</c>.</summary>
    public bool Flaky { get; private set; }

    /// <summary><c>history --new</c>.</summary>
    public bool New { get; private set; }

    /// <summary><c>history --failing</c>.</summary>
    public bool Failing { get; private set; }

    /// <summary><c>history --regressed</c>.</summary>
    public bool Regressed { get; private set; }

    /// <summary><c>history --changed</c>.</summary>
    public bool Changed { get; private set; }

    /// <summary><c>history --branch NAME</c>: the stream to read against.</summary>
    public string? Branch { get; private set; }

    /// <summary><c>history --compare-branch NAME</c>: a second stream to read against.</summary>
    public string? CompareBranch { get; private set; }

    /// <summary><c>history --min-runs N</c>: the recorded runs the flaky and duration verdicts need; null for the analyzer's default.</summary>
    public int? MinRuns { get; private set; }

    /// <summary>How far back a set of calls the scenario held counts as a known state (history only); null leaves the report's bar.</summary>
    public int? AlternatingRuns { get; private set; }

    /// <summary>On history: how many runs a changed call count must hold before it is behaviour (the report's HistoryCountRuns).</summary>
    public int? CountRuns { get; private set; }

    /// <summary>On history, with a scenario: print the scenario's distinct calls as the templater wrote them.</summary>
    public bool Calls { get; private set; }

    /// <summary>On history: the pace at or above which a run is degraded (the report's HistoryDegradedBy); null takes the analyzer's default.</summary>
    public double? DegradedBy { get; private set; }

    /// <summary><c>history --suite NAME</c>: the suite, when the report does not carry one.</summary>
    public string? SuiteOverride { get; private set; }

    /// <summary><c>history --window N</c>: how many runs back the run is read against; null for the library's default.</summary>
    public int? Window { get; private set; }

    /// <summary>The window the history verb reads: <c>--window</c>, or the library's default - the report option <c>HistoryWindow</c>'s.</summary>
    public int HistoryWindowOrDefault => Window ?? 50;

    /// <summary>
    /// How many of a suite's newest runs a read of the ledger keeps: the run read and the window before it, so the
    /// analysis finds every run it compares in what was read (until #192 R1 the window alone, and the run one past it
    /// was looked for in the whole ledger, read again); every run when <c>--run</c> names one.
    /// </summary>
    public int HistoryReadWindow => Run is null ? HistoryWindowOrDefault + 1 : 0;

    /// <summary>
    /// <c>--run ID</c>: the run to read instead of the newest - a run id, a substring only one id has,
    /// <c>last-failed</c> or <c>previous</c>. On every verb it opens a run retained under
    /// <c>&lt;reports&gt;/runs/</c>; on <c>history</c> a run that is not retained is read from the ledger,
    /// and needs no report at all.
    /// </summary>
    public string? Run { get; private set; }

    /// <summary>Set once <see cref="Run"/> has been resolved to a retained report: the report in hand IS the run asked for, and <c>history</c> does not look for it again in the ledger.</summary>
    public bool RunIsResolved { get; internal set; }

    /// <summary>
    /// Replaces an alias or a partial id with what it resolved to, so that a <c>next:</c> pointer resumes the
    /// SAME run: <c>last-failed</c> names a different run the moment another failure is recorded.
    /// </summary>
    internal void RunResolvedTo(string name) => Run = name;

    /// <summary><c>history --sid ID</c>: one scenario by its stable id - the only address a reading with no report has.</summary>
    public string? Sid { get; private set; }

    /// <summary>
    /// The flags actually written on the command line, as their argv tokens. A value alone cannot answer
    /// this: <c>--limit</c> defaults to <see cref="int.MaxValue"/> and <c>--failed</c> to false, so a verb
    /// asking "was this given?" would get "no" from a flag that was given its own default. Per-verb
    /// legality is decided from this set, before any verb runs.
    /// </summary>
    public HashSet<string> Given { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Every flag the switch below has a case for. Kept beside it rather than derived from it, and held to
    /// it by <c>Every_flag_the_table_names_parses_as_a_flag</c> — a name here that reaches no case is a
    /// name the command line does not have.
    /// <para>
    /// Drift in the other direction is safe by construction: a flag added to the parser and not to a
    /// verb's list is refused on every verb, which is loud, rather than accepted and ignored, which is the
    /// silence this whole mechanism exists to remove.
    /// </para>
    /// </summary>
    public static readonly string[] KnownFlags =
    [
        "--max-bytes", "--offset", "--limit", "--slower-than", "--lines", "--out", "--result", "--feature",
        "--tag", "--label", "--service", "--status", "--method", "--grep", "--step", "--sort", "--path", "--in",
        "--where", "--group-by", "--tolerance", "--count", "--json", "--failed", "--errors-only",
        "--headers", "--body", "--keys", "--values", "--group", "--stats", "--request", "--both",
        "--number", "--baseline", "--baseline-run", "--describe", "--history", "--flaky", "--new", "--failing", "--regressed",
        "--changed", "--branch", "--compare-branch", "--min-runs", "--alternating-runs", "--count-runs", "--degraded-by", "--calls", "--suite",
        "--run", "--sid", "--window", "--kind", "--phase"
    ];

    /// <summary>
    /// <c>--describe</c>. Answered by <c>QueryCommand.Run</c> before any report is resolved, so this is
    /// never read there; the case exists so the flag is a flag the parser knows, which is what the
    /// reference documents and the drift guard checks.
    /// </summary>
    public bool Describe { get; set; }

    /// <summary>
    /// Null when a flag was malformed; the message has already been written to <paramref name="error"/>.
    /// <paramref name="verb"/> is the verb the arguments are for, which decides one thing here: only
    /// <c>diff</c> gives <c>--body</c> a value.
    /// </summary>
    public static QueryOptions? Parse(IReadOnlyList<string> args, TextWriter error, string? verb = null)
    {
        var options = new QueryOptions();

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            string? Next(string flag)
            {
                if (++i < args.Count)
                    return args[i];
                QueryCommand.Refuse(error, RefusalKinds.Usage, "Missing value for " + flag);
                return null;
            }

            switch (arg)
            {
                case "--max-bytes":
                    if (Next(arg) is not { } maxBytes) return null;
                    if (!int.TryParse(maxBytes, out var parsedMax) || parsedMax < 0)
                    {
                        QueryCommand.Refuse(error, RefusalKinds.Usage, "--max-bytes takes a non-negative number of bytes (0 removes the budget).");
                        return null;
                    }
                    options.MaxBytes = parsedMax;
                    break;

                case "--offset":
                    if (Next(arg) is not { } offset) return null;
                    if (!int.TryParse(offset, out var parsedOffset) || parsedOffset < 0)
                    {
                        QueryCommand.Refuse(error, RefusalKinds.Usage, "--offset takes a non-negative row number.");
                        return null;
                    }
                    options.Offset = parsedOffset;
                    break;

                case "--limit":
                    if (Next(arg) is not { } limit) return null;
                    if (!int.TryParse(limit, out var parsedLimit) || parsedLimit <= 0)
                    {
                        QueryCommand.Refuse(error, RefusalKinds.Usage, "--limit takes a positive row count.");
                        return null;
                    }
                    options.Limit = parsedLimit;
                    break;

                case "--slower-than":
                    if (Next(arg) is not { } slower) return null;
                    // Seconds with a decimal point on every machine. Without NumberStyles.Float a separator counted as
                    // thousands: "1.5" read as 15 under a comma-decimal culture until 4.7.3, and "1,5" as 15 under the rest.
                    if (!double.TryParse(slower.TrimEnd('s'), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedSlower))
                    {
                        QueryCommand.Refuse(error, RefusalKinds.Usage, "--slower-than takes a number of seconds.");
                        return null;
                    }
                    options.SlowerThan = parsedSlower;
                    break;

                case "--lines":
                    if (Next(arg) is not { } lines) return null;
                    var range = lines.Split('-', 2);
                    if (range.Length != 2 || !int.TryParse(range[0], out var from) || !int.TryParse(range[1], out var to))
                    {
                        QueryCommand.Refuse(error, RefusalKinds.Usage, "--lines takes a range like 20-60.");
                        return null;
                    }
                    options.LineRange = (from, to);
                    break;

                case "--out": if (Next(arg) is not { } output) return null; options.Out = output; break;
                case "--result": if (Next(arg) is not { } result) return null; options.Result = result; break;
                case "--feature": if (Next(arg) is not { } feature) return null; options.Feature = feature; break;
                case "--tag":
                case "--label": if (Next(arg) is not { } tag) return null; options.Tag = tag; break;
                case "--service": if (Next(arg) is not { } service) return null; options.Service = service; break;
                case "--status": if (Next(arg) is not { } status) return null; options.Status = status; break;
                case "--kind": if (Next(arg) is not { } kind) return null; options.Kind = kind; break;
                case "--phase": if (Next(arg) is not { } phase) return null; options.Phase = phase; break;
                case "--method": if (Next(arg) is not { } method) return null; options.Method = method; break;
                case "--grep": if (Next(arg) is not { } grep) return null; options.Grep = grep; break;
                case "--step": if (Next(arg) is not { } step) return null; options.Step = step; break;
                // Lower-cased here, not at the point of use: both are validated case-insensitively and
                // then consumed by ordinal switches and Contains calls, so an accepted `--sort DURATION`
                // or `--in BODIES` would sort by the default and search nothing - the same silence the
                // validation exists to remove, one capital letter further from being noticed.
                case "--sort": if (Next(arg) is not { } sort) return null; options.Sort = sort.ToLowerInvariant(); break;
                case "--path": if (Next(arg) is not { } path) return null; options.Path = path; break;
                case "--in": if (Next(arg) is not { } inTargets) return null; options.In = inTargets.ToLowerInvariant(); break;
                case "--where": if (Next(arg) is not { } where) return null; options.Where.Add(where); break;
                case "--group-by": if (Next(arg) is not { } groupBy) return null; options.GroupBy = groupBy; break;
                case "--tolerance": if (Next(arg) is not { } tolerance) return null; options.Tolerance = tolerance; break;

                case "--count": options.Count = true; break;
                case "--json": options.Json = true; break;
                case "--describe": options.Describe = true; break;
                case "--failed": options.Failed = true; break;
                case "--errors-only": options.ErrorsOnly = true; break;
                case "--headers": options.Headers = true; break;
                case "--body":
                    // Bare `--body` prints the payload; `--body s3/i47` (cross-run diff) names one.
                    // Disambiguated by lookahead so one flag never silently swallows a positional.
                    //
                    // A value that is NOT an address used to fall through to bare `--body`, leaving the
                    // token unconsumed in the positionals where nothing read it: `diff <old> <new> --body
                    // s0/1` printed a full unfiltered run diff at exit 0 and never mentioned the request
                    // it had been asked about. That is the silence the per-verb flag validator exists to
                    // remove, arriving through a flag's VALUE instead of through its name.
                    //
                    // The value is diff's alone. Without the verb, `http r.json --body s0/i0` gave the address to
                    // a value nothing on http reads and answered "Which interaction?", and `http r.json s0/i0
                    // --body s0/i1` printed the call without the body asked for.
                    if (verb is "diff" && i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        var given = args[++i];
                        var parsed = Address.TryParse(given, out var bodyAddress);
                        if (parsed && bodyAddress.Kind == AddressKind.Body)
                        {
                            // Offered by this very message until 4.6.1, and refused by the only reader of the value.
                            QueryCommand.Refuse(error, RefusalKinds.Usage, $"--body {given}: a body hash names bytes, not a call, so it cannot be followed into another run.");
                            error.WriteLine($"Two bodies are compared in one report: kronikol query diff <report> {given} b:<other>.");
                            return null;
                        }

                        if (!parsed || bodyAddress.Kind != AddressKind.Interaction)
                        {
                            QueryCommand.Refuse(error, RefusalKinds.Usage, $"--body {given}: not a call address.");
                            error.WriteLine("Give it the call to compare across the two runs, like s3/i47: an address the old report lists.");
                            return null;
                        }

                        options.BodyAddress = given;
                    }
                    else
                    {
                        options.Body = true;
                    }

                    break;
                case "--keys": options.Keys = true; break;
                case "--values": options.Values = true; break;
                case "--group": options.Group = true; break;
                case "--stats": options.Stats = true; break;
                case "--request": options.Request = true; break;
                case "--both": options.Both = true; break;
                case "--number": options.Number = true; break;
                case "--baseline": options.Baseline = true; break;
                case "--baseline-run": if (Next(arg) is not { } baselineRun) return null; options.BaselineRun = baselineRun; break;
                case "--history": if (Next(arg) is not { } history) return null; options.HistoryPath = history; break;
                case "--branch": if (Next(arg) is not { } branch) return null; options.Branch = branch; break;
                case "--compare-branch": if (Next(arg) is not { } compareBranch) return null; options.CompareBranch = compareBranch; break;
                case "--min-runs":
                    if (Next(arg) is not { } minRuns) return null;
                    if (!int.TryParse(minRuns, out var parsedMinRuns) || parsedMinRuns <= 0)
                    {
                        QueryCommand.Refuse(error, RefusalKinds.Usage, "--min-runs takes a positive number of runs: the bar the flaky and duration verdicts need, the report's HistoryMinRuns (default 5).");
                        return null;
                    }
                    options.MinRuns = parsedMinRuns;
                    break;
                case "--alternating-runs":
                    if (Next(arg) is not { } alternating) return null;
                    if (!int.TryParse(alternating, out var parsedAlternating) || parsedAlternating <= 0)
                    {
                        QueryCommand.Refuse(error, RefusalKinds.Usage, "--alternating-runs takes a positive number of runs: how far back a set of calls the scenario held counts as a known state, the report's HistoryAlternatingRuns (default 10).");
                        return null;
                    }
                    options.AlternatingRuns = parsedAlternating;
                    break;
                case "--count-runs":
                    if (Next(arg) is not { } countRuns) return null;
                    if (!int.TryParse(countRuns, out var parsedCountRuns) || parsedCountRuns <= 0)
                    {
                        QueryCommand.Refuse(error, RefusalKinds.Usage, "--count-runs takes a positive number of runs: how many runs a changed call count must hold before it is behaviour, the report's HistoryCountRuns (default 2).");
                        return null;
                    }
                    options.CountRuns = parsedCountRuns;
                    break;
                case "--calls": options.Calls = true; break;
                case "--degraded-by":
                    if (Next(arg) is not { } degradedBy) return null;
                    if (!double.TryParse(degradedBy, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedDegradedBy) || parsedDegradedBy < 0)
                    {
                        QueryCommand.Refuse(error, RefusalKinds.Usage, "--degraded-by takes a factor: a run whose passing scenarios took this many times their usual is degraded, the report's HistoryDegradedBy (default 2.0; 0 switches it off).");
                        return null;
                    }
                    options.DegradedBy = parsedDegradedBy;
                    break;
                case "--suite": if (Next(arg) is not { } suiteName) return null; options.SuiteOverride = suiteName; break;
                case "--run": if (Next(arg) is not { } runName) return null; options.Run = runName; break;
                case "--sid":
                    if (Next(arg) is not { } sid) return null;
                    // The flag takes the id; the address form is accepted because it is what every listing prints.
                    options.Sid = sid.StartsWith("sid:", StringComparison.OrdinalIgnoreCase) ? sid[4..] : sid;
                    break;
                case "--window":
                    if (Next(arg) is not { } window) return null;
                    if (!int.TryParse(window, out var parsedWindow) || parsedWindow <= 0)
                    {
                        QueryCommand.Refuse(error, RefusalKinds.Usage, "--window takes a positive number of runs: how far back the run is read against, the report's HistoryWindow (default 50).");
                        return null;
                    }
                    options.Window = parsedWindow;
                    break;
                case "--flaky": options.Flaky = true; break;
                case "--new": options.New = true; break;
                case "--failing": options.Failing = true; break;
                case "--regressed": options.Regressed = true; break;
                case "--changed": options.Changed = true; break;

                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        QueryCommand.Refuse(error, RefusalKinds.Usage, "Unknown option: " + arg);
                        return null;
                    }

                    if (options.File is null)
                        options.File = arg;
                    else
                        options.Positional.Add(arg);
                    break;
            }

            // After the switch, so the token recorded is the flag and not the value it swallowed. An
            // unknown flag never reaches here - it has already returned.
            if (arg.StartsWith("--", StringComparison.Ordinal))
                options.Given.Add(arg);
        }

        return options;
    }

    /// <summary>The default byte budget, and the value <see cref="RerunArgs"/> leaves unsaid.</summary>
    internal const int DefaultMaxBytes = 6000;

    /// <summary>
    /// The page size a verb will actually use: <see cref="Limit"/> capped at that verb's ceiling, and a
    /// note when the cap bit.
    /// </summary>
    /// <remarks>
    /// Every verb caps its page, and the cap used to be silent: <c>failures --limit 50</c> showed 25 rows
    /// and said nothing, so a consumer advancing by the 50 it asked for stepped over rows 25 to 49. That
    /// is the same silent skip the pager exists to remove, arriving through the flag rather than through
    /// the footer. The footer's own offset was always right; what was missing was any sign that the page
    /// was not the size that had been requested.
    /// </remarks>
    public int PageSize(int ceiling, QueryWriter writer, string noun)
    {
        if (Limit <= ceiling)
            return Limit;

        // Only when the caller actually asked for more. `Limit` defaults to int.MaxValue, which is above
        // every ceiling in the tool, so keying on the value alone would put this note on every page of
        // every answer - and a caveat that is always true is one a reader stops reading.
        if (Given.Contains("--limit"))
            writer.Note($"! --limit {Limit} is above this verb's ceiling of {ceiling} {noun} a page — showing {ceiling}; follow `next:` for the rest");

        return ceiling;
    }

    /// <summary>
    /// The flags that must be repeated for a paged re-run to mean the same thing, as argv tokens —
    /// unquoted, one element per argument. The tokens are the contract and the rendered string is a
    /// view of them: a value with a space in it (a service genuinely called <c>Dessert Provider</c>)
    /// cannot survive being flattened into one string, because whatever quoting the footer picks, a
    /// consumer that splits on whitespace gets a flag and a stray positional.
    /// </summary>
    public List<string> RerunArgs()
    {
        var parts = new List<string>();

        void Flag(string name, string? value = null)
        {
            parts.Add(name);
            if (value is not null)
                parts.Add(value);
        }

        if (Service is not null) Flag("--service", Service);
        if (Status is not null) Flag("--status", Status);
        if (Kind is not null) Flag("--kind", Kind);
        if (Phase is not null) Flag("--phase", Phase);
        if (Method is not null) Flag("--method", Method);
        if (Grep is not null) Flag("--grep", Grep);
        if (Result is not null) Flag("--result", Result);
        if (Feature is not null) Flag("--feature", Feature);
        if (Tag is not null) Flag("--tag", Tag);
        if (Failed) Flag("--failed");
        if (Group) Flag("--group");
        foreach (var where in Where) Flag("--where", where);
        if (GroupBy is not null) Flag("--group-by", GroupBy);
        if (Request) Flag("--request");
        if (Both) Flag("--both");
        if (Number) Flag("--number");
        if (Tolerance is not null) Flag("--tolerance", Tolerance);
        // Order and corpus, not just filters: an offset means nothing without the ordering it was counted
        // against, and a grep offset means nothing without the targets it was counted over.
        if (Sort is not null) Flag("--sort", Sort);
        if (In is not null) Flag("--in", In);
        if (Values) Flag("--values");
        if (Step is not null) Flag("--step", Step);
        if (SlowerThan is not null) Flag("--slower-than", SlowerThan.Value.ToString(CultureInfo.InvariantCulture));
        // The history verb's corpus: which ledger, which stream, which verdicts - a page resumed against
        // a different ledger or stream is a different listing.
        if (HistoryPath is not null) Flag("--history", HistoryPath);
        if (SuiteOverride is not null) Flag("--suite", SuiteOverride);
        // Which run, which scenario of it, and how far back: each changes the rows a page is counted over.
        if (Run is not null) Flag("--run", Run);
        if (Sid is not null) Flag("--sid", Sid);
        if (Window is not null) Flag("--window", Window.Value.ToString(CultureInfo.InvariantCulture));
        if (Branch is not null) Flag("--branch", Branch);
        if (CompareBranch is not null) Flag("--compare-branch", CompareBranch);
        if (MinRuns is not null) Flag("--min-runs", MinRuns.Value.ToString(CultureInfo.InvariantCulture));
        if (AlternatingRuns is not null) Flag("--alternating-runs", AlternatingRuns.Value.ToString(CultureInfo.InvariantCulture));
        if (CountRuns is not null) Flag("--count-runs", CountRuns.Value.ToString(CultureInfo.InvariantCulture));
        if (DegradedBy is not null) Flag("--degraded-by", DegradedBy.Value.ToString(CultureInfo.InvariantCulture));
        if (Calls) Flag("--calls");
        if (Flaky) Flag("--flaky");
        if (New) Flag("--new");
        if (Failing) Flag("--failing");
        if (Regressed) Flag("--regressed");
        if (Changed) Flag("--changed");
        // Format last, so a text footer's flag order is untouched: this only ever fires when --json was
        // given, and then the whole point of `next` is that it can be appended verbatim to the same call.
        if (Json) Flag("--json");
        // The budget is part of the corpus, not of the presentation: page two counted against a different
        // one holds a different number of rows than page one did, so a pointer that drops it resumes a
        // walk other than the one it came from. Said only when it differs from the default, so the common
        // footer is unchanged.
        if (MaxBytes != DefaultMaxBytes) Flag("--max-bytes", MaxBytes.ToString(CultureInfo.InvariantCulture));
        return parts;
    }

    /// <summary>
    /// <see cref="RerunArgs"/> rendered for a terminal — quoted only where a token would not survive
    /// being pasted back into a shell — with the single trailing space a footer appends its offset to.
    /// </summary>
    public string RerunPrefix()
    {
        var args = RerunArgs();
        return args.Count == 0 ? "" : Shell(args) + " ";
    }

    /// <summary>Argv tokens as one pasteable command line.</summary>
    public static string Shell(IReadOnlyList<string> args) =>
        string.Join(" ", args.Select(Quote));

    internal static string Quote(string arg) =>
        // a space or a quote ends a token, and a command ends or goes elsewhere at one of the others: --suite R&D.Tests, --where $.a>5
        arg.Length > 0 && !arg.AsSpan().ContainsAny(" \t\"'&|;<>()")
            ? arg
            : "\"" + arg.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
