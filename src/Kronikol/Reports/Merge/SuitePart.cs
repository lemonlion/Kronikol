namespace Kronikol.Reports.Merge;

/// <summary>
/// One suite of a merged report that holds several (#152, plans/MERGED_SUITES_PLAN.md 5.1): what the root of a data file says of the run
/// it is, said of that suite's part. The parts need not be of one run. Off CI each project's process is a run of its own, and a pipeline that
/// tests what a change affects merges the other projects' last reports: read by the other's ids, a project's own last run went missing
/// from its past, and a test that had just broken passed the gate.
/// </summary>
/// <param name="Suite">The suite, or null for the reports that named none.</param>
/// <param name="StartTime">When the first of its reports began.</param>
/// <param name="EndTime">When the last of them ended.</param>
/// <param name="CiMetadata">The CI run they are from; null off CI.</param>
/// <param name="RunIds">The ids its runs are recorded under, the newest last, as <see cref="MergeableReport.RunIds"/> has every suite's.</param>
/// <param name="ExpectedTests">How many tests the suite has, as its runs said (<see cref="ReportConfigurationOptions.ExpectedTestCount"/>), which is how a
/// merge knows that it lacks one of the suite's shards; null where none said (#153).</param>
internal sealed record SuitePart(string? Suite, DateTime StartTime, DateTime EndTime, CiMetadata? CiMetadata, IReadOnlyList<string> RunIds, int? ExpectedTests = null);
