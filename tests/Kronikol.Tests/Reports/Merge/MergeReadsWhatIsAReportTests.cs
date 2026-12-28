using System.Globalization;
using System.IO.Compression;
using System.Text;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tool;

namespace Kronikol.Tests.Reports.Merge;

/// <summary>
/// <c>kronikol merge &lt;folder&gt;</c> reads the files that are reports, and leaves every other one, saying which (#154). It
/// read every <c>*.json</c> but a list of names, and any file off the list stopped the merge: a specifications file, a log, the
/// <c>*.deps.json</c> beside every report a checkout holds.
/// </summary>
[Collection("DiagramsFetcher")]
public class MergeReadsWhatIsAReportTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-merge-inputs").FullName;
    private readonly string _fixtures = Path.Combine(AppContext.BaseDirectory, "TestData", "Reports");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        GC.SuppressFinalize(this);
    }

    private string At(string relative)
    {
        var path = Path.Combine(_dir, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    private string Shard(string relative = "in/orders/TestRunReport.json", string fixture = "all-passing.mergeable.json")
    {
        File.Copy(Path.Combine(_fixtures, fixture), At(relative));
        return At(relative);
    }

    private (int Exit, string Output, string Error) Merge(params string[] inputs)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = MergeCommand.Run([.. inputs, "-o", Path.Combine(_dir, "out", "Combined.html")], output, error, _ => null);
        return (exit, output.ToString(), error.ToString());
    }

    private (List<string> Files, string Error) Sweep(string input)
    {
        var error = new StringWriter();
        return (MergeCommand.ResolveInputFiles([input], error), error.ToString());
    }

    // ---- what is left

    /// <summary>What a run, a test, a build or another tool leaves beside a report, each of which stopped the merge.</summary>
    public static TheoryData<string, string> NoReport => new()
    {
        { "OrdersSpecs.json", """{ "title": "Service Specifications", "features": [ { "name": "Orders", "scenarios": [] } ] }""" },
        { "Orders.Tests.deps.json", """{ "runtimeTarget": { "name": ".NETCoreApp,Version=v10.0" }, "targets": {} }""" },
        { "tsconfig.json", "{\n  // the default\n  \"compilerOptions\": { \"strict\": true, },\n}" },
        { "app-log.json", "{\"@m\":\"started\"}\n{\"@m\":\"stopped\"}\n" },
        { "coverage.json", """[ { "line": 1 } ]""" },
        { "cucumber.json", """[ { "keyword": "Feature", "elem""" },
        { "openapi.json", """{ "openapi": "3.1.0", "info": {}, "paths": {} }""" },
        { "envelope.json", """{ "formatVersion": 1, "command": "failures", "report": "x", "kronikolVersion": "5.35.2", "items": [] }""" },
        { "manifest-copy.json", """{ "runManifestVersion": 1, "run": "r", "kronikolVersion": "5.35.2", "files": [] }""" },
        { "text.json", "\"features\"" },
        { "nested.json", """{ "inner": { "kronikolVersion": "5.35.2", "mergeableFormatVersion": 1, "features": [] } }""" },
    };

    [Theory]
    [MemberData(nameof(NoReport))]
    public void A_file_that_is_no_report_is_left_and_named_and_the_reports_merge(string name, string content)
    {
        Shard();
        File.WriteAllText(At("in/orders/" + name), content);

        var (exit, output, error) = Merge(Path.Combine(_dir, "in"));

        Assert.True(exit == 0, error);
        Assert.Contains("Merging 1 report file(s):", output, StringComparison.Ordinal);
        Assert.Contains($"left 1 file that is no Kronikol report: {Path.Combine(_dir, "in", "orders", name)}", error, StringComparison.Ordinal);
    }

    /// <summary>
    /// JSON however it is written: with a mark at its start or in UTF-16, below a comment (Angular's and VS Code's files begin with
    /// one), with a root that is no object, and nested deeper than a report may be. Nobody is told that one of them was a shard.
    /// </summary>
    public static TheoryData<string, string> OtherJson => new()
    {
        { "utf-8-mark", """[ "mergeableFormatVersion", 1 ]""" },
        { "utf-16", """[ "mergeableFormatVersion", 1 ]""" },
        { "utf-16", "\"a text\"" },
        { "utf-8", "/* To learn more about this file see: https://angular.io/config/tsconfig. */\n{ \"compileOnSave\": false }" },
        { "utf-8-mark", "// For format details, see https://aka.ms/devcontainer.json\n{ \"name\": \"dev\" }" },
        { "utf-8", "null" },
        { "utf-8", " true\n" },
        { "utf-8", "42" },
        { "utf-8", string.Concat(Enumerable.Repeat("{\"a\":", 1500)) + "1" + new string('}', 1500) },
    };

    [Theory]
    [MemberData(nameof(OtherJson))]
    public void Json_of_another_kind_is_not_said_to_be_a_damaged_shard(string encoding, string content)
    {
        Shard();
        File.WriteAllText(At("in/orders/other.json"), content, encoding == "utf-16" ? Encoding.Unicode : new UTF8Encoding(encoderShouldEmitUTF8Identifier: encoding == "utf-8-mark"));

        var (exit, _, error) = Merge(Path.Combine(_dir, "in"));

        Assert.True(exit == 0, error);
        Assert.Equal($"left 1 file that is no Kronikol report: {At("in/orders/other.json")}", error.Trim());
    }

    /// <summary>What a failing run writes for its specifications, and what a shard with a name of its own is when it was lost on the way.</summary>
    [Theory]
    [InlineData("OrdersSpecs.json", "")]
    [InlineData("Payments.json", "  \n")]
    [InlineData("Payments.json", "\0\0\0\0\0\0\0\0")]
    [InlineData("Payments.json", "<!doctype html><title>404</title>")]
    [InlineData("Payments.json", "404 Not Found")]
    [InlineData("Payments.json", "// nothing but a comment")]
    [InlineData("Payments.json", """{ "id": 7, "stat""")]
    public void A_file_that_holds_no_json_is_left_and_said_in_the_merged_report_too(string name, string content)
    {
        Shard();
        File.WriteAllText(At("in/payments/" + name), content);

        var (exit, _, error) = Merge(Path.Combine(_dir, "in"));

        var said = $"left 1 file that is not valid JSON, and may be a shard that was damaged: {At("in/payments/" + name)}";
        Assert.True(exit == 0, error);
        Assert.Contains(said, error, StringComparison.Ordinal);
        Assert.Contains(MergeableReportReader.ReadFile(Path.Combine(_dir, "out", "Combined.json")).Diagnostics, d => d.Message == "The merge " + said);
    }

    /// <summary>
    /// A file a pattern found may be a shard whatever its name ends in, so one that holds no JSON is named as one in a folder is.
    /// The first of these stopped the merge until 5.37.0; and none of them has <c>.json</c> in its name to go by.
    /// </summary>
    [Fact]
    public void A_file_a_pattern_found_that_holds_no_json_may_be_a_shard_whatever_it_is_called()
    {
        Shard("in/part-1");
        File.WriteAllText(At("in/part-2"), "");
        File.WriteAllText(At("in/part-3.data"), "<html>404</html>");

        var (exit, _, error) = Merge(Path.Combine(_dir, "in", "part-*"));

        var said = $"left 2 files that are not valid JSON, and any may be a shard that was damaged: {At("in/part-2")}, {At("in/part-3.data")}";
        Assert.True(exit == 0, error);
        Assert.Equal(said, error.Trim());
        Assert.Contains(MergeableReportReader.ReadFile(Path.Combine(_dir, "out", "Combined.json")).Diagnostics, d => d.Message == "The merge " + said);
    }

    [Fact]
    public void Every_file_that_holds_no_json_is_named()
    {
        Shard();
        for (var i = 0; i < 9; i++)
            File.WriteAllText(At($"in/orders/shard{i}.json"), "");

        var (files, error) = Sweep(Path.Combine(_dir, "in"));

        Assert.Single(files);
        Assert.Contains("left 9 files that are not valid JSON, and any may be a shard that was damaged: ", error, StringComparison.Ordinal);
        Assert.Contains("shard8.json", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Many_files_that_are_no_report_are_counted_and_the_first_named()
    {
        Shard();
        for (var i = 0; i < 12; i++)
            File.WriteAllText(At($"in/orders/bin/file{i:00}.json"), "{}");

        var (files, error) = Sweep(Path.Combine(_dir, "in"));

        Assert.Single(files);
        Assert.Contains("left 12 files that are no Kronikol report: ", error, StringComparison.Ordinal);
        Assert.Contains("file04.json and 7 more", error, StringComparison.Ordinal);
        Assert.DoesNotContain("file05.json", error, StringComparison.Ordinal);
    }

    /// <summary>With several inputs a name alone would not say whose file it was, and a file two of them reach is one file.</summary>
    [Fact]
    public void A_file_left_is_shown_where_it_was_found_and_once()
    {
        Shard();
        Shard("in/payments/TestRunReport.json", "failing-with-steps.mergeable.json");
        File.WriteAllText(At("in/orders/openapi.json"), "{}");
        File.WriteAllText(At("in/payments/openapi.json"), "{}");
        var error = new StringWriter();

        MergeCommand.ResolveInputFiles([Path.Combine(_dir, "in", "orders"), Path.Combine(_dir, "in", "payments"), Path.Combine(_dir, "in", "payments", ".."), Path.Combine(_dir, "in")], error);

        Assert.Contains($"left 2 files that are no Kronikol report: {At("in/orders/openapi.json")}, {At("in/payments/openapi.json")}", error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The issue's other file, a passing run's and a failing run's, which is empty. It is what a run writes, so nobody is told of a
    /// shard that may be damaged on every red run.
    /// </summary>
    [Theory]
    [InlineData("""{ "title": "Service Specifications", "features": [ { "name": "Orders", "scenarios": [] } ] }""")]
    [InlineData("")]
    public void A_specifications_file_is_said_to_be_what_a_run_writes(string content)
    {
        Shard();
        File.WriteAllText(At("in/orders/Specifications.json"), content);

        var (exit, _, error) = Merge(Path.Combine(_dir, "in"));

        Assert.True(exit == 0, error);
        Assert.Equal("skipped 1 file Kronikol writes beside a report (Specifications.json)", error.Trim());
        Assert.Empty(MergeableReportReader.ReadFile(Path.Combine(_dir, "out", "Combined.json")).Diagnostics);
    }

    /// <summary>
    /// Shards numbered from one: the second has the name of the copy a failed write leaves of Run.json, or of the service card. No
    /// JSON is what a run writes under neither, so the name accounts for it only where it is one of a run's own to the letter.
    /// </summary>
    [Theory]
    [InlineData("run2.json", false)]
    [InlineData("service2.json", false)]
    [InlineData("run.json", false)]
    [InlineData("Run.json", true)]
    [InlineData("History.run.json", true)]
    [InlineData("service.json", true)]
    public void A_damaged_shard_is_not_taken_for_a_file_of_a_runs_by_a_name_like_its(string name, bool ofARun)
    {
        Shard("in/shard1.json");
        File.WriteAllText(At("in/" + name), "");

        var (files, error) = Sweep(Path.Combine(_dir, "in"));

        Assert.Single(files);
        Assert.Equal(ofARun
            ? $"skipped 1 file Kronikol writes beside a report ({name})"
            : $"left 1 file that is not valid JSON, and may be a shard that was damaged: {At("in/" + name)}", error.Trim());
    }

    /// <summary>A sweep reads the manifest of a folder it finds others in, and one that says nothing it can read stops no merge.</summary>
    [Theory]
    [InlineData("""{ "run": "\ud800", "at": "2026-01-01T00:00:00Z", "files": [] }""")]
    [InlineData("""{ "run": "r", "at": "2026-01-01T00:00:00Z", "files": [ "\ud800.json" ] }""")]
    [InlineData("""{ "run": "r", "at": "2026-01-01T00:00:00Z", "files": [ "TestRun""")]
    [InlineData("[]")]
    public void A_manifest_that_cannot_be_read_stops_no_merge(string manifest)
    {
        Shard();
        File.WriteAllText(At("in/orders/Run.json"), manifest);
        File.WriteAllText(At("in/orders/openapi.json"), "{}");

        var (exit, _, error) = Merge(Path.Combine(_dir, "in"));

        Assert.True(exit == 0, error);
        Assert.Contains("skipped 1 file Kronikol writes beside a report (Run.json)", error, StringComparison.Ordinal);
        Assert.Contains("left 1 file that is no Kronikol report: " + At("in/orders/openapi.json"), error, StringComparison.Ordinal);
    }

    /// <summary>
    /// A run says in its Run.json what it wrote beside its report. That accounts for an empty file only where the report is there:
    /// where it is not, the empty file may be the report.
    /// </summary>
    [Theory]
    [InlineData("TestRunReport.json", "OrdersSpecs.json", "TestRunReport.json", true)]
    [InlineData("TestRunReport.json", "Orders.json", "Orders.html", false)]
    [InlineData("TestRunReport.json", "Orders.json", "", false)]
    [InlineData("elsewhere/TestRunReport.json", "OrdersSpecs.json", "TestRunReport.json", false)]
    public void An_empty_file_is_accounted_for_by_the_manifest_of_the_run_whose_report_is_there(string shard, string empty, string alsoListed, bool accountedFor)
    {
        Shard("in/orders/" + shard);
        File.WriteAllText(At("in/orders/" + empty), "");
        new RunManifest { Run = "r", Files = alsoListed.Length == 0 ? ["TestRunReport.json"] : [empty, alsoListed] }.Write(Path.Combine(_dir, "in", "orders"));

        var (files, error) = Sweep(Path.Combine(_dir, "in"));

        Assert.Single(files);
        Assert.Equal(accountedFor, error.Contains($"({empty}, Run.json)", StringComparison.Ordinal));
        Assert.Equal(!accountedFor, error.Contains("may be a shard that was damaged", StringComparison.Ordinal));
    }

    /// <summary>A run that writes both wrote its report in one form, so the .json with the .krkl's name is its other output.</summary>
    [Fact]
    public void A_specifications_file_with_the_report_s_own_name_is_no_form_of_it()
    {
        Compressed("in/Orders.krkl");
        File.WriteAllText(At("in/Orders.json"), "");
        File.SetLastWriteTimeUtc(At("in/Orders.json"), DateTime.UtcNow.AddMinutes(5));
        new RunManifest { Run = "r", Files = ["Orders.html", "Orders.json", "Orders.krkl"] }.Write(Path.Combine(_dir, "in"));

        Assert.Equal([At("in/Orders.krkl")], Sweep(Path.Combine(_dir, "in")).Files);
    }

    /// <summary>
    /// A run writes its report under one name in either form, so what holds no JSON beside a .krkl of its name was that report, and
    /// here the newer one: merging the older in its place would report the run before.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("""{ "kron""")]
    public void A_damaged_file_beside_a_compressed_report_of_its_name_is_read_as_that_report(string content)
    {
        Compressed("in/Orders.krkl");
        File.WriteAllText(At("in/Orders.json"), content);
        File.SetLastWriteTimeUtc(At("in/Orders.json"), DateTime.UtcNow.AddMinutes(5));

        var (exit, _, error) = Merge(Path.Combine(_dir, "in"));

        Assert.Equal(1, exit);
        Assert.Contains("Orders.json: ", error, StringComparison.Ordinal);
    }

    /// <summary>JSON of another kind is no form of the report whose name it has, as a specifications file with that name is.</summary>
    [Fact]
    public void A_json_file_of_another_kind_beside_a_compressed_report_of_its_name_is_left()
    {
        Compressed("in/Orders.krkl");
        File.WriteAllText(At("in/Orders.json"), """{ "title": "Orders", "features": [] }""");
        File.SetLastWriteTimeUtc(At("in/Orders.json"), DateTime.UtcNow.AddMinutes(5));

        var (files, error) = Sweep(Path.Combine(_dir, "in"));

        Assert.Equal([At("in/Orders.krkl")], files);
        Assert.Contains("left 1 file that is no Kronikol report: " + At("in/Orders.json"), error, StringComparison.Ordinal);
    }

    private byte[] Compressed(string relative)
    {
        using (var gzip = new GZipStream(File.Create(At(relative)), CompressionLevel.Fastest))
            gzip.Write(File.ReadAllBytes(Path.Combine(_fixtures, "all-passing.mergeable.json")));
        return File.ReadAllBytes(At(relative));
    }

    [Fact]
    public void A_compressed_file_that_does_not_decode_is_never_left()
    {
        Shard();
        var whole = Compressed("whole.gz");
        File.WriteAllBytes(At("in/payments/Payments.json"), whole[..(whole.Length / 2)]);

        var (exit, _, error) = Merge(Path.Combine(_dir, "in"));

        Assert.Equal(1, exit);
        Assert.Contains("Payments.json", error, StringComparison.Ordinal);
    }

    /// <summary>What it holds is not known, so it may be a shard: the merge fails with the reason, as it does for a file with a report's name.</summary>
    [Fact]
    public void A_file_that_cannot_be_opened_is_never_left()
    {
        Shard();
        var payments = Shard("in/payments/Payments.json");
        // Another process has it open on Windows; elsewhere that keeps nobody from reading, and the permission does.
        using var held = OperatingSystem.IsWindows() ? new FileStream(payments, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null;
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(payments, UnixFileMode.None);
        Assert.SkipWhen(CanBeRead(payments), "this process may read every file (root)");

        var (exit, _, error) = Merge(Path.Combine(_dir, "in"));

        Assert.Equal(1, exit);
        Assert.Contains("Could not read a report: ", error, StringComparison.Ordinal);
        Assert.Contains("Payments.json", error, StringComparison.Ordinal);

        static bool CanBeRead(string path)
        {
            try { using var file = File.OpenRead(path); return true; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    // ---- what is read

    /// <summary>A report is known by what it holds, so a name of its own costs a shard nothing.</summary>
    [Theory]
    [InlineData("in/orders/Orders.json")]
    [InlineData("in/runner1.json")]
    [InlineData("in/orders/TESTRUNREPORT.JSON")]
    public void A_shard_is_read_whatever_it_is_called(string relative)
    {
        var shard = Shard(relative);

        Assert.Equal([shard], Sweep(Path.Combine(_dir, "in")).Files);
    }

    /// <summary>Shards as the oldest and the newest Kronikol open them, one made by hand, and a report without the mergeable data, each cut.</summary>
    public static TheoryData<string> Cut => new()
    {
        """{ "formatVersion": 3, "kronikolVersion": "5.35.2", "mergeableFormatVersion": 1, "suite": "Ord""",
        """{ "kronikolVersion": "3.0.60", "mergeableFormatVersion": 1, "startTi""",
        """{ "mergeableFormatVersion": 1, "features": [ { "name": "Pay""",
        """{ "formatVersion": 3, "kronikolVersion": "5.35.2", "suite": "Orders", "features": [ { "name": "Pay""",
    };

    /// <summary>However early a report was cut, it fails the merge that finds it: its first keys say what it was.</summary>
    [Theory]
    [MemberData(nameof(Cut))]
    public void A_report_cut_short_is_still_a_report(string json)
    {
        Shard();
        File.WriteAllText(At("in/payments/Payments.json"), json);

        var (exit, _, error) = Merge(Path.Combine(_dir, "in"));

        Assert.Equal(1, exit);
        Assert.Contains("Payments.json", error, StringComparison.Ordinal);
        Assert.DoesNotContain("no Kronikol report", error, StringComparison.Ordinal);
    }

    /// <summary>A file with a report's own name is read whatever it holds: a download that failed is a shard that is missing.</summary>
    [Theory]
    [InlineData("TestRunReport.json", "")]
    [InlineData("TestRunReport.json", "<html>404</html>")]
    [InlineData("OrdersTestRunReport.json", "{}")]
    [InlineData("TestRunReport.krkl", "")]
    [InlineData("Orders.krkl", "not a report")]
    public void A_file_with_a_reports_name_that_is_none_fails_the_merge(string name, string content)
    {
        Shard();
        File.WriteAllText(At("in/payments/" + name), content);

        var (exit, _, error) = Merge(Path.Combine(_dir, "in"));

        Assert.Equal(1, exit);
        Assert.Contains(name, error, StringComparison.Ordinal);
    }

    /// <summary>
    /// The rule the sweep stands on: it leaves no file the merge would have read. A shard written by hand or by another tool, or
    /// put through one that sorts its keys, has no opening to go by and is known by what the reader asks of it.
    /// </summary>
    [Theory]
    [InlineData("""{ "features": [], "mergeableFormatVersion": 1 }""")]
    [InlineData("""{ "componentRelationships": [], "features": [], "kronikolVersion": "3.0.60" }""")]
    [InlineData("""{ "formatVersion": 1, "startTime": "2026-01-01T10:00:00Z", "endTime": "2026-01-01T10:01:00Z", "features": [], "background": { "calls": 0 }, "componentRelationships": [] }""")]
    [InlineData("""{ "kronikolVersion": "3.0.60", "features": [], "componentRelationships": [] }""")]
    [InlineData("""{ "ciMetadata": null, "features": [ { "name": "F", "scenarios": [] } ], "formatVersion": 1, "kronikolVersion": "5.35.2", "mergeableFormatVersion": 1 }""")]
    public void Whatever_the_reader_accepts_is_a_report(string json)
    {
        Assert.NotNull(MergeableReportReader.Parse(json));
        File.WriteAllText(At("in/shard.json"), json);

        Assert.Equal([At("in/shard.json")], Sweep(Path.Combine(_dir, "in")).Files);
    }

    /// <summary>
    /// Kronikol4J's merge fragment has a shard's shape and other keys inside, and states no version. Read as a shard it gave one
    /// feature with no name, no durations and every result Passed, with exit 0. It is somebody's tests, so it is not left either.
    /// </summary>
    [Theory]
    [InlineData("in")]
    [InlineData("in/java/fragment-48708.json")]
    public void A_shards_shape_that_states_no_version_fails_the_merge(string input)
    {
        Shard();
        File.WriteAllText(At("in/java/fragment-48708.json"), """{ "title": "Java", "features": [ { "displayName": "Orders", "scenarios": [ { "testId": "t1", "name": "Pays", "status": "FAILED", "durationMs": 12 } ] } ], "diagramByTestId": {}, "componentRelationships": [] }""");

        var (exit, _, error) = Merge(At(input));

        Assert.Equal(1, exit);
        Assert.Contains("fragment-48708.json", error, StringComparison.Ordinal);
        Assert.Contains("it states no version", error, StringComparison.Ordinal);
        Assert.Contains("kronikol4j merge", error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_shard_saved_as_utf_16_or_with_a_byte_order_mark_is_a_report()
    {
        var json = File.ReadAllText(Path.Combine(_fixtures, "all-passing.mergeable.json"));
        File.WriteAllText(At("in/a.json"), json, Encoding.Unicode);
        File.WriteAllText(At("in/b.json"), json, Encoding.BigEndianUnicode);
        File.WriteAllText(At("in/c.json"), json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        Assert.Equal([At("in/a.json"), At("in/b.json"), At("in/c.json")], Sweep(Path.Combine(_dir, "in")).Files);
    }

    /// <summary>
    /// A report without the mergeable data is a report: leaving it would drop a shard whose run was set up wrong. Either version
    /// tells it, whatever the order of its keys.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("""{ "features": [], "formatVersion": 1, "startTime": "2026-01-01T10:00:00Z" }""")]
    [InlineData("""{ "features": [], "kronikolVersion": "3.0.60", "startTime": "2026-01-01T10:00:00Z" }""")]
    public void A_report_that_cannot_be_merged_still_fails_the_merge_with_the_reason(string? json)
    {
        Shard();
        File.WriteAllText(At("in/payments/Payments.json"), json ?? File.ReadAllText(Path.Combine(_fixtures, "TestRunReport.pin.json")));

        var (exit, _, error) = Merge(Path.Combine(_dir, "in"));

        Assert.Equal(1, exit);
        Assert.Contains("GenerateMergeableData", error, StringComparison.Ordinal);
    }

    // ---- what a run writes

    /// <summary>
    /// Every file a run writes is its data file or is left, whatever the options: a new output that opens as a report does, or one
    /// a sweep takes for a shard, fails here and not in somebody's pipeline.
    /// </summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    public void A_sweep_of_what_a_run_wrote_reads_its_data_file_alone(bool failing, bool compressed, bool ownNames)
    {
        var attached = At("source/contract.json");
        File.WriteAllText(attached, """{ "openapi": "3.1.0" }""");
        var folder = Path.Combine(_dir, "in", "Reports");
        var options = new ReportConfigurationOptions();
        // Every output there is a switch for, and JSON for each that has a format, so one that is added later is written here too.
        foreach (var option in typeof(ReportConfigurationOptions).GetProperties().Where(p => p.CanWrite))
        {
            if (option.PropertyType == typeof(bool) && option.Name.StartsWith("Generate", StringComparison.Ordinal))
                option.SetValue(options, true);
            else if (option.PropertyType == typeof(DataFormat))
                option.SetValue(options, DataFormat.Json);
        }
        options.ReportsFolderPath = folder;
        options.CompressTestRunReport = compressed;
        options.WriteCiSummary = true;
        options.DiagnosticMode = true;
        options.HistoryFilePath = Path.Combine(_dir, "ledger.jsonl");
        if (ownNames)
            (options.HtmlTestRunReportFileName, options.YamlSpecificationsFileName) = ("Orders", "OrdersSpecs");
        var start = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);
        ReportGenerator.CreateStandardReportsWithDiagramsInEnvironment(
            [new Feature { DisplayName = "Orders", Scenarios = [new Scenario
            {
                Id = "s1", DisplayName = "Place an order", Result = failing ? ExecutionResult.Failed : ExecutionResult.Passed,
                Duration = TimeSpan.FromSeconds(1), Attachments = [new FileAttachment("contract", attached)]
            }] }],
            start, start.AddSeconds(5), options, environment: null, _ => null);

        var written = Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories).Select(Path.GetFileName).ToArray();
        // The run wrote what the fact is about, so an option renamed or switched off cannot pass it by writing nothing.
        Assert.Contains(ownNames ? "OrdersSpecs.json" : "Specifications.json", written);
        Assert.Contains("contract.json", written);
        Assert.Contains("service.json", written);
        Assert.Contains("ctrf-report.json", written);
        Assert.Contains("History.run.json", written);

        var (files, error) = Sweep(Path.Combine(_dir, "in"));

        Assert.True(files.Count == 1, string.Join(", ", files) + " | " + error);
        Assert.Equal((ownNames ? "Orders" : "TestRunReport") + (compressed ? ".krkl" : ".json"), Path.GetFileName(files[0]));
        // And the rest is known for what a run writes: nobody is told that one of them may be a shard, or is somebody else's.
        Assert.StartsWith("skipped ", error, StringComparison.Ordinal);
        Assert.Single(error.Trim().Split('\n'));

        // Nor by a pattern, which finds the pages and the digests as well, where no manifest says whose they are: an older
        // Kronikol wrote none. A failing run's specifications are empty and go with it, as nothing says what they were then.
        File.Delete(Path.Combine(folder, RunManifest.FileName));
        File.Delete(Path.Combine(folder, "OrdersSpecs.json"));
        var pattern = Sweep(Path.Combine(folder, "*"));
        Assert.Equal(files, pattern.Files);
        Assert.Contains("CLAUDE.md", pattern.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("damaged", pattern.Error, StringComparison.Ordinal);
    }

    /// <summary>What a merge writes beside its report is its data file or is left, too.</summary>
    [Fact]
    public void A_sweep_of_what_a_merge_wrote_reads_its_data_file_alone()
    {
        var shard = Shard();
        var output = Path.Combine(_dir, "merged", "Combined.html");
        Assert.Equal(0, MergeCommand.Run([shard, "-o", output, "--schema"], new StringWriter(), new StringWriter(), _ => null));

        var (files, _) = Sweep(Path.Combine(_dir, "merged"));
        var pattern = Sweep(Path.Combine(_dir, "merged", "*"));

        Assert.Equal([Path.Combine(_dir, "merged", "Combined.json")], files);
        Assert.Equal(files, pattern.Files);
        Assert.DoesNotContain("damaged", pattern.Error, StringComparison.Ordinal);
    }

    // ---- globs, names and folders

    /// <summary>A pattern is a sweep the user shaped, not a file the user named.</summary>
    [Fact]
    public void A_pattern_reads_the_reports_it_matches()
    {
        var shard = Shard();
        File.WriteAllText(At("in/orders/TestRunReport.html"), "<!doctype html>");
        File.WriteAllText(At("in/orders/Run.json"), """{ "runManifestVersion": 1 }""");
        File.WriteAllText(At("in/orders/stray.json"), "{}");

        var (files, error) = Sweep(Path.Combine(_dir, "in", "orders", "*"));

        Assert.Equal([shard], files);
        Assert.Contains("left 2 files that are no Kronikol report: ", error, StringComparison.Ordinal);
        Assert.Contains("stray.json", error, StringComparison.Ordinal);
        // The page holds no JSON either, and nobody would take it for a shard that was damaged.
        Assert.Contains("TestRunReport.html", error, StringComparison.Ordinal);
        Assert.DoesNotContain("damaged", error, StringComparison.Ordinal);
    }

    /// <summary>Only a folder is reserved. A shard that has the name of one was dropped without a word, and the others merged.</summary>
    [Theory]
    [InlineData("baseline")]
    [InlineData("runs")]
    [InlineData("Attachments")]
    public void A_shard_whose_own_name_is_that_of_a_reserved_folder_is_read(string name)
    {
        Shard("in/" + name);
        Shard("in/candidate", "failing-with-steps.mergeable.json");

        var (files, error) = Sweep(Path.Combine(_dir, "in", "*"));

        Assert.Equal(new[] { At("in/" + name), At("in/candidate") }.Order(StringComparer.Ordinal), files.Order(StringComparer.Ordinal));
        Assert.Equal("", error);
    }

    /// <summary>A pattern gives files. The folders it matches as well may hold shards, and a shell that expands it would have named them.</summary>
    [Fact]
    public void A_pattern_that_matches_folders_too_says_that_it_left_them()
    {
        Shard("in/orders.json");
        Shard("in/payments/TestRunReport.json", "failing-with-steps.mergeable.json");
        Shard("in/runs/gh_1_1/TestRunReport.json");

        var (exit, _, error) = Merge(Path.Combine(_dir, "in", "*"));

        var said = $"left 1 folder that {Path.Combine(_dir, "in", "*")} matches, as a pattern gives files alone (pass the folder above it, which is searched recursively): {Path.Combine(_dir, "in", "payments")}";
        Assert.True(exit == 0, error);
        Assert.Equal(said, error.Trim());
        Assert.Contains(MergeableReportReader.ReadFile(Path.Combine(_dir, "out", "Combined.json")).Diagnostics, d => d.Message == "The merge " + said);
    }

    /// <summary>
    /// A shard that was asked for and is not there: a download that failed, a job that wrote no report. The merged report reads as
    /// the whole run without it, and the line on stderr, where there was one, is in a log its reader does not see.
    /// </summary>
    [Theory]
    [InlineData("in/payments", null, "No files matched: ")]
    [InlineData("in/payments/Reports", null, "Input not found: ")]
    [InlineData("in/payments/*.krkl", "in/payments/readme.txt", "No files matched: ")]
    [InlineData("in/payments", "in/payments/readme.txt", "found no report in ")]
    [InlineData("in/payments", "in/payments/openapi.json", "found no report in ")]
    [InlineData("in/payments/*.json", "in/payments/openapi.json", "found no report in ")]
    public void An_input_that_held_no_report_is_said_in_the_merged_report_too(string input, string? holds, string said)
    {
        Shard();
        if (holds is not null)
            File.WriteAllText(At(holds), "{}");
        input = Path.Combine(_dir, input.Replace('/', Path.DirectorySeparatorChar));

        var (exit, _, error) = Merge(Path.Combine(_dir, "in", "orders"), input);

        Assert.True(exit == 0, error);
        Assert.Contains(said + input, error, StringComparison.Ordinal);
        Assert.Contains(MergeableReportReader.ReadFile(Path.Combine(_dir, "out", "Combined.json")).Diagnostics, d => d.Message == "The merge found no report in " + input);
    }

    /// <summary>One line says why an input held none, and where nothing did, the merge's own answer says it.</summary>
    [Fact]
    public void An_input_whose_report_may_be_damaged_is_said_once()
    {
        Shard();
        File.WriteAllText(At("in/payments/Payments.json"), "");

        var beside = Merge(Path.Combine(_dir, "in", "orders"), Path.Combine(_dir, "in", "payments"));
        var inTheReport = MergeableReportReader.ReadFile(Path.Combine(_dir, "out", "Combined.json")).Diagnostics;
        var alone = Merge(Path.Combine(_dir, "in", "payments"));

        Assert.Equal(0, beside.Exit);
        Assert.DoesNotContain("found no report in", beside.Error, StringComparison.Ordinal);
        Assert.Contains("may be a shard that was damaged", beside.Error, StringComparison.Ordinal);
        Assert.Contains("may be a shard that was damaged", Assert.Single(inTheReport).Message, StringComparison.Ordinal);
        Assert.Equal(1, alone.Exit);
        Assert.DoesNotContain("found no report in", alone.Error, StringComparison.Ordinal);
        Assert.Contains("No report to merge", alone.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// A run's folder with everything but its data file, as an upload leaves it that names the file as it was called before 5.0. The
    /// merge said that it had skipped what stands beside a report, and no more. A report there under another name is the run's.
    /// </summary>
    [Theory]
    [InlineData("TestRunReport.krkl", null, true)]
    [InlineData("Payments.krkl", null, true)]
    [InlineData("TestRunReport.krkl", "in/payments/payments-shard.json", false)]
    [InlineData("TestRunReport.html", null, false)]
    public void A_run_whose_report_is_not_there_is_named(string listed, string? shard, bool named)
    {
        Shard();
        new RunManifest { Run = "r", Files = [listed, "service.json"] }.Write(Path.GetDirectoryName(At("in/payments/x"))!);
        if (shard is not null)
            Shard(shard, "failing-with-steps.mergeable.json");

        var (exit, _, error) = Merge(Path.Combine(_dir, "in"));

        var said = $"found 1 run without its report, which its Run.json lists: {At("in/payments/" + listed)}";
        Assert.True(exit == 0, error);
        Assert.Equal(named, error.Contains(said, StringComparison.Ordinal));
        Assert.Equal(named, error.Contains("without", StringComparison.Ordinal));
        Assert.Equal(named, MergeableReportReader.ReadFile(Path.Combine(_dir, "out", "Combined.json")).Diagnostics.Any(d => d.Message == "The merge " + said));
    }

    /// <summary>A pattern finds the manifest and not the report it lists, which is there all the same: <c>*.json</c>, say, since a run writes a <c>.krkl</c>.</summary>
    [Fact]
    public void A_run_whose_report_the_pattern_does_not_match_is_not_said_to_be_without_one()
    {
        Shard();
        Compressed("in/payments/TestRunReport.krkl");
        new RunManifest { Run = "r", Files = ["TestRunReport.krkl"] }.Write(Path.Combine(_dir, "in", "payments"));
        var pattern = Path.Combine(_dir, "in", "payments", "*.json");
        var error = new StringWriter();

        MergeCommand.ResolveInputFiles([Path.Combine(_dir, "in", "orders"), pattern], error);

        Assert.DoesNotContain("without its report", error.ToString(), StringComparison.Ordinal);
        Assert.Contains("found no report in " + pattern, error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>The schema beside a report has its name, and no report is one. A suite called Orders.Schema has a data file that ends like one.</summary>
    [Fact]
    public void A_report_that_is_called_as_a_schema_is_read_and_a_schema_is_not()
    {
        var shard = Shard("in/Orders.Schema.json");
        File.WriteAllText(At("in/Payments.schema.json"), """{ "$schema": "https://json-schema.org/draft/2020-12/schema", "properties": { "features": {}, "formatVersion": {} } }""");
        var error = new StringWriter();

        Assert.Equal([shard], Sweep(Path.Combine(_dir, "in")).Files);
        Assert.Equal("", Sweep(Path.Combine(_dir, "in")).Error);
        // As a shell that expands *.json gives them.
        Assert.Equal([shard], MergeCommand.ResolveInputFiles([shard, At("in/Payments.schema.json")], error));
        Assert.Equal("skipped 1 file Kronikol writes beside a report (Payments.schema.json)", error.ToString().Trim());
    }

    /// <summary>A file the shell did not expand for: PowerShell and cmd hand the pattern on, and it names folders.</summary>
    [Fact]
    public void A_pattern_that_matches_folders_alone_says_to_pass_the_folder_above_them()
    {
        Shard();

        var (exit, _, error) = Merge(Path.Combine(_dir, "in", "*"));

        Assert.Equal(1, exit);
        Assert.Contains("it matches folders; pass the folder above them", error, StringComparison.Ordinal);
    }

    /// <summary>The schema a merge is asked for goes beside its data file, under a name that a shard may have.</summary>
    [Fact]
    public void A_merge_writes_no_schema_over_a_shard()
    {
        var shard = Shard("in/Orders.schema.json");
        var before = File.ReadAllBytes(shard);
        var error = new StringWriter();

        var exit = MergeCommand.Run([Path.Combine(_dir, "in"), "--schema", "-o", Path.Combine(_dir, "in", "Orders.html")], new StringWriter(), error, _ => null);

        Assert.Equal(2, exit);
        Assert.Contains($"the schema would be written to {shard}, which is one of the inputs", error.ToString(), StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(shard));
    }

    [Fact]
    public void A_file_named_that_is_no_report_is_refused_for_what_it_is()
    {
        File.WriteAllText(At("in/Specifications.json"), """{ "title": "S", "features": [] }""");

        var (exit, _, error) = Merge(At("in/Specifications.json"));

        Assert.Equal(1, exit);
        Assert.Contains("Not a recognised Kronikol test-run report", error, StringComparison.Ordinal);
        Assert.DoesNotContain("GenerateMergeableData", error, StringComparison.Ordinal);
        Assert.DoesNotContain("kronikol4j", error, StringComparison.Ordinal);
    }

    /// <summary>Only the two forms of one report are one: three files a pattern matches are three shards, whatever stands after the last dot.</summary>
    [Fact]
    public void Shards_told_apart_by_their_last_extension_are_all_read()
    {
        for (var i = 1; i <= 3; i++)
            Shard($"in/TestRunReport.json.{i}");

        Assert.Equal(3, Sweep(Path.Combine(_dir, "in", "TestRunReport.json.*")).Files.Count);
    }

    /// <summary>Two folders whose names differ in case are two folders here, and one was lost.</summary>
    [Fact]
    public void Folders_whose_names_differ_in_case_are_two_on_linux()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the file system tells the two names apart on Linux alone");
        Shard("in/Linux/TestRunReport.json");
        Shard("in/linux/TestRunReport.json");

        Assert.Equal(2, Sweep(Path.Combine(_dir, "in")).Files.Count);
    }

    [Fact]
    public void A_pattern_with_a_wildcard_folder_says_to_pass_the_folder()
    {
        Shard();

        var (exit, _, error) = Merge(Path.Combine(_dir, "in", "*", "TestRunReport.json"));

        Assert.Equal(1, exit);
        Assert.Contains("only the last part of a path may hold a wildcard", error, StringComparison.Ordinal);
        Assert.DoesNotContain("GenerateMergeableData", error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_folder_without_a_report_says_what_was_looked_for()
    {
        File.WriteAllText(At("in/appsettings.json"), "{}");

        var (exit, _, error) = Merge(Path.Combine(_dir, "in"));

        Assert.Equal(1, exit);
        Assert.Contains("No report to merge", error, StringComparison.Ordinal);
        Assert.Contains("appsettings.json", error, StringComparison.Ordinal);
    }

    /// <summary>
    /// A shard in a folder of the user's own that has a reserved name was dropped without a word. Beside a report the folder is
    /// the run's own, and nothing is said of it.
    /// </summary>
    [Theory]
    [InlineData("runs")]
    [InlineData("baseline")]
    [InlineData("attachments")]
    public void A_report_left_in_a_reserved_folder_with_no_report_beside_it_is_named(string reserved)
    {
        Shard();
        Shard($"in/{reserved}/payments/TestRunReport.json", "failing-with-steps.mergeable.json");

        var (exit, output, error) = Merge(Path.Combine(_dir, "in"));

        Assert.Equal(0, exit);
        Assert.Contains("Merging 1 report file(s):", output, StringComparison.Ordinal);
        var said = $"left 1 file under {reserved}/, which a merge never searches (name the file or its folder to merge it): {At($"in/{reserved}/payments/TestRunReport.json")}";
        Assert.Contains(said, error, StringComparison.Ordinal);
        Assert.Contains(MergeableReportReader.ReadFile(Path.Combine(_dir, "out", "Combined.json")).Diagnostics, d => d.Message == "The merge " + said);
    }

    /// <summary>A run's folder whose own report is not there: an upload that knew the data file by its old name leaves everything else.</summary>
    [Fact]
    public void A_report_kept_beside_a_run_whose_own_is_missing_is_named()
    {
        Shard();
        Shard("in/payments/runs/gh_1_1/TestRunReport.json", "failing-with-steps.mergeable.json");
        new RunManifest { Run = "gh:2:1", Files = ["TestRunReport.html", "TestRunReport.krkl"] }.Write(Path.Combine(_dir, "in", "payments"));

        var (files, error) = Sweep(Path.Combine(_dir, "in"));

        Assert.Single(files);
        Assert.Contains($"left 1 file under runs/, which a merge never searches (name the file or its folder to merge it): {At("in/payments/runs/gh_1_1/TestRunReport.json")}", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("runs/gh_1_1", "in")]
    [InlineData("baseline", "in")]
    [InlineData("runs/gh_1_1", "in/orders")]
    [InlineData("baseline", "in/orders/")]
    public void A_report_in_a_runs_own_folder_is_left_without_a_word(string reserved, string input)
    {
        Shard();
        Shard($"in/orders/{reserved}/TestRunReport.json", "failing-with-steps.mergeable.json");

        var (files, error) = Sweep(Path.Combine(_dir, input.Replace('/', Path.DirectorySeparatorChar)));

        Assert.Single(files);
        Assert.Equal("", error);
    }

    /// <summary>What may have been a shard is named there as it is anywhere else.</summary>
    [Fact]
    public void A_file_that_holds_no_json_in_a_reserved_folder_with_no_report_beside_it_is_named()
    {
        Shard();
        File.WriteAllText(At("in/baseline/Payments.json"), "");

        var (files, error) = Sweep(Path.Combine(_dir, "in"));

        Assert.Single(files);
        Assert.Equal($"left 1 file under baseline/, which a merge never searches (name the file or its folder to merge it): {At("in/baseline/Payments.json")}", error.Trim());
    }

    /// <summary>Only a report is missed there: an artifact of nothing but attachments, say, has no report beside it and none in it.</summary>
    [Theory]
    [InlineData("attachments/openapi.json")]
    [InlineData("runs/notes.json")]
    [InlineData("baseline/Specifications.json")]
    [InlineData("baseline/Specifications.json", "")]
    [InlineData("attachments/response.json", "")]
    public void What_is_no_report_in_a_reserved_folder_is_left_without_a_word(string relative, string content = """{ "openapi": "3.1.0" }""")
    {
        Shard();
        File.WriteAllText(At("in/evidence/" + relative), content);

        var (files, error) = Sweep(Path.Combine(_dir, "in"));

        Assert.Single(files);
        Assert.Equal("", error);
    }

    /// <summary>Whoever does what the merge said is not told it again.</summary>
    [Fact]
    public void A_report_left_in_a_reserved_folder_and_then_given_is_not_said_to_be_left()
    {
        Shard();
        Shard("in/runs/payments/TestRunReport.json", "failing-with-steps.mergeable.json");
        var error = new StringWriter();

        var files = MergeCommand.ResolveInputFiles([Path.Combine(_dir, "in"), Path.Combine(_dir, "in", "runs", "payments")], error);

        Assert.Equal(2, files.Count);
        Assert.Equal("", error.ToString());
    }

    /// <summary>A link beside the folder leads to its shards, and they have been read through it.</summary>
    [Fact]
    public void A_report_in_a_reserved_folder_that_a_link_leads_to_is_not_said_to_be_left()
    {
        Shard("in/runs/payments/TestRunReport.json");
        Shard("in/runs/orders/TestRunReport.json");
        Link("in/payments", Path.Combine(_dir, "in", "runs", "payments"));

        var (files, error) = Sweep(Path.Combine(_dir, "in"));

        Assert.Equal([Path.Combine(_dir, "in", "payments", "TestRunReport.json")], files);
        Assert.Equal($"left 1 file under runs/, which a merge never searches (name the file or its folder to merge it): {At("in/runs/orders/TestRunReport.json")}", error.Trim());
    }

    /// <summary>A link to a folder. Windows lets anybody make a junction, and a symbolic link only an administrator.</summary>
    private void Link(string relative, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(At(relative), target);
            return;
        }

        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd", ["/c", "mklink", "/J", At(relative), target])
            { RedirectStandardOutput = true, UseShellExecute = false })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    // ---- counted once

    private static string Timed(string seconds) =>
        """{ "formatVersion": 1, "kronikolVersion": "5.35.2", "mergeableFormatVersion": 1, "startTime": "2026-01-01T10:00:00Z", "endTime": "2026-01-01T10:01:00Z", "features": [ { "name": "Orders", "scenarios": [ { "id": "s1", "name": "Pays", "result": "Passed", "durationSeconds": SECONDS } ] } ] }"""
            .Replace("SECONDS", seconds, StringComparison.Ordinal);

    /// <summary>
    /// A file an older version merged has some durations a tick short of its shards', as those versions read them, and one it merged
    /// twice can have them two short. It is still a copy of them: compared to the tick, as 5.36.5 and 5.37.0 did, one scenario in
    /// nineteen was counted twice.
    /// </summary>
    [Theory]
    [InlineData("0.0009791", "0.000979")]
    [InlineData("0.3179662", "0.3179661")]
    [InlineData("0.3179662", "0.317966")]
    public void A_previous_merge_by_an_older_version_is_still_told_as_a_copy(string ran, string merged)
    {
        // What those versions did with it, so that the figures above are theirs.
        var cut = TimeSpan.FromSeconds(double.Parse(ran, CultureInfo.InvariantCulture)).TotalSeconds;
        Assert.Contains(double.Parse(merged, CultureInfo.InvariantCulture), new[] { cut, TimeSpan.FromSeconds(cut).TotalSeconds });
        File.WriteAllText(At("in/orders/TestRunReport.json"), Timed(ran));
        File.WriteAllText(At("in/merged/TestRunReport.json"), Timed(merged));

        Assert.Single(MergeableReportRenderer.MergeFiles(Sweep(Path.Combine(_dir, "in")).Files).Features.Single().Scenarios);
    }

    /// <summary>Two runs of one scenario are two, and a duration is most of what tells them apart.</summary>
    [Fact]
    public void Two_runs_of_a_scenario_that_took_almost_as_long_are_still_two()
    {
        File.WriteAllText(At("in/first/TestRunReport.json"), Timed("0.3179662"));
        File.WriteAllText(At("in/second/TestRunReport.json"), Timed("0.3179672"));

        Assert.Equal(2, MergeableReportRenderer.MergeFiles(Sweep(Path.Combine(_dir, "in")).Files).Features.Single().Scenarios.Length);
    }

    /// <summary>A time in milliseconds where a duration belongs ended the merge in a stack trace, once every duration was added up.</summary>
    [Theory]
    [InlineData("1.7672616E+12")]
    [InlineData("1E+300")]
    public void A_duration_no_run_can_have_is_refused_with_the_file_s_name(string seconds)
    {
        Shard();
        File.WriteAllText(At("in/payments/TestRunReport.json"), Timed(seconds));

        var (exit, _, error) = Merge(Path.Combine(_dir, "in"));

        Assert.Equal(1, exit);
        Assert.Contains($"{At("in/payments/TestRunReport.json")}: A durationSeconds of {double.Parse(seconds, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)} is longer than any duration can be", error, StringComparison.Ordinal);
    }

    /// <summary>A previous merge left beside its shards is counted once, whatever a scenario lasted: 0.3179662 s came back a tick short.</summary>
    [Fact]
    public void A_previous_merge_swept_with_its_shards_adds_no_scenario()
    {
        var shard = Shard();
        var json = File.ReadAllText(shard);
        var first = json.IndexOf("\"durationSeconds\": ", StringComparison.Ordinal);
        var end = json.IndexOfAny([',', '\n', '\r'], first);
        File.WriteAllText(shard, json[..first] + "\"durationSeconds\": 0.3179662" + json[end..]);
        Assert.Equal(0, MergeCommand.Run([Path.Combine(_dir, "in"), "-o", Path.Combine(_dir, "in", "merged", "Combined.html")], new StringWriter(), new StringWriter(), _ => null));

        var (exit, output, error) = Merge(Path.Combine(_dir, "in"));

        Assert.True(exit == 0, error);
        Assert.Contains("Merging 2 report file(s):", output, StringComparison.Ordinal);
        Assert.Equal(
            MergeableReportReader.ReadFile(shard).Features.Sum(f => f.Scenarios.Length),
            MergeableReportReader.ReadFile(Path.Combine(_dir, "out", "Combined.json")).Features.Sum(f => f.Scenarios.Length));
    }

    [Fact]
    public void A_duration_reads_back_to_the_tick()
    {
        var random = new Random(154);
        var ticks = Enumerable.Range(0, 2000).Select(i => i < 1000 ? random.NextInt64(1, TimeSpan.TicksPerSecond) : random.NextInt64(1, 100 * TimeSpan.TicksPerHour)).Append(3_179_662).ToArray();
        var start = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);
        var json = ReportGenerator.GenerateMergeableReportJson(
            [new Feature { DisplayName = "F", Scenarios = ticks.Select((t, i) => new Scenario
            {
                Id = "s" + i, DisplayName = "S" + i, Result = ExecutionResult.Passed, Duration = TimeSpan.FromTicks(t),
                Steps = [new ScenarioStep { Keyword = "Given", Text = "a step", Duration = TimeSpan.FromTicks(t) }]
            }).ToArray() }],
            start, start.AddMinutes(1), Array.Empty<string>().ToLookup(x => x), [], internalFlowSegmentData: null, wholeTestFlow: null,
            WholeTestFlowVisualization.None, ciMetadata: null);

        var read = MergeableReportReader.Parse(json).Features.Single().Scenarios.ToDictionary(s => s.Id);

        for (var i = 0; i < ticks.Length; i++)
        {
            Assert.Equal(ticks[i], read["s" + i].Duration!.Value.Ticks);
            Assert.Equal(ticks[i], read["s" + i].Steps!.Single().Duration!.Value.Ticks);
        }
    }
}
