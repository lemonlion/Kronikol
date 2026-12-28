"""Every mutant in one build, each switched on by KRONIKOL_MUTANT: mutants.py <worktree> <scratch>

Writes mutated copies of the four product files and a targets file that compiles them in place of the originals, so nothing in
the worktree changes. mutants.sh builds that and runs the facts of each.

M0   the whole change off: neither a run nor a merge writes the file, an upload does not know it, query.cs is written by every run and says nothing about feeds
M1   a run does not write the file
M2   a merge does not write it
M3   the text leaves the repository's Directory.Packages.props on
M4   the text leaves the repository's Directory.Build.targets on
M5   a project below is not given the repository's settings
M6   the two switches hold for whatever is built there
M7   the script is given the repository as well
M8   it is written into any folder, over what is there
M9   it is written into a folder with a solution
M10  it is written into the root of a git checkout
M11  the script says nothing about NuGet's warnings
M12  an Azure DevOps upload leaves it out
M13  an upload takes the repository's own
M14  a run writes it beside somebody else's query.cs
M15  the text is not valid XML
M16  a folder that cannot be listed stops the run
M17  query.cs is written by every run
M18  only the first line of query.cs is compared
M19  the temporary file stays behind
M20  the second of two writers fails
M21  a merge writes it beside somebody else's query.cs
M22  it is written beside a repository's other Directory.* files
M23  it is written beside a project
M24  it is written in place, not renamed
M25  any script in the folder is taken for query.cs
M26  a query.cs in a folder below is taken for this one
M27  a repository's artifacts folder moves beside the file
M28  in a filesystem's root it looks above itself
M29  a merge writes it into a repository's root
M30  the path MSBuild found is compared as it is, so a folder named My%20Shop misses
M31  a project named query is taken for the script
M32  the temporary file of a stopped run counts as a build file
M33  NuGet is as strict with the script as the SDK is new
"""
import pathlib, sys
tree, out = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]); out.mkdir(parents=True, exist_ok=True)
B = 'src/Kronikol/Reports/'
def mutate(name, *pairs):
    s = (tree / B / name).read_bytes().decode('utf-8')
    for old, new in pairs:
        assert s.count(old) == 1, (name, s.count(old), old[:90]); s = s.replace(old, new)
    (out / pathlib.Path(name).name).write_bytes(s.encode('utf-8'))
M = 'global::Kronikol.Reports.Mutant'

mutate('QueryScriptGenerator.cs',
 ('internal const string Settings = SettingsMarker', f'internal static string Settings => {M}.Text(SettingsText);\n    private const string SettingsText = SettingsMarker'),
 ('            return !Directory.EnumerateFileSystemEntries(directory).Any(entry => IsABuildFile(Path.GetFileName(entry)));',
  f'            return {M}.Is("M8") || !Directory.EnumerateFileSystemEntries(directory).Any(entry => IsABuildFile(Path.GetFileName(entry)));'),
 ('            File.WriteAllText(whole, Settings);\n            File.Move(whole, path);', f'            if ({M}.Is("M0")) return;\n            if ({M}.Is("M24")) {{ File.WriteAllText(path, Settings); return; }}\n            File.WriteAllText(whole, Settings);\n            File.Move(whole, path, overwrite: {M}.Is("M8"));'),
 ('BuildFileNames.Contains(name, StringComparer.OrdinalIgnoreCase)\n', f'(BuildFileNames.Contains(name, StringComparer.OrdinalIgnoreCase) && !({M}.Is("M10") && name == ".git"))\n'),
 ('(name.StartsWith("Directory.", StringComparison.OrdinalIgnoreCase) && Path.GetExtension(name).ToLowerInvariant() is ".props" or ".targets" or ".rsp")',
  f'(!{M}.Is("M22") && name.StartsWith("Directory.", StringComparison.OrdinalIgnoreCase) && ({M}.Is("M32") || Path.GetExtension(name).ToLowerInvariant() is ".props" or ".targets" or ".rsp"))'),
 ('Path.GetExtension(name).ToLowerInvariant() is ".sln" or ".slnx"', f'Path.GetExtension(name).ToLowerInvariant() is ".slnx" || ({"!" + M}.Is("M9") && Path.GetExtension(name).ToLowerInvariant() is ".sln")'),
 ('Path.GetExtension(name).EndsWith("proj", StringComparison.OrdinalIgnoreCase);', f'(!{M}.Is("M23") && Path.GetExtension(name).EndsWith("proj", StringComparison.OrdinalIgnoreCase));'),
 ('        return $$"""\n            {{Marker}}{{version}} beside', f'        return {M}.Script($$"""\n            {{{{Marker}}}}{{{{version}}}} beside'),
 ('a.Replace("\\"", "\\\\\\"") + "\\"" : a));\n            }\n\n            """;', 'a.Replace("\\"", "\\\\\\"") + "\\"" : a));\n            }\n\n            """);'),
 ('Path.GetFileName(path) == SettingsFileName && Begins(path, SettingsMarker);', f'Path.GetFileName(path) == SettingsFileName && ({M}.Is("M13") || Begins(path, SettingsMarker));'),
 ('''        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Writes <see cref="Settings"/>''', f'''        catch (Exception exception) when (!{M}.Is("M16") && exception is IOException or UnauthorizedAccessException)
        {{
            return false;
        }}
    }}

    /// <summary>
    /// Writes <see cref="Settings"/>'''),
 ('if (!File.Exists(path) || File.ReadAllText(path) != text)', f'if ({M}.Is("M17") || !File.Exists(path) || ({M}.Is("M18") ? !Begins(path, text.Split(\'\\n\')[0]) : File.ReadAllText(path) != text))'),
 ('when (File.Exists(path))\n        {\n            // Another run', f'when (!{M}.Is("M20") && File.Exists(path))\n        {{\n            // Another run'),
 ('            File.Delete(whole);', f'            if (!{M}.Is("M19")) File.Delete(whole);'))
