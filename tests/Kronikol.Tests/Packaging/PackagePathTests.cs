using System.Xml.Linq;

namespace Kronikol.Tests.Packaging;

/// <summary>
/// What a package calls its files does not depend on the machine that packed it. Off Windows MSBuild turns <c>\</c> into
/// <c>/</c> only where a path's first folder is on the disk, and a folder that exists in the package alone (<c>tasks</c>,
/// <c>buildTransitive</c>) is not. NuGet then joins the file's name on with a slash of its own, so the weavers' packages,
/// packed on Linux like every release, carried <c>tasks/netstandard2.0//Mono.Cecil.dll</c>. NuGet's client unpacks that;
/// whatever looks a file up by its name does not find it. Found while packing the test logger
/// (<c>plans/CI_DELIVERY_PLAN.md</c> 5.2). A path that names the file as well is read whole, and is right either way.
/// </summary>
public class PackagePathTests
{
    [Fact]
    public void No_folder_of_a_package_ends_in_a_backslash()
    {
        var paths = new[] { "*.csproj", "*.props", "*.targets" }
            .SelectMany(pattern => new[] { "src", "templates" }.SelectMany(folder =>
                Directory.EnumerateFiles(Path.Combine(PackedNuspec.RepoRoot, folder), pattern, SearchOption.AllDirectories)))
            .Append(Path.Combine(PackedNuspec.RepoRoot, "Directory.Build.props"))
            .Select(path => Path.GetRelativePath(PackedNuspec.RepoRoot, path).Replace('\\', '/'))
            .Where(path => !path.Split('/').Any(part => part is "obj" or "bin"))
            .SelectMany(path => XDocument.Load(Path.Combine(PackedNuspec.RepoRoot, path)).Descendants()
                .Select(element => (File: path, Value: (string?)element.Attribute("PackagePath") ?? (string?)element.Element("PackagePath")))
                .Where(entry => entry.Value is not null))
            .ToArray();

        Assert.True(paths.Length > 10, $"{paths.Length} paths read");
        // The package's root is written as one backslash, which names no folder and packs the same everywhere.
        Assert.Empty(paths.Where(entry => entry.Value!.Split(';').Any(path => path != "\\" && path.EndsWith('\\'))).Select(entry => $"{entry.File}: {entry.Value}"));
    }
}
