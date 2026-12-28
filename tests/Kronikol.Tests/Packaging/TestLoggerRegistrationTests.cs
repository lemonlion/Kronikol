using System.Diagnostics;
using System.Security;

namespace Kronikol.Tests.Packaging;

/// <summary>
/// When the package's targets register its VSTest logger (<c>plans/CI_DELIVERY_PLAN.md</c> 5.3). VSTest stops a whole test run
/// over a logger it cannot find, and a test platform that takes no loggers warns about one, so a case too many breaks a
/// pipeline, and a case too few leaves it without its summary. MSBuild evaluates the file the package carries, in one process
/// for all the cases. <c>Kronikol.Tests.RunEnd</c> shows what VSTest then does with it.
/// </summary>
public class TestLoggerRegistrationTests(TestLoggerRegistrationTests.Answers answers) : IClassFixture<TestLoggerRegistrationTests.Answers>
{
    private const string Named = ";kronikol", NotNamed = "";

    /// <summary>What a build is told, by name: from the command line, the project or, as the CI's own variables are, the environment.</summary>
    private static readonly Dictionary<string, (string Properties, string Expected)> Cases = new()
    {
        ["on Azure DevOps"] = ("TF_BUILD=True", Named),
        ["on GitHub Actions"] = ("GITHUB_ACTIONS=true", Named),
        ["off CI"] = ("", NotNamed),
        ["off CI, asked for"] = ("KronikolTestLogger=true", Named),
        ["switched off"] = ("TF_BUILD=True;KronikolTestLogger=FALSE", NotNamed),
        ["beside the caller's own"] = ("TF_BUILD=True;VSTestLogger=trx%3BLogFileName=a.trx", "trx;LogFileName=a.trx" + Named),
        ["in a project that is no test project"] = ("TF_BUILD=True;IsTestProject=false", NotNamed),

        // Microsoft.Testing.Platform started by MSBuild brings a VSTest target of its own, and 1.9.1 warns about a logger in
        // it: MTP0001, which -warnaserror makes an error.
        ["on the testing platform through MSBuild"] = ("TF_BUILD=True;TestingPlatformDotnetTestSupport=True", NotNamed),

        // An output of a build before the package had a logger.
        ["not built, and there"] = ("TF_BUILD=True;VSTestNoBuild=true;TargetDir={with}", Named),
        ["not built, and missing"] = ("TF_BUILD=True;VSTestNoBuild=true;TargetDir={without}", NotNamed),

        // VSTest looks beside the test assembly for a logger unless its settings say where to look, or that an IDE is asking.
        ["with settings"] = ("TF_BUILD=True;VSTestSetting={plain}", Named),
        ["with settings that name a loading strategy"] = ("TF_BUILD=True;VSTestSetting={strategy}", NotNamed),
        ["with such settings from the project"] = ("TF_BUILD=True;RunSettingsFilePath=strategy.runsettings", NotNamed),
        ["with such settings, but others on the command line"] = ("TF_BUILD=True;RunSettingsFilePath=strategy.runsettings;VSTestSetting={plain}", Named),
        ["with a loading strategy after --"] = ("TF_BUILD=True;VSTestCLIRunSettings=RunConfiguration.TestAdapterLoadingStrategy=Explicit", NotNamed),
        ["with settings in design mode"] = ("TF_BUILD=True;VSTestSetting={design}", NotNamed),
        ["with settings out of design mode"] = ("TF_BUILD=True;VSTestSetting={nodesign}", Named),
        ["with design mode after --"] = ("TF_BUILD=True;VSTestCLIRunSettings=NUnit.Seed=1%3BRunConfiguration.DesignMode=True", NotNamed),

        // What is wrong with these is VSTest's to say.
        ["with settings that are not there"] = ("TF_BUILD=True;VSTestSetting={missing}", Named),
        ["with a folder for settings"] = ("TF_BUILD=True;VSTestSetting={folder}", Named),
    };

