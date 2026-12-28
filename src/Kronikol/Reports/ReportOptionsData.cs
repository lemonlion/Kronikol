using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Kronikol.ComponentDiagram;

namespace Kronikol.Reports;

/// <summary>
/// A run's report options as data (plans/MERGE_AS_ONE_RUN_PLAN.md R2): the ones that say what its pages look like and which files stand beside
/// them, each under its own name in camelCase and only where it is not at its default. A mergeable file carries them as <c>reportOptions</c>, a
/// merge draws with the ones its reports agree on, and <c>--report-options</c> reads a file of the same shape.
/// </summary>
/// <remarks>
/// An option is carried when a page or a file a merge writes reads it and JSON can hold it. A fact has every other option in a list that says why it
/// is not, so a new one is in one of them or the fact fails. Held as text, option by option: comparing two reports, reading a name a later version
/// added and passing one on are then the same for every type.
/// </remarks>
internal static class ReportOptionsData
{
    /// <summary>The key of a mergeable file that holds them.</summary>
    internal const string Key = "reportOptions";

    /// <summary>The member that says the options were recorded, and by which version, whose defaults hold for the ones not named.</summary>
    internal const string RecordedBy = "recordedBy";

    /// <summary>The server of a CI summary's pictures, which is written at its default too and never agreed on by a report that does not say (5.37.1).</summary>
    internal const string Server = "plantUmlServerBaseUrl";

    /// <summary>How many tests the whole suite has: the answer of <see cref="ReportConfigurationOptions.ExpectedTestCount"/>, as a function cannot travel.</summary>
    internal const string ExpectedTests = "expectedTestCount";

    /// <summary>The name a run's report has where the options give it none.</summary>
    internal const string Title = "testRunReportTitle";

    /// <summary>What a run's mergeable file carries, beside <see cref="Server"/> and <see cref="ExpectedTests"/>.</summary>
    internal static readonly string[] Carried =
    [
        // the titles
        nameof(ReportConfigurationOptions.TestRunReportTitle), nameof(ReportConfigurationOptions.FixedNameForReceivingService), nameof(ReportConfigurationOptions.SpecificationsTitle),
        // the look
        nameof(ReportConfigurationOptions.CustomCss), nameof(ReportConfigurationOptions.CustomLogoHtml), nameof(ReportConfigurationOptions.CustomFaviconBase64),
        nameof(ReportConfigurationOptions.HtmlSpecificationsCustomStyleSheet), nameof(ReportConfigurationOptions.InternalFlowPopupCustomStyleSheet),
        nameof(ReportConfigurationOptions.DependencyColors), nameof(ReportConfigurationOptions.ComponentDiagramOptions),
        // the scenarios
        nameof(ReportConfigurationOptions.GroupParameterizedTests), nameof(ReportConfigurationOptions.MaxParameterColumns), nameof(ReportConfigurationOptions.TitleizeParameterNames),
        nameof(ReportConfigurationOptions.TitleWords), nameof(ReportConfigurationOptions.SeparateBackgroundSteps), nameof(ReportConfigurationOptions.CollapseRepeatedStepKeywords),
        nameof(ReportConfigurationOptions.RenderCollapsedSubStepsOnExpand), nameof(ReportConfigurationOptions.TestRunReportShowStepNumbers),
        nameof(ReportConfigurationOptions.SpecificationsShowStepNumbers), nameof(ReportConfigurationOptions.ShowNoInteractionsMarker),
        // the start states and the engine
        nameof(ReportConfigurationOptions.TestRunReportToggleDefaults), nameof(ReportConfigurationOptions.SpecificationsToggleDefaults), nameof(ReportConfigurationOptions.NotePayloadFormat),
        nameof(ReportConfigurationOptions.PayloadScrollLines), nameof(ReportConfigurationOptions.InternalFlowHasDataBehavior), nameof(ReportConfigurationOptions.FullSearchIndex),
        nameof(ReportConfigurationOptions.LazyLoadDiagramImages), nameof(ReportConfigurationOptions.BrowserRenderWorkers), nameof(ReportConfigurationOptions.BrowserRenderCacheMegabytes),
        nameof(ReportConfigurationOptions.BrowserFragmentMaxHeight), nameof(ReportConfigurationOptions.ShowScenarioHistory), nameof(ReportConfigurationOptions.ShowReportDiagnosticsSection),
        nameof(ReportConfigurationOptions.MaxCiSummaryDiagrams),
        // the outputs a run has to ask for
        nameof(ReportConfigurationOptions.GenerateSpecificationsMarkdown), nameof(ReportConfigurationOptions.GenerateCtrfReport), nameof(ReportConfigurationOptions.SpecificationsDataFormat),
    ];

