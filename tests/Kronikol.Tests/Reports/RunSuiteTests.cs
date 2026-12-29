using System.Text.Json;
using Kronikol.Reports;

namespace Kronikol.Tests.Reports;

/// <summary>
/// Which suite a process belongs to (#194, plans/SUITE_OF_A_RUN_PLAN.md 5.1): the .deps.json files beside the tests, the host's own
/// list of the ones it was started with, and the entry assembly. The shapes are what 42 real hosts showed, in the plan's harness.
/// </summary>
public class RunSuiteTests
{
    private const string Fx = @"C:\dotnet\shared\Microsoft.AspNetCore.App\10.0.16\Microsoft.AspNetCore.App.deps.json;C:\dotnet\shared\Microsoft.NETCore.App\10.0.16\Microsoft.NETCore.App.deps.json";
    private static readonly string Here = Path.Combine(AppContext.BaseDirectory, "out");

    private static string Host(string name) => Path.Combine(Here, name + ".deps.json") + ";" + Fx;

    public sealed record Shape(string Host, string TestAssembly, string? EntryAssembly, string[] BesideTheTests, string[] HostsList)
    {
        public bool OneFile => Host.StartsWith("single file", StringComparison.Ordinal);
        public override string ToString() => $"{Host}: {TestAssembly}";
    }

    private static Shape[] Shapes() =>
        JsonSerializer.Deserialize<Shape[]>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "Suite", "host-shapes.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    public static TheoryData<int, string> Captured()
    {
        var data = new TheoryData<int, string>();
        foreach (var (shape, i) in Shapes().Select((shape, i) => (shape, i)))
            data.Add(i, shape.ToString());
        return data;
    }

    [Theory]
    [MemberData(nameof(Captured))]
    public void A_host_as_it_was_captured_is_read_as_its_test_project(int index, string host)
    {
        var shape = Shapes()[index];
        Assert.Equal(host, shape.ToString());
        var list = string.Join(';', shape.HostsList.Select(name => Path.Combine(Here, name + ".deps.json")));

        Assert.Equal(shape.TestAssembly, RunSuite.Find(shape.BesideTheTests, list, shape.EntryAssembly, shape.OneFile));
        // Whatever 5.35.2 named rightly keeps its name, so no other project's ids move. The one it named wrongly is the one-file program.
        if (RunSuite.FindAsOf5352(shape.BesideTheTests, shape.EntryAssembly) is { } before && !shape.OneFile)
            Assert.Equal(shape.TestAssembly, before);
    }

    [Fact]
    public void Half_of_the_captured_hosts_had_no_suite()
    {
        // What the captures are for: were they hosts whose suite was always found, the theory above would say nothing.
        var before = Shapes().Select(shape => (shape, Name: RunSuite.FindAsOf5352(shape.BesideTheTests, shape.EntryAssembly))).ToArray();

        Assert.Equal(42, before.Length);
        Assert.Equal(20, before.Count(b => b.Name is null));
        Assert.Equal("Shop.Lone.Api", Assert.Single(before, b => b.Name is { } name && name != b.shape.TestAssembly).Name);
    }

    [Fact]
    public void A_test_project_that_references_others_is_found_under_VSTest()
    {
        // xUnit v2, NUnit, MSTest, and LightBDD and Reqnroll on xUnit v2, with one reference to an API that references a library.
        string[] files = ["Shop.Api", "Shop.Domain", "Shop.Tests.XUnit2"];

        Assert.Equal("Shop.Tests.XUnit2", RunSuite.Find(files, Host("Shop.Tests.XUnit2"), "testhost", bundled: false));
        Assert.Null(RunSuite.FindAsOf5352(files, "testhost"));
    }

    [Fact]
    public void Two_test_projects_in_one_output_folder_are_told_apart()
    {
        string[] files = ["Shop.Tests.NUnit4", "Shop.Tests.XUnit2"];

        Assert.Equal("Shop.Tests.NUnit4", RunSuite.Find(files, Host("Shop.Tests.NUnit4"), "testhost", bundled: false));
        Assert.Equal("Shop.Tests.XUnit2", RunSuite.Find(files, Host("Shop.Tests.XUnit2"), "testhost", bundled: false));
    }

    [Fact]
    public void A_name_typed_in_another_case_is_the_name_on_disk()
    {
        // dotnet vstest shop.tests.nunit4.dll, on a file system that ignores case: another spelling would be another suite.
        Assert.Equal("Shop.Tests.NUnit4", RunSuite.Find(["Shop.Api", "Shop.Tests.NUnit4"], Host("shop.tests.nunit4"), "testhost", bundled: false));
        Assert.Equal("shop", RunSuite.Find(["Shop", "shop"], Host("shop"), "testhost", bundled: false));
    }

    [Theory]
    [InlineData("Shop.Tests.XUnit3")]
    [InlineData("Shop.Tests.TUnit")]
    public void A_program_that_runs_its_own_tests_keeps_its_name(string program)
    {
        string[] files = ["Shop.Api", "Shop.Domain", program];

        Assert.Equal(program, RunSuite.Find(files, Host(program), program, bundled: false));
        Assert.Equal(program, RunSuite.FindAsOf5352(files, program));
    }

