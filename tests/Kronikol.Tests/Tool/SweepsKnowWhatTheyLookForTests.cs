using System.Text;
using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tool;

namespace Kronikol.Tests.Tool;

/// <summary>
/// The verbs beside <c>merge</c> that look through a folder know what they look for, and leave the rest (#154): a CTRF document,
/// an Allure result, the one report of a <c>baseline/</c> folder, a capture. Each took whatever had the right ending, and one
/// file of another kind stopped it, or was read as something it was not.
/// </summary>
[Collection("DiagramsFetcher")]
public class SweepsKnowWhatTheyLookForTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-sweeps").FullName;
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

    private string Write(string relative, string content)
    {
        File.WriteAllText(At(relative), content);
        return At(relative);
    }

    private string Report(string relative, string fixture = "all-passing.mergeable.json")
    {
        File.Copy(Path.Combine(_fixtures, fixture), At(relative));
        return At(relative);
    }

    private static (int Exit, string Output, string Error) Run(params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = Commands.Dispatch(args, output, error);
        return (exit, output.ToString(), error.ToString());
    }

    // ---- history import --from-ctrf

    private static string Ctrf(string name = "Pays", long start = 1767261600000) =>
        $$"""{ "reportFormat": "CTRF", "results": { "tool": { "name": "t" }, "summary": { "start": {{start}}, "stop": {{start + 5000}} }, "tests": [ { "name": "{{name}}", "status": "passed", "duration": 5 } ] } }""";

    private (int Exit, string Output, string Error) Import(string format, string input = "in") =>
        Run("history", "import", Path.Combine(_dir, input), format, "--history", Path.Combine(_dir, "ledger.jsonl"));

    /// <summary>What stands in a folder of CI artifacts before the document: each ended the import of it, the last two with a stack trace.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("{}\n{}\n")]
    [InlineData("<html>404</html>")]
    [InlineData("""{ "errors": [], "paths": {}, "results": [] }""")]
    [InlineData("""{ "results": { "tests": [ 1, 2 ] } }""")]
    public void An_import_of_ctrf_takes_the_document_behind_a_file_that_is_none(string stray)
    {
        Write("in/a-stray.json", stray);
        Write("in/reports/run.json", Ctrf());

        var (exit, output, error) = Import("--from-ctrf");

        Assert.True(exit == 0, error);
        Assert.Contains("1 run(s) imported, 0 already there, 0 failed", output, StringComparison.Ordinal);
    }

    /// <summary>JSON with a comment in it, or nested deeper than 64, is JSON, and nobody is told otherwise.</summary>
    [Fact]
    public void An_import_of_ctrf_says_nothing_of_json_of_another_kind()
    {
        Write("in/deep.json", string.Concat(Enumerable.Repeat("[", 100)) + new string(']', 100));
        Write("in/tsconfig.json", "/* a comment */\n{ \"compilerOptions\": { \"strict\": true, }, }");
        Write("in/ctrf-report.json", Ctrf());

        var (exit, _, error) = Import("--from-ctrf");

        Assert.Equal(0, exit);
        Assert.Equal("", error);
    }

    [Fact]
    public void An_import_of_ctrf_names_the_files_that_hold_no_json()
    {
        for (var i = 0; i < 7; i++)
            Write($"in/log{i}.json", "started\nstopped\n");
        Write("in/ctrf-report.json", Ctrf());

        var (exit, _, error) = Import("--from-ctrf");

        Assert.Equal(0, exit);
        Assert.Contains($"left 7 files that are not valid JSON: {At("in/log0.json")}, ", error, StringComparison.Ordinal);
        Assert.Contains("log4.json and 2 more", error, StringComparison.Ordinal);
    }

    /// <summary>
    /// A document that was cut is one that is missing. It is known by its name or by what is left of it, fails the import and is
    /// named, and the documents after it go in, as for a report that cannot be read.
    /// </summary>
    [Theory]
    [InlineData("in/a/ctrf-report.json", 4)]
    [InlineData("in/a/playwright.json", 60)]
    public void An_import_of_ctrf_fails_for_a_document_that_was_cut_and_takes_the_others(string relative, int length)
    {
        var damaged = Write(relative, Ctrf()[..length]);
        Write("in/b/ctrf-report.json", Ctrf());

        var (exit, output, error) = Import("--from-ctrf");

        Assert.Equal(1, exit);
        Assert.Contains($"Skipped {damaged}: ", error, StringComparison.Ordinal);
        Assert.Contains("1 run(s) imported, 0 already there, 1 failed", output, StringComparison.Ordinal);
    }

    /// <summary>A value of another kind than the format has, or a time in microseconds: the document is named, where the import ended in a stack trace.</summary>
    [Theory]
    [InlineData("\"Pays\"", "7")]
    [InlineData("\"stop\": 1767261605000", "\"stop\": 1767261605000000")]
    [InlineData("\"stop\": 1767261605000", "\"stop\": 1767261605000.5")]
    public void An_import_of_ctrf_names_a_document_with_a_value_it_cannot_read(string value, string other)
    {
        var odd = Write("in/a/ctrf-report.json", Ctrf().Replace(value, other, StringComparison.Ordinal));
        Write("in/b/ctrf-report.json", Ctrf());

        var (exit, output, error) = Import("--from-ctrf");

        Assert.Equal(1, exit);
        Assert.Contains($"Skipped {odd}: ", error, StringComparison.Ordinal);
        Assert.Contains("1 run(s) imported", output, StringComparison.Ordinal);
    }

    /// <summary>A document with something among its tests that is none is a CTRF document all the same, and was dropped without a word.</summary>
    [Fact]
    public void An_import_of_ctrf_names_a_document_with_a_test_that_is_none()
    {
        var odd = Write("in/a/ctrf-report.json", Ctrf().Replace("\"duration\": 5 }", "\"duration\": 5 }, null", StringComparison.Ordinal));
        Write("in/b/ctrf-report.json", Ctrf());

        var (exit, output, error) = Import("--from-ctrf");
        var alone = Import("--from-ctrf", Path.Combine("in", "a"));

        Assert.Equal(1, exit);
        Assert.Contains($"Skipped {odd}: ", error, StringComparison.Ordinal);
        Assert.Contains("1 run(s) imported, 0 already there, 1 failed", output, StringComparison.Ordinal);
        Assert.Contains($"Skipped {odd}: ", alone.Error, StringComparison.Ordinal);
    }

    /// <summary>What is named on the command line is read, and refused for what it is.</summary>
    [Fact]
    public void An_import_of_ctrf_given_a_file_that_is_no_json_fails()
    {
        Write("in/notes.json", "no json");

        var (exit, _, error) = Import("--from-ctrf", Path.Combine("in", "notes.json"));

        Assert.Equal(1, exit);
        Assert.Contains($"Skipped {At("in/notes.json")}: ", error, StringComparison.Ordinal);
    }

    // ---- history import --from-allure

    private const string Allure = """{ "uuid": "a", "historyId": "h1", "fullName": "Checkout.Pay", "name": "Pay", "status": "passed", "start": 1767261600000, "stop": 1767261601000 }""";

    /// <summary>Trivy, Semgrep and Sonar steps name a file like this too: a list ended in a stack trace, and an object was a scenario with no name.</summary>
    [Theory]
    [InlineData("[]")]
    [InlineData("""{ "errors": [], "results": [] }""")]
    [InlineData("""{ "name": "semgrep" }""")]
    [InlineData("// made by a script\n{ \"findings\": 0 }")]
    public void An_import_of_allure_leaves_a_result_file_of_another_tool(string stray)
    {
        Write("in/0-result.json", Allure);
        Write("in/semgrep-result.json", stray);

        var (exit, output, error) = Import("--from-allure");

        Assert.True(exit == 0, error);
        Assert.Contains("  1 scenarios", output, StringComparison.Ordinal);
        Assert.Contains($"left 1 file that is no Allure result: {At("in/semgrep-result.json")}", error, StringComparison.Ordinal);
    }

    /// <summary>The files are one run between them, so one that is damaged fails it. It was not said which one of thousands it was.</summary>
    [Fact]
    public void An_import_of_allure_names_the_result_that_is_damaged()
    {
        Write("in/0-result.json", Allure);
        var damaged = Write("in/1-result.json", Allure[..40]);

        var (exit, _, error) = Import("--from-allure");

        Assert.Equal(1, exit);
        Assert.Contains($"{damaged} is damaged, and a run is not imported without one of its tests.", error, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_dir, "ledger.jsonl")));
    }

    [Fact]
    public void An_import_of_allure_with_no_result_of_allures_says_that_it_found_none()
    {
        Write("in/semgrep-result.json", "{}");

        var (exit, _, error) = Import("--from-allure");

        Assert.Equal(2, exit);
        Assert.Contains("No Allure results found under the inputs", error, StringComparison.Ordinal);
    }

    // ---- query diff --baseline

    /// <summary>The run's own files stand in <c>baseline/</c> when a whole reports folder was copied there; one of them made two candidates.</summary>
    [Theory]
    [InlineData("OrdersSpecs.json", """{ "title": "S", "features": [] }""")]
    [InlineData("Specifications.json", "")]
    [InlineData("openapi.json", """{ "openapi": "3.1.0" }""")]
    public void A_baseline_folder_with_another_json_file_has_one_report(string name, string content)
    {
        var report = Report("in/Orders.json");
        Report("in/baseline/Orders.json");
        Write("in/baseline/" + name, content);

        var (exit, output, error) = Run("query", "diff", report, "--baseline");

        Assert.True(exit == 0, error);
        Assert.Contains("no change", output, StringComparison.Ordinal);
    }

    /// <summary>Where nothing there is known for a report, the one file there is read, and refused for what it is.</summary>
    [Fact]
    public void A_baseline_that_is_no_report_is_named()
    {
        var report = Report("in/Orders.json");
        Write("in/baseline/openapi.json", """{ "openapi": "3.1.0" }""");
        Write("in/baseline/Run.json", """{ "run": "gh:1:1" }""");
        Write("in/baseline/Orders.schema.json", "{}");

        var (exit, _, error) = Run("query", "diff", report, "--baseline");

        Assert.Equal(1, exit);
        Assert.Contains(Path.Combine("baseline", "openapi.json"), error, StringComparison.Ordinal);
    }

    /// <summary>A baseline that arrived empty is still the one there is, and reading it says what is wrong with it.</summary>
    [Fact]
    public void A_baseline_that_is_damaged_is_named()
    {
        var report = Report("in/Orders.json");
        Write("in/baseline/Orders.json", "");

        var (exit, _, error) = Run("query", "diff", report, "--baseline");

        Assert.Equal(1, exit);
        Assert.Contains(Path.Combine("baseline", "Orders.json"), error, StringComparison.Ordinal);
    }

    /// <summary>The baseline that was meant may be the one that arrived empty, so the other is not compared against without a word.</summary>
    [Fact]
    public void A_baseline_folder_with_a_report_and_a_file_that_may_have_been_one_says_so()
    {
        var report = Report("in/Orders.json");
        Write("in/baseline/Orders.json", "");
        Report("in/baseline/Payments.json", "failing-with-steps.mergeable.json");

        var (exit, _, error) = Run("query", "diff", report, "--baseline");

        Assert.Equal(2, exit);
        Assert.StartsWith($"Several files in {Path.Combine(_dir, "in", "baseline")} may be the baseline.", error, StringComparison.Ordinal);
        Assert.Contains("  " + At("in/baseline/Orders.json"), error, StringComparison.Ordinal);
        Assert.Contains("  " + At("in/baseline/Payments.json"), error, StringComparison.Ordinal);
    }

    /// <summary>A failing run writes its specifications empty, and says in its Run.json that it wrote them.</summary>
    [Fact]
    public void A_baseline_folder_with_a_failing_run_s_own_empty_file_has_one_report()
    {
        var report = Report("in/Orders.json");
        Report("in/baseline/Orders.json");
        Write("in/baseline/OrdersSpecs.json", "");
        new RunManifest { Run = "r", Files = ["Orders.json", "OrdersSpecs.json"] }.Write(Path.Combine(_dir, "in", "baseline"));

        var (exit, output, error) = Run("query", "diff", report, "--baseline");

        Assert.True(exit == 0, error);
        Assert.Contains("no change", output, StringComparison.Ordinal);
    }

    /// <summary>A report is one whatever it is called: the name of the copy a failed write leaves of Run.json, or a schema's ending.</summary>
    [Theory]
    [InlineData("run2.json")]
    [InlineData("service.json")]
    [InlineData("Orders.Schema.json")]
    public void A_baseline_is_found_whatever_it_is_called(string name)
    {
        var report = Report("in/Orders.json");
        Report("in/baseline/" + name);

        var (exit, output, error) = Run("query", "diff", report, "--baseline");

        Assert.True(exit == 0, error);
        Assert.Contains("no change", output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_baseline_folder_with_two_reports_says_so()
    {
        var report = Report("in/Orders.json");
        Report("in/baseline/Orders.json");
        Report("in/baseline/Payments.json", "failing-with-steps.mergeable.json");

        var (exit, _, error) = Run("query", "diff", report, "--baseline");

        Assert.Equal(2, exit);
        Assert.StartsWith($"Several files in {Path.Combine(_dir, "in", "baseline")} may be the baseline.", error, StringComparison.Ordinal);
        Assert.Contains("  " + At("in/baseline/Orders.json"), error, StringComparison.Ordinal);
        Assert.Contains("  " + At("in/baseline/Payments.json"), error, StringComparison.Ordinal);
    }

    // ---- ingest and export

    private string Capture(string relative)
    {
        var (request, response) = InteractionRecord.Pair("t1", "Places an order", "POST", "http://localhost:8081/orders", "Orders", "Test",
            requestTimestamp: new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero), responseTimestamp: new DateTimeOffset(2026, 12, 27, 10, 0, 1, TimeSpan.Zero));
        return Write(relative, request.ToJson() + "\n" + response.ToJson() + "\n");
    }

    /// <summary>What a run writes for its failures, and a ledger, as the code that writes them does.</summary>
    private static readonly Dictionary<string, string> Written = new(StringComparer.Ordinal)
    {
        ["Failures"] = """{"formatVersion":2,"kind":"header","kronikolVersion":"5.37.0","suite":"S","scenarios":4,"failures":1}""" + "\n" + """{"kind":"failure","address":"s0","stableId":"a1","scenario":"Pays"}""" + "\n",
        ["history"] = Kronikol.History.HistoryJson.HeaderLine("5.37.0") + "\n" + Kronikol.History.HistoryJson.RosterLine(Kronikol.History.HistoryRoster.Create("S", [new Kronikol.History.HistoryRosterEntry("id1", "Pays", "Orders", null)])) + "\n",
    };

    /// <summary>
    /// A run's failures and the history ledger are JSON lines too, and an ingest writes the first under its own output. Swept
    /// again, each line of them was a malformed record in the next report's diagnostics, and failed <c>--strict</c>.
    /// </summary>
    [Theory]
    [InlineData("ingest", "--strict", "-o")]
    [InlineData("export", "--dry-run", "--out")]
    public void A_sweep_for_captures_leaves_what_kronikol_writes_and_says_so(string verb, string option, string output)
    {
        Capture("in/calls.ndjson");
        foreach (var written in new[] { "in/Reports/Failures.jsonl", "in/Reports/Failures2.jsonl", "in/Reports/runs/local_1/Failures.jsonl", "in/.kronikol/history.jsonl" })
            Write(written, Written[written.Contains("history", StringComparison.Ordinal) ? "history" : "Failures"]);

        var (exit, said, error) = Run(verb, Path.Combine(_dir, "in"), option, output, Path.Combine(_dir, "out"));

        Assert.True(exit == 0, error);
        Assert.Contains("skipped 4 files Kronikol writes, which hold no captures (Failures.jsonl, Failures2.jsonl, history.jsonl)", error, StringComparison.Ordinal);
        Assert.DoesNotContain("malformed", said + error, StringComparison.Ordinal);
    }

    /// <summary>A capture may have one of those names. It is left for what it holds, and never for the name alone, or its calls were lost.</summary>
    [Theory]
    [InlineData("ingest", "in", "in/history.jsonl", "-o")]
    [InlineData("ingest", "in/*.jsonl", "in/Failures.jsonl", "-o")]
    [InlineData("export", "in", "in/Failures2.jsonl", "--out", "--dry-run")]
    public void A_capture_that_has_a_name_kronikol_writes_is_read(string verb, string input, string capture, string output, params string[] options)
    {
        Capture("in/orders.jsonl");
        Capture(capture);

        var (exit, said, error) = Run([verb, Path.Combine(_dir, input.Replace('/', Path.DirectorySeparatorChar)), output, Path.Combine(_dir, "out"), .. options]);

        Assert.True(exit == 0, error);
        Assert.DoesNotContain("skipped", error, StringComparison.Ordinal);
        Assert.Contains(verb == "ingest" ? "Ingesting 2 capture file(s):" : "2 span(s)", said + error, StringComparison.Ordinal);
    }

    /// <summary>Spans are looked for in the same way, and a file of them may have one of those names.</summary>
    [Fact]
    public void A_file_of_spans_that_has_a_name_kronikol_writes_is_read()
    {
        var calls = Capture("in/calls.ndjson");
        var spans = Write("in/spans/history.jsonl", """{"resourceSpans":[]}""" + "\n");

        var (exit, output, error) = Run("ingest", calls, "--spans", Path.Combine(_dir, "in", "spans"), "-o", Path.Combine(_dir, "out"));

        Assert.True(exit == 0, error);
        Assert.Contains($"  {spans}", output, StringComparison.Ordinal);
        Assert.DoesNotContain("skipped", error, StringComparison.Ordinal);
    }

    /// <summary>One line that is no call, a header say, does not make the capture under it a file of Kronikol's.</summary>
    [Fact]
    public void A_capture_with_one_of_those_names_is_known_by_any_line_of_it()
    {
        var capture = Capture("in/history.jsonl");
        File.WriteAllText(capture, "\n{ \"note\": \"started\" }\n" + File.ReadAllText(capture));

        var (exit, output, error) = Run("ingest", Path.Combine(_dir, "in"), "-o", Path.Combine(_dir, "out"));

        Assert.True(exit == 0, error);
        Assert.Contains($"  {capture}", output, StringComparison.Ordinal);
    }

    /// <summary>A pattern is a sweep the user shaped, and one that is named beside it is read after all.</summary>
    [Fact]
    public void A_pattern_for_captures_leaves_them_too_unless_one_is_named()
    {
        Capture("in/calls.jsonl");
        Write("in/Failures.jsonl", Written["Failures"]);
        // In other letters on a system that does not tell them apart, as it is one file there.
        var failures = Path.Combine(_dir, "in", OperatingSystem.IsWindows() ? "FAILURES.jsonl" : "Failures.jsonl");

        var pattern = Run("ingest", Path.Combine(_dir, "in", "*.jsonl"), "-o", Path.Combine(_dir, "out"));
        var both = Run("ingest", Path.Combine(_dir, "in", "*.jsonl"), failures, "-o", Path.Combine(_dir, "out"));

        Assert.True(pattern.Exit == 0, pattern.Error);
        Assert.Contains("Ingesting 1 capture file(s):", pattern.Output, StringComparison.Ordinal);
        Assert.Contains("skipped 1 file Kronikol writes, which holds no captures (Failures.jsonl)", pattern.Error, StringComparison.Ordinal);
        Assert.True(both.Exit == 0, both.Error);
        Assert.Contains("Ingesting 2 capture file(s):", both.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("skipped", both.Error, StringComparison.Ordinal);
    }

    /// <summary>Captures may stand where the report goes, and a file that is named is read whatever it is called.</summary>
    [Theory]
    [InlineData("in", "in/calls.ndjson")]
    [InlineData("in/Failures.jsonl", "in/Failures.jsonl")]
    public void A_capture_in_the_output_folder_or_with_one_of_those_names_is_read(string input, string capture)
    {
        Capture(capture);

        var (exit, output, error) = Run("ingest", At(input), "-o", Path.Combine(_dir, "in"));

        Assert.True(exit == 0, error);
        Assert.Contains($"  {At(capture)}", output, StringComparison.Ordinal);
        Assert.DoesNotContain("skipped", error, StringComparison.Ordinal);
    }

    // ---- what cannot be read

    /// <summary>A folder this user may not list is named as it was given, and not as Windows was asked about it.</summary>
    [Theory]
    [InlineData("merge", "in", "-o", "out/r.html")]
    [InlineData("history", "record", "in", "--history", "ledger.jsonl")]
    [InlineData("history", "import", "in", "--history", "ledger.jsonl")]
    [InlineData("history", "import", "in", "--from-ctrf", "--history", "ledger.jsonl")]
    [InlineData("history", "import", "in", "--from-allure", "--history", "ledger.jsonl")]
    [InlineData("ingest", "in", "-o", "out")]
    [InlineData("ingest", "in/locked/*.jsonl", "-o", "out")]
    [InlineData("merge", "in/locked/*.json", "-o", "out/r.html")]
    public void A_folder_that_may_not_be_listed_is_named_as_it_was_given(params string[] args)
    {
        var locked = Path.GetDirectoryName(At("in/locked/x"))!;
        using var _ = new RefusedListing(locked);

        var (exit, _, error) = Run([.. args.Select(a => a.StartsWith("in", StringComparison.Ordinal) && a != "ingest" || a is "out" or "out/r.html" or "ledger.jsonl" ? At(a) : a)]);

        Assert.InRange(exit, 1, 2);
        Assert.Contains($"'{locked}'", error, StringComparison.Ordinal);
        Assert.DoesNotContain(@"\\?\", error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_baseline_folder_that_may_not_be_listed_is_said()
    {
        var report = Report("in/Orders.json");
        var baseline = Path.GetDirectoryName(At("in/baseline/x"))!;
        using var _ = new RefusedListing(baseline);

        var (exit, _, error) = Run("query", "diff", report, "--baseline");

        Assert.Equal(2, exit);
        Assert.Contains("Could not look for a baseline: ", error, StringComparison.Ordinal);
        Assert.Contains(baseline, error, StringComparison.Ordinal);
    }

    /// <summary>No verb answers a file another process holds with a stack trace.</summary>
    [Fact]
    public void A_file_that_another_process_holds_is_one_line_with_its_name()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a file that is open elsewhere can be read on other systems");
        var capture = Capture("in/calls.ndjson");
        using var held = new FileStream(capture, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var (exit, _, error) = Run("ingest", capture, "-o", Path.Combine(_dir, "out"));

        Assert.Equal(1, exit);
        Assert.Contains(capture, error, StringComparison.Ordinal);
        Assert.StartsWith("kronikol ingest: ", error, StringComparison.Ordinal);
    }

    /// <summary>A folder this process may not list until it is disposed. The fact is skipped where every folder may be, as for root.</summary>
    private sealed class RefusedListing : IDisposable
    {
        private readonly string _folder;

        public RefusedListing(string folder)
        {
            _folder = folder;
            Set(refused: true);
            try
            {
                Directory.GetFileSystemEntries(folder);
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }

            Dispose();
            Assert.Skip("this process may list every folder (root)");
        }

        public void Dispose() => Set(refused: false);

        private void Set(bool refused)
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(_folder, refused ? UnixFileMode.None : UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                return;
            }

            var directory = new DirectoryInfo(_folder);
            var acl = directory.GetAccessControl();
            var rule = new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User!,
                System.Security.AccessControl.FileSystemRights.ListDirectory, System.Security.AccessControl.AccessControlType.Deny);
            if (refused)
                acl.AddAccessRule(rule);
            else
                acl.RemoveAccessRule(rule);
            directory.SetAccessControl(acl);
        }
    }
}
