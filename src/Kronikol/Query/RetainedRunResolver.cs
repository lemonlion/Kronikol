using System.Globalization;
using Kronikol.Reports;

namespace Kronikol.Query;

/// <summary>How <c>--run</c> ended against a reports directory.</summary>
internal enum RetainedRunOutcome
{
    /// <summary>One run answers to the name; its report is the one to read.</summary>
    Found,

    /// <summary>The name fits more than one run, or the directory could not be resolved; the refusal is written.</summary>
    Refused,

    /// <summary>No run kept here answers to the name. Every verb but <c>history</c> refuses; <c>history</c> asks the ledger.</summary>
    NotRetained
}

/// <summary>
/// <c>--run</c> against a reports directory (plans/EVIDENCE_SURVIVES_A_RERUN_PLAN.md §6.2): the newest run
/// is on top, the ones before it are under <c>runs/&lt;name&gt;/</c>, and each says what it is in its
/// <c>Run.json</c> - which is all this reads. The folder names are for people and shells; the id a run
/// answers to is the manifest's, and the folder name is accepted beside it because on CI two steps of one
/// workflow run share an id (F9) and the folder is then the only thing that tells them apart.
/// </summary>
internal static class RetainedRunResolver
{
    private sealed record Candidate(string Name, string Directory, RunManifest Manifest, bool OnTop);

    public static RetainedRunOutcome Resolve(string reportArgument, string wanted, TextWriter error, out string? report, out string? resolvedName)
    {
        report = null;
        resolvedName = null;
        // The directory the newest run is in: the argument, or - for a file, or a directory that holds the
        // reports directory somewhere beneath it - wherever the ordinary lookup lands. A directory with no
        // report on top but runs kept beneath it is a run in progress: the previous run has been moved to
        // runs/ and this one has not written yet, which is exactly when the run before is asked for.
        var lookup = new StringWriter();
        string directory;
        var refusedBefore = QueryCommand.RefusalSoFar;
        var found = QueryCommand.LookForReport(reportArgument, lookup);
        var topReport = found.Report;
        if (topReport is not null)
        {
            directory = Path.GetDirectoryName(Path.GetFullPath(topReport))!;
        }
        else if (Directory.Exists(reportArgument) && ReportFolders.RetainedRuns(Path.GetFullPath(reportArgument)).Count > 0)
        {
            // The lookup's refusal was a question asked on the way, not this call's: a directory of kept runs answers it.
            QueryCommand.RefusalSoFar = refusedBefore;
            directory = Path.GetFullPath(reportArgument);
        }
        else
        {
            error.Write(lookup.ToString());
            return RetainedRunOutcome.Refused;
        }

        var candidates = new List<Candidate>();
        if (RunManifest.TryRead(Path.Combine(directory, RunManifest.FileName)) is { } top)
            candidates.Add(new Candidate("(the newest run)", directory, top, OnTop: true));
        candidates.AddRange(ReportFolders.RetainedRuns(directory).Select(r => new Candidate(Path.GetFileName(r.Directory), r.Directory, r.Manifest, OnTop: false)));

        List<Candidate> matches;
        if (string.Equals(wanted, ReportHistory.LastFailedAlias, StringComparison.OrdinalIgnoreCase))
            matches = candidates.Where(c => c.Manifest.Failed > 0).Take(1).ToList();
        else if (string.Equals(wanted, ReportHistory.PreviousAlias, StringComparison.OrdinalIgnoreCase))
            matches = candidates.Where(c => !c.OnTop).Take(1).ToList();
        else
        {
            matches = candidates.Where(c => string.Equals(c.Manifest.Run, wanted, StringComparison.Ordinal) || !c.OnTop && string.Equals(c.Name, wanted, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0)
                matches = candidates.Where(c => c.Manifest.Run.Contains(wanted, StringComparison.OrdinalIgnoreCase) || !c.OnTop && c.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (matches.Count == 1)
        {
            var match = matches[0];
            // The folder for a kept run - two of them can share an id (F9) - and the id for the run on top.
            resolvedName = match.OnTop ? match.Manifest.Run : match.Name;
            report = match.OnTop ? topReport! : KeptReport(match.Directory, topReport, error);
            if (report is null)
                return RetainedRunOutcome.Refused;

            // What the lookup said is of the report on top, and this may be another run's; what it could not see is the same.
            if (found.Unlisted is { } unlisted)
                QueryCommand.Remark(error, unlisted);
            if (found.Below)
                QueryCommand.Remark(error, $"Reading {report}");
            return RetainedRunOutcome.Found;
        }

        if (matches.Count > 1)
        {
            QueryCommand.Refuse(error, RefusalKinds.Ambiguous, $"{matches.Count} runs kept under {directory} answer to {wanted} — name one by its folder:");
            foreach (var match in matches)
                error.WriteLine("  " + Describe(match));
            return RetainedRunOutcome.Refused;
        }

        return RetainedRunOutcome.NotRetained;
    }

    /// <summary>
    /// The report of a run kept in <paramref name="directory"/>: the file named as the one on top, as a <c>.krkl</c> or a
    /// <c>.json</c>, when that is there. A folder lookup finds a <c>.krkl</c> or a <c>TestRunReport.json</c> and nothing
    /// else, so a run with its own report name (<c>HtmlTestRunReportFileName</c>, or a merge's <c>-o</c>) answered every
    /// <c>--run</c> with "No TestRunReport.json under …runs/&lt;name&gt;", the previous-run line the run itself prints
    /// included; and until 5.2.7 so did a run 4.x kept as <c>Checkout.json</c> under the <c>Checkout.krkl</c> 5.0.0 writes.
    /// </summary>
    private static string? KeptReport(string directory, string? topReport, TextWriter error)
    {
        if (topReport is not null && Path.GetFileNameWithoutExtension(topReport) is { Length: > 0 } name
            && QueryCommand.Newer(Path.Combine(directory, name + ".krkl"), Path.Combine(directory, name + ".json"), error) is { } named)
            return named;
        return QueryCommand.ResolveReport(directory, error);
    }

    /// <summary>The refusal every verb but <c>history</c> gives for a run that is not kept: what is, and where its results still are.</summary>
    public static void RefuseNotRetained(string reportArgument, string wanted, TextWriter error)
    {
        var directory = Directory.Exists(reportArgument)
                        && (File.Exists(Path.Combine(reportArgument, "TestRunReport.json")) || File.Exists(Path.Combine(reportArgument, "TestRunReport.krkl")))
            ? Path.GetFullPath(reportArgument)
            : QueryCommand.ResolveReport(reportArgument, TextWriter.Null) is { } top ? Path.GetDirectoryName(Path.GetFullPath(top))! : reportArgument;
        var retained = ReportFolders.RetainedRuns(directory);
        QueryCommand.Refuse(error, RefusalKinds.NotFound, $"run {wanted} is not retained under {directory} (retained: {(retained.Count == 0 ? "none" : string.Join(", ", retained.Select(r => r.Manifest.Run)))}).");
        QueryCommand.Refuse(error, RefusalKinds.NotFound, $"The ledger still has its results, the stored text of each error included: kronikol query history --run {wanted}");
    }

    private static string Describe(Candidate candidate) =>
        $"{candidate.Name}  {candidate.Manifest.Run}  {candidate.Manifest.At.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)}  {candidate.Manifest.Scenarios} scenarios, {candidate.Manifest.Failed} failed";
}
