// Is a project, or another script, built as if Kronikol's Directory.Build.props were not there, and query.cs as if the repository were not?
//     dotnet run --file same.cs -- <props> <work folder> <sdk folder>...
// Each arrangement of files is evaluated by that SDK's own MSBuild without the file and with it. Everything but query.cs has to end up with the same
// properties, items and imports, in the same order; query.cs with none of the repository's three files. (In its own folder the file is one more
// None item of a project there, as any file is, and a repository's own lookup, _Up here, finds it. A property that is set to nothing is one that is not set.) A folder named with a % that is itself escaped, a%2520b, is a known limit: MSBuild hands a file
// its own path unescaped, so the lookup misses.
#:property PublishAot=false
#:property NuGetAudit=false
#:property Nullable=disable
#:property NoWarn=$(NoWarn);IL2026;IL2075;IL3050
using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;

Console.OutputEncoding = new System.Text.UTF8Encoding(false);
if (args[0] == "--one") return One(args[1], args[2], args[3]);
var bad = 0;
foreach (var sdk in args.Skip(2))
{
    // One process an SDK: an MSBuild cannot be unloaded.
    var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath, ["--one", args[0], Path.Combine(args[1], Path.GetFileName(sdk.TrimEnd('/', '\\'))), sdk]);
    using var p = System.Diagnostics.Process.Start(start); p.WaitForExit(); bad += p.ExitCode;
}
return bad;

