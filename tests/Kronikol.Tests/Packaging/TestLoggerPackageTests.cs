using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Xml.Linq;

namespace Kronikol.Tests.Packaging;

/// <summary>
/// The VSTest logger that carries a run's last lines out of <c>dotnet test</c> travels in the <c>Kronikol</c> package, with the
/// targets that register it on a CI (<c>plans/CI_DELIVERY_PLAN.md</c> 5.2, 5.3). A project reference brings neither, so no other
/// suite here would notice one missing; <c>Kronikol.Tests.RunEnd</c> runs the two, and CI's templates lane the packed package.
/// </summary>
public class TestLoggerPackageTests
{
    private const string Logger = "Kronikol.TestLogger";

    [Fact]
    public void The_package_carries_the_logger_and_the_targets_that_register_it()
    {
        var files = PackedNuspec.Files("Kronikol");

        Assert.Contains($"tasks/netstandard2.0/{Logger}.dll", files);
        // build/ for a suite that references the package, buildTransitive/ for one that takes it through an adapter.
        Assert.Contains("build/Kronikol.targets", files);
        Assert.Contains("buildTransitive/Kronikol.targets", files);
        // The two are the file whose every case TestLoggerRegistrationTests evaluates.
        Assert.All(PackedNuspec.Contents("Kronikol", "build/Kronikol.targets", "buildTransitive/Kronikol.targets"),
            text => Assert.Equal(File.ReadAllText(Path.Combine(PackedNuspec.RepoRoot, "src", "Kronikol", "build", "Kronikol.targets")), text));
        // By the same names from every machine that packs: on Linux a folder written with a backslash gets a second slash.
        Assert.DoesNotContain(files, f => f.Contains("//", StringComparison.Ordinal));
        // It is VSTest's to load, and no reference of the consumer's.
        Assert.Single(files, f => f.Contains(Logger, StringComparison.OrdinalIgnoreCase));
        // Nor a package of its own, which no feed would have.
        Assert.DoesNotContain(Logger, PackedNuspec.DependencyIds("Kronikol"));
    }

    /// <summary><c>vstest.console</c> loads it into whatever platform the SDK brings, beside nothing: a reference it does not have there would stop the test run.</summary>
    [Fact]
    public void The_logger_needs_nothing_that_vstest_has_not_loaded()
    {
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        using var stream = File.OpenRead(Path.Combine(PackedNuspec.RepoRoot, "src", Logger, "bin", configuration, "netstandard2.0", Logger + ".dll"));
        using var assembly = new PEReader(stream);
        var metadata = assembly.GetMetadataReader();

        var references = metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name)).Order(StringComparer.Ordinal);

        Assert.Equal(["Microsoft.VisualStudio.TestPlatform.ObjectModel", "netstandard"], references);
    }

    /// <summary>
    /// A suite references an adapter, and has the targets through it: NuGet packs a project reference with
    /// <c>exclude="Build,Analyzers"</c>, which leaves <c>buildTransitive</c>. An attribute that keeps that back as well
    /// would take the logger from every suite on the package that says it.
    /// </summary>
    [Fact]
    public void Every_package_on_kronikol_passes_its_targets_on()
    {
        var referring = Directory.EnumerateFiles(Path.Combine(PackedNuspec.RepoRoot, "src"), "*.csproj", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(path => XDocument.Load(path).Descendants("ProjectReference").Select(reference => (Project: Path.GetFileNameWithoutExtension(path), Reference: reference)))
            .Where(r => ((string?)r.Reference.Attribute("Include") ?? "").Replace('\\', '/').EndsWith("/Kronikol/Kronikol.csproj", StringComparison.Ordinal))
            .ToArray();

        Assert.True(referring.Length > 40, $"{referring.Length} projects refer to Kronikol");
        foreach (var name in new[] { "PrivateAssets", "ExcludeAssets", "IncludeAssets" })
            Assert.DoesNotContain(referring, r => ((string?)r.Reference.Attribute(name) ?? (string?)r.Reference.Element(name)) is { Length: > 0 });

        Assert.Equal("Build,Analyzers", PackedNuspec.Excluded("Kronikol.xUnit3", "Kronikol"));
    }
}