    /// <summary>
    /// What only <c>--report-options</c> may set. The switches of the outputs a run writes by default: a shard told to write its data file alone
    /// says nothing of what the merge is for. What a ledger given to the merge shows. And the names of files, which a file somebody else wrote does
    /// not decide.
    /// </summary>
    internal static readonly string[] OfTheMergeAlone =
    [
        nameof(ReportConfigurationOptions.GenerateSpecificationsReport), nameof(ReportConfigurationOptions.GenerateSpecificationsData), nameof(ReportConfigurationOptions.GenerateComponentDiagram),
        nameof(ReportConfigurationOptions.GenerateLabsReport), nameof(ReportConfigurationOptions.GenerateFailuresDigest), nameof(ReportConfigurationOptions.WriteAgentInstructions),
        nameof(ReportConfigurationOptions.WriteQueryScript), nameof(ReportConfigurationOptions.GenerateServiceCard),
        nameof(ReportConfigurationOptions.EmbedHistoryInReport), nameof(ReportConfigurationOptions.ShowHistorySection),
        nameof(ReportConfigurationOptions.HtmlSpecificationsFileName), nameof(ReportConfigurationOptions.YamlSpecificationsFileName),
    ];

    /// <summary>What <see cref="ReportConfigurationOptions.ComponentDiagramOptions"/> carries: the rest are functions, or say something of the run's own files.</summary>
    internal static readonly string[] CarriedOfComponentDiagram =
    [
        nameof(ComponentDiagram.ComponentDiagramOptions.Title), nameof(ComponentDiagram.ComponentDiagramOptions.EmbedInTestRunReport), nameof(ComponentDiagram.ComponentDiagramOptions.PlantUmlTheme),
        nameof(ComponentDiagram.ComponentDiagramOptions.ArrowColorMode), nameof(ComponentDiagram.ComponentDiagramOptions.DependencyColors),
    ];

    /// <summary>
    /// The defaults a release changed: since which version, which option, and what its default was before. A file says whose defaults its unnamed
    /// options have (<see cref="RecordedBy"/>), so a run that left one alone keeps the default it had when a later version merges it. A fact holds
    /// every default, and fails until a changed one is here.
    /// </summary>
    internal static readonly (string Since, string Path, string Was)[] DefaultsThatChanged = [];

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    /// <summary>One option as data: where it stands, and how to read and set it on the options.</summary>
    internal sealed record Leaf(string Path, Type Type, Func<ReportConfigurationOptions, object?> Get, Action<ReportConfigurationOptions, object?> Set)
    {
        /// <summary>The option's default, as its JSON.</summary>
        internal string Default { get; } = JsonSerializer.Serialize(Get(Defaults()), Type, Json);

        // A run given component diagram options is titled by them whatever they say (ReportGenerator.GetTestRunReportTitle), so their title counts as
        // set wherever they are given; the others are held against their own defaults.
        private static ReportConfigurationOptions Defaults() => new() { ComponentDiagramOptions = new ComponentDiagramOptions { Title = null! } };
    }

    /// <summary>
    /// What a merge reads of them today: the options of the Specifications and the CTRF report travel for the merge that will write those files, and
    /// saying that the reports differ on one of them would ask for something that changes nothing.
    /// </summary>
    internal static bool ReadByAMerge(string path) =>
        path is not (ExpectedTests or "specificationsTitle" or "htmlSpecificationsCustomStyleSheet" or "specificationsShowStepNumbers" or "generateSpecificationsMarkdown" or "specificationsDataFormat" or "generateCtrfReport")
        && !path.StartsWith("specificationsToggleDefaults.", StringComparison.Ordinal);