static int One(string propsFile, string work, string sdk)
{
    const string K = "Directory.Build.props", R = "a/bin/Reports", Artifacts = "<UseArtifactsOutput>true</UseArtifactsOutput>";
    const string Chain = "<Import Project=\"$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))\" />";
    const string ChainIf = "<PropertyGroup><_Up>$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))</_Up></PropertyGroup><Import Project=\"$(_Up)\" Condition=\"'$(_Up)' != ''\" />";
    const string Project = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>";
    const string Old = "<Project><Import Project=\"$(MSBuildExtensionsPath)/Current/Microsoft.Common.props\" /><PropertyGroup><OutputType>Library</OutputType></PropertyGroup></Project>";
    // What the SDK builds a script as: FileBasedProgram before anything is imported, the project's file beside the script.
    const string Script = "<Project><PropertyGroup><FileBasedProgram>true</FileBasedProgram></PropertyGroup><Import Project=\"Sdk.props\" Sdk=\"Microsoft.NET.Sdk\" /><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup><Import Project=\"Sdk.targets\" Sdk=\"Microsoft.NET.Sdk\" /></Project>";
    static string Say(string name, string more = "", string extra = "") => $"<Project>{more}<PropertyGroup><{name}>$({name})+$(MSBuildThisFileDirectory)</{name}><Seen{name}>$(DirectoryBuildPropsPath)|$(_DirectoryBuildPropsBasePath)</Seen{name}>{extra}</PropertyGroup></Project>";

    var props = File.ReadAllText(propsFile); work = Path.GetFullPath(work); sdk = Path.GetFullPath(sdk);
    if (Directory.Exists(work)) Directory.Delete(work, true);
    foreach (var (name, value) in new[] { ("MSBUILD_EXE_PATH", Path.Combine(sdk, "MSBuild.dll")), ("MSBuildExtensionsPath", sdk + Path.DirectorySeparatorChar), ("MSBuildSDKsPath", Path.Combine(sdk, "Sdks")), ("MSBuildEnableWorkloadResolver", "false"), ("DOTNET_HOST_PATH", null), ("ArtifactsPath", null) })
        Environment.SetEnvironmentVariable(name, value);
    AssemblyLoadContext.Default.Resolving += (context, name) => Path.Combine(sdk, name.Name + ".dll") is var file && File.Exists(file) ? context.LoadFromAssemblyPath(file) : null;
    var build = Assembly.LoadFrom(Path.Combine(sdk, "Microsoft.Build.dll"));
    var collections = build.GetType("Microsoft.Build.Evaluation.ProjectCollection"); var projects = build.GetType("Microsoft.Build.Evaluation.Project"); var settings = build.GetType("Microsoft.Build.Evaluation.ProjectLoadSettings");

    Dictionary<string, string> repo = new() { [K] = Say("P"), ["Directory.Packages.props"] = Say("K"), ["Directory.Build.targets"] = Say("T") }, arts = new(repo) { [K] = Say("P", extra: Artifacts) };
    Dictionary<string, string> With(Dictionary<string, string> all, params (string Path, string Text)[] more) { var d = new Dictionary<string, string>(all); foreach (var (path, text) in more) d[path] = text; return d; }
    Dictionary<string, string> none = [], noProps = new(repo); noProps.Remove(K);
    List<(string Name, Dictionary<string, string> Files, string What, string[] Ours)> cases =
    [
        ("a project below", With(repo, ($"{R}/x/x.csproj", Project)), $"{R}/x/x.csproj", [R]),
        ("a project in the folder", With(repo, ($"{R}/x.csproj", Project)), $"{R}/x.csproj", [R]),
        ("a project named query in the folder", With(repo, ($"{R}/query.csproj", Project)), $"{R}/query.csproj", [R]),
        ("a project without the SDK", With(repo, ($"{R}/x/x.csproj", Old)), $"{R}/x/x.csproj", [R]),
        ("a script below", With(repo, ($"{R}/x/app.cs.csproj", Script)), $"{R}/x/app.cs.csproj", [R]),
        ("a script named query below", With(repo, ($"{R}/x/query.cs.csproj", Script)), $"{R}/x/query.cs.csproj", [R]),
        ("another script in the folder", With(repo, ($"{R}/seed.cs.csproj", Script)), $"{R}/seed.cs.csproj", [R]),
        ("another script in the folder, as SDK 10.0.1xx and 10.0.2xx name it", With(repo, ($"{R}/seed.csproj", Script)), $"{R}/seed.csproj", [R]),
        ("a script in the folder whose name begins as query does", With(repo, ($"{R}/query-all.cs.csproj", Script)), $"{R}/query-all.cs.csproj", [R]),
        ("a script below with packages and targets of its own", With(repo, ($"{R}/x/app.cs.csproj", Script), ($"{R}/x/Directory.Packages.props", Say("K")), ($"{R}/x/Directory.Build.targets", Say("T"))), $"{R}/x/app.cs.csproj", [R]),
        ("artifacts output, a project below", With(arts, ($"{R}/x/x.csproj", Project)), $"{R}/x/x.csproj", [R]),
        ("artifacts output, a report in the tests folder", With(arts, ("tests/Shop.Tests/Shop.Tests.csproj", Project)), "tests/Shop.Tests/Shop.Tests.csproj", ["tests"]),
        ("artifacts output, a file below that chains", With(arts, ($"{R}/x/{K}", Say("P", Chain)), ($"{R}/x/y/y.csproj", Project)), $"{R}/x/y/y.csproj", [R]),
        ("artifacts output, a file below that does not", With(arts, ($"{R}/x/{K}", Say("P", extra: Artifacts)), ($"{R}/x/y/y.csproj", Project)), $"{R}/x/y/y.csproj", [R]),
        ("artifacts output, two of Kronikol's", With(arts, ($"{R}/x/x.csproj", Project)), $"{R}/x/x.csproj", ["a", R]),
        ("a repository that chains", With(arts, ($"a/{K}", Say("P", Chain)), ($"{R}/x/x.csproj", Project)), $"{R}/x/x.csproj", [R]),
        ("a file below that chains twice", With(repo, ($"{R}/x/{K}", Say("P", Chain)), ($"{R}/x/y/{K}", Say("P", Chain)), ($"{R}/x/y/z/z.csproj", Project)), $"{R}/x/y/z/z.csproj", [R]),
        ("a file below that chains twice, nothing above", With(none, ($"{R}/x/{K}", Say("P", ChainIf)), ($"{R}/x/y/{K}", Say("P", ChainIf)), ($"{R}/x/y/z/z.csproj", Project)), $"{R}/x/y/z/z.csproj", [R]),
        ("two of Kronikol's, a project", With(repo, ($"{R}/x/x.csproj", Project)), $"{R}/x/x.csproj", ["a", R]),
        ("no repository above", With(none, ($"{R}/x/x.csproj", Project)), $"{R}/x/x.csproj", [R]),
        ("no repository above, artifacts output in the project", With(none, ($"{R}/x/x.csproj", Project.Replace("<TargetFramework>", Artifacts + "<TargetFramework>"))), $"{R}/x/x.csproj", [R]),
        ("only packages and targets above", With(noProps, ($"{R}/x/x.csproj", Project)), $"{R}/x/x.csproj", [R]),
        ("QUERY query.cs", With(arts, ($"{R}/query.cs.csproj", Script)), $"{R}/query.cs.csproj", [R]),
        ("QUERY query.cs, as SDK 10.0.1xx and 10.0.2xx name it", With(arts, ($"{R}/query.csproj", Script)), $"{R}/query.csproj", [R]),
        ("QUERY query.cs, the lower of two", With(arts, ($"{R}/query.cs.csproj", Script)), $"{R}/query.cs.csproj", ["a", R]),
        ("QUERY query.cs, the upper of two", With(arts, ("a/query.cs.csproj", Script)), "a/query.cs.csproj", ["a", R]),
    ];
    foreach (var odd in new[] { "job@2", "with space", "O'Brien", "Program Files (x86)", "100% sure", "a%20b", "a%2520b", "semi;colon", "dollar$(x)", "at@(y)", "Ünïcødé 日本", "tilde~1", "plus+equals=" })
    {
        var at = arts.ToDictionary(f => $"{odd}/{f.Key}", f => f.Value);
        cases.Add(($"in {odd}: a project below", With(at, ($"{odd}/{R}/x/x.csproj", Project)), $"{odd}/{R}/x/x.csproj", [$"{odd}/{R}"]));
        cases.Add(($"in {odd}: another script in the folder", With(at, ($"{odd}/{R}/seed.cs.csproj", Script)), $"{odd}/{R}/seed.cs.csproj", [$"{odd}/{R}"]));
        cases.Add(($"QUERY in {odd}: query.cs", With(at, ($"{odd}/{R}/query.cs.csproj", Script)), $"{odd}/{R}/query.cs.csproj", [$"{odd}/{R}"]));
    }

    (List<string> Lines, List<string> Twice, string Error) Evaluate(string file, HashSet<string> ours)
    {
        dynamic collection = Activator.CreateInstance(collections);
        try
        {
            // 2: duplicate imports are recorded; 4: a circular one throws.
            dynamic project = Activator.CreateInstance(projects, [file, null, null, collection, Enum.ToObject(settings, 6)]);
            var lines = new List<string>(); var twice = new List<string>(); var seen = new HashSet<string>();
            foreach (var p in project.Properties) if ((string)p.EvaluatedValue != "" && !Regex.IsMatch((string)p.Name, "^(_Kronikol.*|MSBuildAllProjects|MSBuildLastModified.*|_Up)$")) lines.Add($"{p.Name} = {p.EvaluatedValue}");
            foreach (dynamic i in (IEnumerable<object>)project.Items) if (!((string)i.ItemType == "None" && (string)i.EvaluatedInclude == K)) lines.Add($"@{i.ItemType} {i.EvaluatedInclude} " + string.Join(";", ((IEnumerable<object>)i.DirectMetadata).Select(m => { dynamic d = m; return $"{d.Name}={d.EvaluatedValue}"; })));
            lines.Sort(StringComparer.Ordinal);
            foreach (var i in project.ImportsIncludingDuplicates) { string path = i.ImportedProject.FullPath; if (ours.Contains(path)) continue; if (!seen.Add(path)) twice.Add(path); lines.Add("import " + path); }
            return (lines, twice, "");
        }
        catch (Exception e) { return (null, null, (e.InnerException ?? e).Message.Split('\n')[0]); }
        finally { collection.UnloadAllProjects(); collection.Dispose(); }
    }

    int right = 0, wrong = 0, limit = 0;
    var answers = new string[cases.Count];
    Parallel.For(0, cases.Count, new ParallelOptions { MaxDegreeOfParallelism = 3 }, n =>
    {
        var (name, files, what, folders) = cases[n]; var root = Path.Combine(work, n.ToString());
        foreach (var (path, text) in files) { var to = Path.Combine(root, path); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.WriteAllText(to, text); }
        var file = Path.GetFullPath(Path.Combine(root, what)); var ours = folders.Select(f => Path.GetFullPath(Path.Combine(root, f, K))).ToHashSet();
        var without = Evaluate(file, ours); foreach (var o in ours) { Directory.CreateDirectory(Path.GetDirectoryName(o)); File.WriteAllText(o, props); }
        var having = Evaluate(file, ours); string said;
        if (name.StartsWith("QUERY"))
        {
            var given = having.Lines?.Where(l => Regex.IsMatch(l, "^[PKT] = |^UseArtifactsOutput = ")).ToList();
            said = having.Lines is null ? "not evaluated: " + having.Error : without.Lines?.Count(l => Regex.IsMatch(l, "^[PKT] = ")) != 3 ? "the arrangement gives it nothing to keep out" : given.Count > 0 ? string.Join(" ", given) : having.Twice.Except(without.Twice).Any() ? "imported twice" : "";
        }
        else if (without.Lines is null) said = "without the file: " + without.Error;
        else if (having.Lines is null) said = "not evaluated: " + having.Error;
        else said = string.Join("\n        ", without.Lines.Except(having.Lines).Take(5).Select(l => "- " + l).Concat(having.Lines.Except(without.Lines).Take(5).Select(l => "+ " + l)).Concat(having.Lines.SequenceEqual(without.Lines) ? [] : ["(another order or number)"]).Concat(having.Twice.Except(without.Twice).Select(t => "imported twice: " + t))).Replace(root, "<root>");
        answers[n] = said;
    });
    for (var n = 0; n < cases.Count; n++)
        if (answers[n] == "") right++;
        else if (cases[n].Name.Contains("a%2520b")) limit++;
        else { wrong++; Console.WriteLine($"WRONG {cases[n].Name}\n        {answers[n]}"); }
    Console.WriteLine($"MSBuild of SDK {Path.GetFileName(sdk)}: {right} of {cases.Count} arrangements right, {limit} at the known limit, {wrong} wrong");
    Directory.Delete(work, true);
    return wrong;
}