    public static TheoryData<string> Names => [.. Cases.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void The_logger_is_named_where_vstest_will_find_it(string which) => Assert.Equal(Cases[which].Expected, answers.Of(which).Logger);

    /// <summary>It lies beside the test assembly, on every machine: an output built here may be tested there.</summary>
    [Fact]
    public void Its_file_goes_with_a_test_project()
    {
        Assert.Equal("Kronikol.TestLogger.dll", answers.Of("on Azure DevOps").Copied);
        Assert.Equal("Kronikol.TestLogger.dll", answers.Of("off CI").Copied);
        Assert.Equal("", answers.Of("switched off").Copied);
        Assert.Equal("", answers.Of("in a project that is no test project").Copied);
    }

    /// <summary>What the targets did in each case, asked once.</summary>
    public sealed class Answers : IDisposable
    {
        private readonly string _folder = Directory.CreateTempSubdirectory("kronikol-registration-").FullName;
        private readonly Dictionary<string, (string Logger, string Copied)> _of = [];
        private readonly string _output;

        public Answers()
        {
            string File(string name, string content)
            {
                var path = Path.Combine(_folder, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                System.IO.File.WriteAllText(path, content);
                return path;
            }

            string Settings(string name, string configuration) =>
                File(name + ".runsettings", $"<RunSettings>\n  <RunConfiguration>\n    {configuration}\n  </RunConfiguration>\n</RunSettings>\n");

            var places = new Dictionary<string, string>
            {
                ["{with}"] = Path.GetDirectoryName(File(Path.Combine("with", "Kronikol.TestLogger.dll"), "")) + Path.DirectorySeparatorChar,
                ["{without}"] = Path.GetDirectoryName(File(Path.Combine("without", "Shop.Tests.dll"), "")) + Path.DirectorySeparatorChar,
                ["{plain}"] = Settings("plain", "<MaxCpuCount>1</MaxCpuCount>"),
                ["{strategy}"] = Settings("strategy", "<TestAdapterLoadingStrategy>Explicit</TestAdapterLoadingStrategy>"),
                ["{design}"] = Settings("design", "<DesignMode> True </DesignMode>"),
                ["{nodesign}"] = Settings("nodesign", "<DesignMode>False</DesignMode>"),
                ["{missing}"] = Path.Combine(_folder, "missing.runsettings"),
                ["{folder}"] = _folder,
            };

            // As NuGet imports it, after the project. Its VSTest target only says what it was handed.
            File("suite.proj", $"""
                <Project>
                  <PropertyGroup><IsTestProject Condition="'$(IsTestProject)' == ''">true</IsTestProject></PropertyGroup>
                  <Import Project="{SecurityElement.Escape(Path.Combine(PackedNuspec.RepoRoot, "src", "Kronikol", "build", "Kronikol.targets"))}" />
                  <Target Name="VSTest"><Message Importance="high" Text="case|$(Case)|$(VSTestLogger)|@(None->'%(Link)')|" /></Target>
                </Project>
                """);
            File("ask.proj", $"""
                <Project DefaultTargets="Ask">
                  <Target Name="Ask">
                    {string.Join(Environment.NewLine, Cases.Select(c => $"""<MSBuild Projects="suite.proj" Targets="VSTest" ContinueOnError="true" Properties="Case={SecurityElement.Escape(c.Key)};{SecurityElement.Escape(places.Aggregate(c.Value.Properties, (text, place) => text.Replace(place.Key, place.Value)))}" />"""))}
                  </Target>
                </Project>
                """);

            var start = new ProcessStartInfo("dotnet") { WorkingDirectory = _folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var argument in new[] { "msbuild", "ask.proj", "-nologo", "-v:m", "-nodeReuse:false" })
                start.ArgumentList.Add(argument);
            // A case says which CI it is on, and this suite's own is not one of them.
            foreach (var name in new[] { "TF_BUILD", "GITHUB_ACTIONS", "KronikolTestLogger", "MSBUILD_EXE_PATH" })
                start.Environment.Remove(name);

            using var process = Process.Start(start)!;
            var error = process.StandardError.ReadToEndAsync();
            _output = process.StandardOutput.ReadToEnd() + error.Result;
            process.WaitForExit();
            foreach (var parts in _output.Split('\n').Select(line => line.Trim().Split('|')).Where(parts => parts is ["case", _, _, _, _]))
                _of[parts[1]] = (parts[2], parts[3]);
        }

        public (string Logger, string Copied) Of(string which) =>
            _of.TryGetValue(which, out var answer) ? answer : throw new InvalidOperationException($"MSBuild did not get to '{which}':{Environment.NewLine}{_output}");

        public void Dispose()
        {
            try { Directory.Delete(_folder, recursive: true); } catch { /* best effort */ }
        }
    }
}