    /// <summary>What a report may say of itself.</summary>
    internal static readonly Leaf[] OfAReport = [.. Leaves(Carried)];

    /// <summary>What <c>--report-options</c> may set.</summary>
    internal static readonly Leaf[] OfAnOptionsFile = [.. OfAReport, .. Leaves(OfTheMergeAlone), .. Leaves([nameof(ReportConfigurationOptions.PlantUmlServerBaseUrl)])];

    private static IEnumerable<Leaf> Leaves(string[] names)
    {
        if (names == Carried)
            yield return new Leaf(ExpectedTests, typeof(int?), o => o.ExpectedTestCount?.Invoke(), (o, v) => o.ExpectedTestCount = v is int count ? () => count : null);
        foreach (var name in names)
        {
            var property = typeof(ReportConfigurationOptions).GetProperty(name)!;
            var key = JsonNamingPolicy.CamelCase.ConvertName(name);
            if (property.PropertyType == typeof(ComponentDiagramOptions))
                foreach (var inner in CarriedOfComponentDiagram.Select(n => typeof(ComponentDiagramOptions).GetProperty(n)!))
                    yield return new Leaf(key + "." + JsonNamingPolicy.CamelCase.ConvertName(inner.Name), inner.PropertyType,
                        o => o.ComponentDiagramOptions is { } given ? inner.GetValue(given) : null,
                        // Without a title of its own: one agreed colour must not name the report "Component Diagram - Test Run Report".
                        (o, v) => inner.SetValue(o.ComponentDiagramOptions ??= new ComponentDiagramOptions { Title = "" }, v));
            else if (property.PropertyType == typeof(ReportToggleDefaults))
                foreach (var inner in typeof(ReportToggleDefaults).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite))
                    yield return new Leaf(key + "." + JsonNamingPolicy.CamelCase.ConvertName(inner.Name), inner.PropertyType,
                        o => inner.GetValue(property.GetValue(o)), (o, v) => inner.SetValue(property.GetValue(o), v));
            else
                yield return new Leaf(key, property.PropertyType, property.GetValue, property.SetValue);
        }
    }

    /// <summary>The carried options of <paramref name="options"/> that are not at their defaults, by path: each one's JSON.</summary>
    internal static SortedDictionary<string, string> NotAtDefault(ReportConfigurationOptions options)
    {
        var set = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var leaf in OfAReport)
        {
            string text;
            try
            {
                // A null means what an empty text does to the one text option whose default is not empty, the Specifications' stylesheet, and a
                // compressed file leaves a null out.
                text = leaf.Get(options) is { } value ? JsonSerializer.Serialize(value, leaf.Type, Json) : leaf.Type == typeof(string) && leaf.Default != "null" ? "\"\"" : "null";
            }
            catch (JsonException)
            {
                // A number cast to an enum that has no such member: a page takes it for the default, and a run's data file is not lost over it.
                continue;
            }
            if (text != leaf.Default && text is not ("null" or "[]" or "{}"))
                set[leaf.Path] = text;
        }
        return set;
    }

    /// <summary>
    /// The options as a mergeable file holds them. <paramref name="set"/> is null where nobody can say them, a merge of older reports alone, and the
    /// file then says the server at most: no <see cref="RecordedBy"/> tells its reader the same.
    /// </summary>
    internal static Dictionary<string, object?>? ToData(IReadOnlyDictionary<string, string>? set, string? server, string version)
    {
        if (set is null && server is null)
            return null;
        var root = new Dictionary<string, object?>();
        if (set is not null)
            root[RecordedBy] = version;
        foreach (var (path, text) in set ?? new Dictionary<string, string>())
        {
            var dot = path.IndexOf('.');
            var into = root;
            if (dot > 0)
            {
                if (!root.TryGetValue(path[..dot], out var member))
                    root[path[..dot]] = member = new Dictionary<string, object?>();
                into = (Dictionary<string, object?>)member!;
            }
            into[path[(dot + 1)..]] = JsonSerializer.Deserialize<JsonElement>(text);
        }
        if (server is not null)
            root[Server] = WithoutCredentials(server);
        return root;
    }

    /// <summary>A server as a file records it: empty where there is none, and without a user name and password before its host, which have no business in an artifact people download.</summary>
    private static string WithoutCredentials(string server) =>
        string.IsNullOrWhiteSpace(server) ? "" : ServerCredentials.Replace(server, "$1");

    private static readonly Regex ServerCredentials = new(@"^(\s*[A-Za-z][A-Za-z0-9+.-]*://)[^/?#]*@", RegexOptions.CultureInvariant);

    /// <summary>
    /// The options a report says, or null where it cannot (written before 5.41.0, or no such key). What this build does not know, an option or a value a
    /// later version writes, is passed over: a report is not refused over what it looks like.
    /// </summary>
    internal static SortedDictionary<string, string>? OfReport(JsonElement root) => OfReport(root, DefaultsThatChanged);

    internal static SortedDictionary<string, string>? OfReport(JsonElement root, IEnumerable<(string Since, string Path, string Was)> changed)
    {
        if (!root.TryGetProperty(Key, out var data) || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty(RecordedBy, out var by) || by.ValueKind != JsonValueKind.String)
            return null;

        var named = new HashSet<string>(StringComparer.Ordinal);
        var set = Read(data, OfAReport, named: named);
        foreach (var (since, path, was) in changed)
            if (!named.Contains(path) && Older(by.GetString()!, since))
                set[path] = was;
        return set;
    }

    /// <summary>
    /// The options of a <c>--report-options</c> file. Whoever wrote it is there to correct it, so what it says that this build cannot do goes to
    /// <paramref name="refuse"/>, by name and with what the option takes, before a report is read.
    /// </summary>
    internal static SortedDictionary<string, string> OfOptionsFile(JsonElement data, Action<string> refuse)
    {
        if (data.ValueKind == JsonValueKind.Object)
            return Read(data, OfAnOptionsFile, refuse);
        refuse("it holds no options: it is one JSON object, { \"testRunReportTitle\": \"Shop tests\" }");
        return new SortedDictionary<string, string>(StringComparer.Ordinal);
    }

    private static SortedDictionary<string, string> Read(JsonElement data, Leaf[] leaves, Action<string>? refuse = null, HashSet<string>? named = null)
    {
        var set = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in data.EnumerateObject())
        {
            if (property.Name == RecordedBy)
                continue;
            if (property.Value.ValueKind == JsonValueKind.Object && leaves.Any(l => l.Path.StartsWith(property.Name + ".", StringComparison.Ordinal)))
                foreach (var inner in property.Value.EnumerateObject())
                    Take(property.Name + "." + inner.Name, inner.Value);
            else
                Take(property.Name, property.Value);
        }
        return set;

        void Take(string path, JsonElement value)
        {
            if (leaves.FirstOrDefault(l => l.Path == path) is not { } leaf)
            {
                refuse?.Invoke(leaves.Any(l => l.Path.StartsWith(path + ".", StringComparison.Ordinal))
                    ? $"{path} is an object of options, and {value.GetRawText()} is none"
                    : $"{path} is no report option this version reads{Closest(path, leaves)}");
                return;
            }
            named?.Add(path);
            if (Valid(leaf, value, out var text))
                set[path] = text;
            else
                refuse?.Invoke($"{path} is {Shown(value)}, and takes {Takes(leaf)}");
        }
    }

    /// <summary>Whether <paramref name="value"/> is one the option takes, as a page would check it, and its JSON as this build writes it.</summary>
    private static bool Valid(Leaf leaf, JsonElement value, out string text)
    {
        text = "null";
        try
        {
            if (value.ValueKind == JsonValueKind.Null)
            {
                // A null is a default where the default is one, and an empty text for a text option that has another.
                text = leaf.Type == typeof(string) && leaf.Default != "null" ? "\"\"" : "null";
                return leaf.Default == "null" || leaf.Path == HtmlSpecificationsStylesheet;
            }
            var read = value.Deserialize(leaf.Type, Json);
            if (leaf.Path.EndsWith("FileName", StringComparison.Ordinal) && (read is not string name || name.Trim().Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                return false;
            // Set on options of their own and resolved as a page resolves them, so that a value a run would stop over is found here, by its name,
            // and not in the middle of a merge.
            var trial = new ReportConfigurationOptions();
            leaf.Set(trial, read);
            _ = ReportToggleDefaultsResolver.Resolve(trial, specifications: true);
            text = JsonSerializer.Serialize(read, leaf.Type, Json);
            return true;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or NotSupportedException or TargetInvocationException or ArgumentException)
        {
            return false;
        }
    }

    private static readonly string HtmlSpecificationsStylesheet = JsonNamingPolicy.CamelCase.ConvertName(nameof(ReportConfigurationOptions.HtmlSpecificationsCustomStyleSheet));

    private static string Shown(JsonElement value) => value.GetRawText() is var text && text.Length > 60 ? text[..60] + "…" : text;

    /// <summary>What the option takes, for whoever gave it something else.</summary>
    private static string Takes(Leaf leaf)
    {
        var type = Nullable.GetUnderlyingType(leaf.Type) ?? leaf.Type;
        return type.IsEnum ? string.Join(" or ", Enum.GetNames(type).Select(n => $"\"{n}\""))
            : type == typeof(bool) ? "true or false"
            : leaf.Path == "payloadScrollLines" ? "0 or 10 to 1000"
            : type == typeof(int) ? "a whole number"
            : leaf.Path.EndsWith("FileName", StringComparison.Ordinal) ? "a file's name without its extension"
            : type == typeof(string) ? "a text"
            : typeof(System.Collections.IDictionary).IsAssignableFrom(type) ? "an object of texts"
            : "a list of texts";
    }

    /// <summary>The option whose name is the likeliest meant: the same but for its case, or the same last part.</summary>
    private static string Closest(string path, Leaf[] leaves)
    {
        var last = path[(path.LastIndexOf('.') + 1)..];
        var near = leaves.FirstOrDefault(l => string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase))
            ?? leaves.FirstOrDefault(l => string.Equals(l.Path[(l.Path.LastIndexOf('.') + 1)..], last, StringComparison.OrdinalIgnoreCase));
        return near is null ? "" : $" (is it {near.Path}?)";
    }

    /// <summary>Whether <paramref name="version"/> is before <paramref name="since"/>. One that is no version is not: its defaults are taken for this build's.</summary>
    private static bool Older(string version, string since) =>
        Version.TryParse(version.Split('+', '-')[0], out var one) && one < Version.Parse(since);

    /// <summary>Sets each of <paramref name="set"/> on <paramref name="options"/>, and returns them.</summary>
    internal static ReportConfigurationOptions Apply(IReadOnlyDictionary<string, string> set, ReportConfigurationOptions options)
    {
        foreach (var leaf in OfAnOptionsFile)
            if (set.TryGetValue(leaf.Path, out var text))
                leaf.Set(options, JsonSerializer.Deserialize(text, leaf.Type, Json));
        return options;
    }

    /// <summary>The expected number of tests, where <paramref name="set"/> says one.</summary>
    internal static int? ExpectedTestsOf(IReadOnlyDictionary<string, string>? set) =>
        set is not null && set.TryGetValue(ExpectedTests, out var text) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) ? count : null;

    /// <summary>
    /// What the reports of a merge agree on, option by option: what every one that can say has at the same value. One they differ on, one of them
    /// at its default among them, is left at its default, and named in <paramref name="differing"/>. Null where none can say.
    /// </summary>
    internal static SortedDictionary<string, string>? Agreed(IEnumerable<IReadOnlyDictionary<string, string>?> reports, out IReadOnlyList<string> differing)
    {
        var saying = reports.OfType<IReadOnlyDictionary<string, string>>().ToList();
        var agreed = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var apart = new List<string>();
        foreach (var path in saying.SelectMany(r => r.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var values = saying.Select(r => r.GetValueOrDefault(path)).Distinct(StringComparer.Ordinal).ToList();
            if (values.Count == 1)
                agreed[path] = values[0]!;
            else
                apart.Add(path);
        }
        differing = apart;
        return saying.Count == 0 ? null : agreed;
    }
}
