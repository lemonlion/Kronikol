// What a script would inherit in each sampled repository, by evaluating with the SDK's own MSBuild the project the SDK would write for it.
// eval.cs <sample folder> <out.jsonl> <part>/<parts>
#:property PublishAot=false
using System.Text.Json;
const string Sdk = @"C:\Program Files\dotnet\sdk\10.0.405\";
System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (context, name) =>
    File.Exists(Sdk + name.Name + ".dll") ? context.LoadFromAssemblyPath(Sdk + name.Name + ".dll") : null;
Environment.SetEnvironmentVariable("MSBUILD_EXE_PATH", Sdk + "MSBuild.dll");
Environment.SetEnvironmentVariable("MSBuildExtensionsPath", Sdk);
Environment.SetEnvironmentVariable("MSBuildSDKsPath", Sdk + "Sdks");
Environment.SetEnvironmentVariable("DOTNET_HOST_PATH", @"C:\Program Files\dotnet\dotnet.exe");
Survey.Run(args);

static class Survey
{
    public static void Run(string[] args)
    {
        var sample = Path.GetFullPath(args[0]);
        var part = args[2].Split('/').Select(int.Parse).ToArray();
        using var writer = new StreamWriter(args[1]);
        var folders = Directory.GetDirectories(sample).Order(StringComparer.Ordinal).Where((_, i) => i % part[1] == part[0]).ToArray();
        foreach (var folder in folders)
        {
            var meta = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "_repo.json"))).RootElement;
            var projects = meta.GetProperty("projects").EnumerateArray().Select(p => p.GetString()!).ToArray();
            // A run writes its report below a test project. The first one by name whose folder or file says test, else the first project.
            var tests = projects.Where(p => p.Contains("test", StringComparison.OrdinalIgnoreCase)).ToArray();
            var chosen = tests.OrderByDescending(p => Path.GetFileNameWithoutExtension(p).EndsWith("Tests", StringComparison.OrdinalIgnoreCase) || Path.GetFileNameWithoutExtension(p).EndsWith("Test", StringComparison.OrdinalIgnoreCase))
                .ThenBy(p => p.Count(c => c == '/')).ThenBy(p => p, StringComparer.Ordinal).FirstOrDefault() ?? projects.FirstOrDefault();
            if (chosen is null) { writer.WriteLine(JsonSerializer.Serialize(new { repo = meta.GetProperty("repo").GetString(), none = true })); continue; }
            var reports = Path.Combine(folder, Path.GetDirectoryName(chosen)!, "bin", "Debug", "net10.0", "Reports");
            Directory.CreateDirectory(reports);
            var script = Path.Combine(reports, "query.cs");
            var xml = $"""
                <Project>
                  <PropertyGroup>
                    <IncludeProjectNameInArtifactsPaths>false</IncludeProjectNameInArtifactsPaths>
                    <ArtifactsPath>{Path.Combine(Path.GetTempPath(), "none")}</ArtifactsPath>
                    <FileBasedProgram>true</FileBasedProgram>
                    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
                    <EnableDefaultEmbeddedResourceItems>false</EnableDefaultEmbeddedResourceItems>
                    <EnableDefaultNoneItems>false</EnableDefaultNoneItems>
                    <OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><TargetFramework>net10.0</TargetFramework>
                  </PropertyGroup>
                  <Import Project="Sdk.props" Sdk="Microsoft.NET.Sdk" />
                  <PropertyGroup>
                    <PublishAot>false</PublishAot><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework><OutputType>Exe</OutputType><LangVersion>latest</LangVersion>
                    <TreatWarningsAsErrors>false</TreatWarningsAsErrors><WarningsAsErrors></WarningsAsErrors><WarningLevel>0</WarningLevel><RunAnalyzers>false</RunAnalyzers>
                    <NuGetAudit>false</NuGetAudit><ImportDirectoryBuildTargets>false</ImportDirectoryBuildTargets>
                  </PropertyGroup>
                  <ItemGroup><Compile Include="{script}" /></ItemGroup>
                  <Import Project="Sdk.targets" Sdk="Microsoft.NET.Sdk" />
                </Project>
                """;
            object row;
            try
            {
                using var collection = new Microsoft.Build.Evaluation.ProjectCollection();
                var root = Microsoft.Build.Construction.ProjectRootElement.Create(System.Xml.XmlReader.Create(new StringReader(xml)), collection);
                root.FullPath = Path.Combine(reports, "query.csproj");
                var project = new Microsoft.Build.Evaluation.Project(root, null, null, collection,
                    Microsoft.Build.Evaluation.ProjectLoadSettings.IgnoreMissingImports | Microsoft.Build.Evaluation.ProjectLoadSettings.IgnoreInvalidImports | Microsoft.Build.Evaluation.ProjectLoadSettings.IgnoreEmptyImports);
                bool Theirs(string? file) => file is not null && file.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
                string[] Items(string type) => project.GetItems(type).Where(i => Theirs(i.Xml.ContainingProject.FullPath) && i.Xml.ContainingProject.FullPath != root.FullPath).Select(i => i.EvaluatedInclude).Distinct().ToArray();
                var packages = project.GetItems("PackageReference").Where(i => Theirs(i.Xml.ContainingProject.FullPath)).ToArray();
                row = new
                {
                    repo = meta.GetProperty("repo").GetString(), project = chosen, test = tests.Length > 0,
                    imports = project.Imports.Select(i => i.ImportedProject.FullPath).Where(Theirs).Select(p => Path.GetRelativePath(folder, p).Replace('\\', '/')).Distinct().ToArray(),
                    cpm = project.GetPropertyValue("ManagePackageVersionsCentrally"),
                    packages = packages.Select(i => i.EvaluatedInclude).Distinct().ToArray(),
                    versionless = packages.Where(i => i.GetMetadataValue("Version").Length == 0).Select(i => i.EvaluatedInclude).Distinct().ToArray(),
                    global = Items("GlobalPackageReference"), usings = Items("Using"), compile = Items("Compile"),
                    projects = Items("ProjectReference"), references = Items("Reference"),
                    frameworks = project.GetPropertyValue("TargetFrameworks"), locked = project.GetPropertyValue("RestoreLockedMode"), lockFile = project.GetPropertyValue("RestorePackagesWithLockFile"),
                    msbuildErrors = project.GetPropertyValue("MSBuildTreatWarningsAsErrors"), artifacts = Theirs(project.GetPropertyValue("ArtifactsPath")),
                    outside = Theirs(Path.GetFullPath(Path.Combine(reports, project.GetPropertyValue("IntermediateOutputPath")))),
                    targets = project.Targets.Values.Where(t => Theirs(t.FullPath)).Select(t => t.Name).ToArray(),
                };
            }
            catch (Exception e) { row = new { repo = meta.GetProperty("repo").GetString(), project = chosen, error = e.GetType().Name + ": " + e.Message.Split('\n')[0] }; }
            writer.WriteLine(JsonSerializer.Serialize(row));
            writer.Flush();
        }
    }
}