mutate('ReportGenerator.cs',
 ('if (queryScriptPlanned && QueryScriptGenerator.TakesSettings(reportsDir))', f'if (!{M}.Is("M1") && (queryScriptPlanned || {M}.Is("M14")) && QueryScriptGenerator.TakesSettings(reportsDir))'))
mutate('Merge/MergedRunOutputs.cs',
 ('if (queryScriptPlanned && QueryScriptGenerator.TakesSettings(directory))', f'if (!{M}.Is("M2") && (queryScriptPlanned || {M}.Is("M21")) && ({M}.Is("M29") || QueryScriptGenerator.TakesSettings(directory)))'))
mutate('CiArtifactPublisher.cs',
 ('|| QueryScriptGenerator.IsSettings(f))', f'|| (!{M}.Is("M12") && QueryScriptGenerator.IsSettings(f)))'))
(out / 'Mutant.cs').write_text('''namespace Kronikol.Reports;
internal static class Mutant
{
    private static readonly string? On = System.Environment.GetEnvironmentVariable("KRONIKOL_MUTANT");
    internal static bool Is(string name) => On == name || (On == "M0" && name is "M1" or "M2" or "M11" or "M12" or "M17" or "M33");
    private static string Without(string text, string part)
    {
        if (part == "") return text;
        if (!text.Contains(part)) throw new System.InvalidOperationException("the mutant finds nothing to change: " + part);
        return text.Replace(part, "");
    }
    private static string With(string text, string part, string other) => Without(text, part) is var _ ? text.Replace(part, other) : text;
    internal static string Script(string text) => Is("M11") || Is("M33") ? Without(Is("M11") ? Without(text, "#:property NoWarn=$(NoWarn);NU1507;NU1803\\n") : text, Is("M33") ? "#:property SdkAnalysisLevel=8.0.400\\n" : "") : text;
    internal static string Text(string text) => On switch
    {
        "M0" => "<Project />",
        "M3" => Without(text, "    <ImportDirectoryPackagesProps>false</ImportDirectoryPackagesProps>\\n"),
        "M4" => Without(text, "    <ImportDirectoryBuildTargets>false</ImportDirectoryBuildTargets>\\n"),
        "M5" => Without(text, "  <Import Project=\\"$(_KronikolRepositoryProps)\\" Condition=\\"'$(_KronikolRepositoryProps)' != ''\\" />\\n"),
        "M6" => Without(text, " Condition=\\"'$(_KronikolScript)' == 'true'\\""),
        "M7" => Without(text, " Condition=\\"'$(_KronikolScript)' != 'true'\\""),
        "M15" => Without(text, "</PropertyGroup>\\n  <PropertyGroup") + "",
        "M25" => With(text, "$(MSBuildProjectName.Split('.')[0])", "query"),
        "M26" => With(text, "$([MSBuild]::EnsureTrailingSlash('$(MSBuildProjectDirectory)'))", "$(MSBuildThisFileDirectory)"),
        "M27" => Without(text, "    <_DirectoryBuildPropsBasePath>$(_KronikolAbove)</_DirectoryBuildPropsBasePath>\\n"),
        "M28" => Without(text, " Condition=\\"'$(_KronikolFolder)' != ''\\""),
        "M30" => With(text, "$([MSBuild]::Unescape('$(DirectoryBuildPropsPath)'))", "$(DirectoryBuildPropsPath)"),
        "M31" => Without(text, "'$(FileBasedProgram)' == 'true' And "),
        _ => text
    };
}
''', encoding='utf-8', newline='\n')
(out / 'mutants.targets').write_text(f'''<Project>
  <ItemGroup>
    <Compile Remove="Reports/QueryScriptGenerator.cs;Reports/ReportGenerator.cs;Reports/CiArtifactPublisher.cs;Reports/Merge/MergedRunOutputs.cs" />
    <Compile Include="{out.as_posix()}/*.cs" />
  </ItemGroup>
</Project>
''', encoding='utf-8', newline='\n')
print('written:', sorted(p.name for p in out.iterdir()))