    [Fact]
    public void A_program_published_as_one_file_is_not_named_after_what_it_references()
    {
        // The host lists only the frameworks' files for it, and the one file beside it is the API's: 5.35.2 named the suite after the API.
        Assert.Equal("Shop.Tests.TUnit", RunSuite.Find(["Shop.Lone.Api"], Fx, "Shop.Tests.TUnit", bundled: true));
        Assert.Equal("Shop.Lone.Api", RunSuite.FindAsOf5352(["Shop.Lone.Api"], "Shop.Tests.TUnit"));
    }

    [Fact]
    public void A_frameworks_file_is_never_a_suite()
    {
        Assert.Null(RunSuite.Find(["Shop.Api", "Shop.Tests"], Fx, "testhost", bundled: false));
        Assert.Null(RunSuite.Find([], Fx, null, bundled: false));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(";")]
    [InlineData("not a deps file")]
    [InlineData(".deps.json")]
    public void A_host_that_says_nothing_leaves_the_answer_it_had(string? host)
    {
        Assert.Equal("Shop.Tests", RunSuite.Find(["Shop.Tests"], host, "SomeRunner", bundled: false));
        Assert.Equal("SomeRunner", RunSuite.Find(["Shop.Api", "Shop.Tests"], host, "SomeRunner", bundled: false));
        Assert.Null(RunSuite.Find(["Shop.Api", "Shop.Tests"], host, "testhost", bundled: false));
    }

    [Fact]
    public void The_hosts_list_is_split_as_the_runtime_writes_it_on_every_system()
    {
        // ';' on Linux too, where a path may hold a ':' and the system's own separator is one (results/linux-host.txt).
        var list = "/app/out/Shop.Tests.deps.json;/usr/share/dotnet/shared/Microsoft.NETCore.App/10.0.9/Microsoft.NETCore.App.deps.json";

        Assert.Equal("Shop.Tests", RunSuite.Find(["Shop.Api", "Shop.Tests"], list, "testhost", bundled: false));
        Assert.Null(RunSuite.Find(["Shop.Api", "Shop.Tests"], list.Replace(';', ':'), "testhost", bundled: false));
    }

    [Theory]
    [InlineData("testhost")]
    [InlineData("testhost.x86")]
    [InlineData("ReSharperTestRunner")]
    [InlineData("Kronikol.Tool")]
    public void A_runner_and_the_tool_are_no_suite_however_they_are_started(string name)
    {
        Assert.Null(RunSuite.Find([name], Host(name), name, bundled: false));
        Assert.Null(RunSuite.Find([name, "Shop.Tests"], Host(name), name, bundled: false));
        Assert.Null(RunSuite.Find([], Fx, name, bundled: true));
    }

    [Fact]
    public void This_project_is_its_own_suite_and_no_newly_found_one()
    {
        Assert.Equal("Kronikol.Tests", RunSuite.Current);
        // An xUnit v3 project runs its own tests, so it always had its name: its ids moved for nothing.
        Assert.False(RunSuite.IsNewlyFound("Kronikol.Tests"));
        Assert.False(RunSuite.IsNewlyFound(null));
        Assert.False(RunSuite.IsNewlyFound("Another.Suite"));
    }

    [Fact]
    public void A_suite_is_newly_found_where_the_old_rule_found_none()
    {
        string[] files = ["Shop.Api", "Shop.Tests"];

        Assert.True(RunSuite.IsNewlyFound("Shop.Tests", RunSuite.Look(files, Host("Shop.Tests"), "testhost", bundled: false)));
        Assert.False(RunSuite.IsNewlyFound("Shop.Tests", RunSuite.Look(["Shop.Tests"], Host("Shop.Tests"), "testhost", bundled: false)));
        // Its history is another project's, under the API's name.
        Assert.False(RunSuite.IsNewlyFound("Shop.Tests", RunSuite.Look(["Shop.Api"], Fx, "Shop.Tests", bundled: true)));
        // What a caller goes by that is not this process's is not found, but given.
        Assert.False(RunSuite.IsNewlyFound("Shop.Contracts", RunSuite.Look(files, Host("Shop.Tests"), "testhost", bundled: false)));
        // Nothing found, nothing new.
        Assert.False(RunSuite.IsNewlyFound(null, RunSuite.Look(files, Fx, "testhost", bundled: false)));
    }

    [Fact]
    public void A_run_with_no_suite_says_why_and_what_to_set()
    {
        var several = RunSuite.NoSuiteFound(RunSuite.Look(["Shop.Api", "Shop.Tests"], Fx, "testhost", bundled: false));
        Assert.Contains("its output folder holds 2 .deps.json files and testhost was started with none of them", several, StringComparison.Ordinal);
        Assert.Contains("shares its history with every other run recorded without one", several, StringComparison.Ordinal);
        Assert.Contains("Set ReportConfigurationOptions.SuiteName to the test project's name", several, StringComparison.Ordinal);

        Assert.Contains("its output folder holds no .deps.json file", RunSuite.NoSuiteFound(RunSuite.Look([], null, null, bundled: false)), StringComparison.Ordinal);
    }
}
