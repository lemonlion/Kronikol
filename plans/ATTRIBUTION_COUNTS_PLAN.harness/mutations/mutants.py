"""Puts every mutation behind one switch, so a single build runs them all: KR_MUT=M4 <facts>. No value set is the code as prototyped.
usage: mutants.py <root of a copy of the release's source>. Every old text must occur exactly once."""
import sys, pathlib
root = pathlib.Path(sys.argv[1]) / "src/Kronikol"

def edit(rel, pairs):
    path = root / rel
    text = path.read_bytes().decode("utf-8")
    for old, new in pairs:
        n = text.count(old)
        if n != 1:
            sys.exit(f"{rel}: expected one occurrence, found {n}: {old[:100]!r}")
        text = text.replace(old, new)
    path.write_bytes(text.encode("utf-8"))

(root / "Ingestion/Mut.cs").write_text(
    "namespace Kronikol;\n\ninternal static class Mut\n{\n    private static readonly string? On = Environment.GetEnvironmentVariable(\"KR_MUT\");\n"
    "    public static bool Is(string mutation) => On == mutation;\n}\n", encoding="utf-8")

edit("Ingestion/TestsInFlight.cs", [
    # M5: a response answers for the last request that shares its pair id
    ("                _requestedAt.TryAdd(id, record.Timestamp);\n",
     "            {\n                if (Mut.Is(\"M5\")) _requestedAt[id] = record.Timestamp;\n                else _requestedAt.TryAdd(id, record.Timestamp);\n            }\n"),
    # M4: a response answers for itself
    ("        IngestAttribution.IsResponse(record) && record.RequestResponseId is",
     "        !Mut.Is(\"M4\") && IngestAttribution.IsResponse(record) && record.RequestResponseId is"),
    # M8: no timestamp reads as several
    ("            return (InFlight.Untimed, null);\n", "            return (Mut.Is(\"M8\") ? InFlight.Several : InFlight.Untimed, null);\n"),
    # M12: the memo's key is too coarse
    ("        if (_judged.TryGetValue(when, out var known))\n",
     "        if (Mut.Is(\"M12\")) when = when.AddTicks(-(when.Ticks % TimeSpan.TicksPerSecond));\n        if (_judged.TryGetValue(when, out var known))\n"),
    # M6: a window does not hold its end. M7: one test reads as several. M21: windows are counted, and not tests
    ("            if (when < window.Start || when > window.End || window.TestId == only)\n                continue;\n            if (only is not null)\n",
     "            if (when < window.Start || when > window.End || (window.TestId == only && !Mut.Is(\"M21\")) || (Mut.Is(\"M6\") && when == window.End))\n                continue;\n            if (only is not null || Mut.Is(\"M7\"))\n"),
])

edit("Ingestion/IngestAttribution.cs", [
    # M18: a retried test has one window, from its first start to its last end (5.37.0). M19: every second start opens an attempt.
    # M26: a start after an end by its time alone opens one
    ("                if (record.Is(TestRunRecord.Events.Start) && start is { } opened && end is { } closed && written > endWritten)\n",
     "                if (record.Is(TestRunRecord.Events.Start) && start is { } opened && (Mut.Is(\"M18\") ? null : Mut.Is(\"M19\") ? end ?? last : end) is { } closed && (written > endWritten || Mut.Is(\"M26\")))\n"),
    # M20: a retry stands where its test is first written
    ("                    (start, end, place) = (at, null, written);\n",
     "                    (start, end, place) = (at, null, Mut.Is(\"M20\") ? place : written);\n"),
    # M23: the records are read in the file's order
    ("            foreach (var (record, at, written) in test.OrderBy(r => r.At))\n",
     "            foreach (var (record, at, written) in test.OrderBy(r => Mut.Is(\"M23\") ? null : r.At))\n"),
    # M25: the first end closes an attempt, and a later one is not read
    ("                    (end, endWritten) = (at, written);\n",
     "                    (end, endWritten) = (Mut.Is(\"M25\") ? end ?? at : at, written);\n"),
    # M24: a retry killed before its end is an instant
    ("            if (start is { } began && (end ?? last) is { } ended)\n",
     "            if (start is { } began && (end ?? (Mut.Is(\"M24\") ? start : last)) is { } ended)\n"),
    # M1: only a record judged on its own timestamp is counted (the code since 4.14.9)
    ("                if (inFlight.WhenMade(record) == InFlight.Several)\n",
     "                if (inFlight.WhenMade(record) == InFlight.Several\n                    && !(Mut.Is(\"M1\") && IsResponse(record) && record.RequestResponseId is { Length: > 0 } inherits && byRequestResponseId.ContainsKey(inherits)))\n"),
    # M14: a contested request's response is judged on its own content (the code today)
    ("                && contestedRequests.TryGetValue(id, out var requestsContest))\n",
     "                && contestedRequests.TryGetValue(id, out var requestsContest) && !Mut.Is(\"M14\"))\n"),
    # M15: it is kept and not counted. M17: it is counted and not under its contest
    ("                ambiguous++;\n                contests[requestsContest]++;\n",
     "                if (!Mut.Is(\"M15\")) ambiguous++;\n                if (!Mut.Is(\"M17\")) contests[requestsContest]++;\n"),
    # M16: a response stays with a request no test claimed too
    ("            if (testId is null)\n            {\n                decided[index] = record;\n                continue;\n            }\n\n            if (record.RequestResponseId is { Length: > 0 } pairId && !IsResponse(record))\n                byRequestResponseId[pairId] = testId;\n",
     "            if (testId is null)\n            {\n                if (Mut.Is(\"M16\") && record.RequestResponseId is { Length: > 0 } unclaimed && !IsResponse(record) && contestedRequests.TryAdd(unclaimed, \"\"))\n                    contests.TryAdd(\"\", 0);\n                decided[index] = record;\n                continue;\n            }\n\n            if (record.RequestResponseId is { Length: > 0 } pairId && !IsResponse(record))\n                byRequestResponseId[pairId] = testId;\n"),
])

edit("Ingestion/IngestPipeline.cs", [
    # M2: the line repeats the pass's own number, taken before the merge
    ("            (records, windowAttributedRecords, _) = IngestAttribution.AttributeByWindow(\n", "            (records, windowAttributedRecords, passCounted) = IngestAttribution.AttributeByWindow(\n"),
    ("        TestsInFlight? inFlight = null;\n", "        TestsInFlight? inFlight = null;\n        var passCounted = 0;\n        string? late = null;\n"),
    # M3: taken after the drop. M9: counts records that have a test
    ("            var ambiguous = records.Count(r =>\n                IngestAttribution.NeedsAttribution(r, request.WindowAttributionFallbackId) && inFlight.WhenMade(r) == InFlight.Several);\n",
     "            var ambiguous = Mut.Is(\"M2\") ? passCounted : records.Where(r => !Mut.Is(\"M3\") || request.DropUnattributed?.Invoke(r) != true).Count(r =>\n                (Mut.Is(\"M9\") || IngestAttribution.NeedsAttribution(r, request.WindowAttributionFallbackId)) && inFlight.WhenMade(r) == InFlight.Several);\n"),
    # M13: written after the unattributed line
    ("            if (ambiguous > 0)\n                diagnostics.Add(DiagnosticKind.Other,\n                    $\"WindowAttribution ExclusiveOnly:",
     "            if (ambiguous > 0 && Mut.Is(\"M13\"))\n                late = $\"WindowAttribution ExclusiveOnly: {ambiguous} interaction record(s) fell inside more than one test window and stayed unattributed.\";\n            else if (ambiguous > 0)\n                diagnostics.Add(DiagnosticKind.Other,\n                    $\"WindowAttribution ExclusiveOnly:"),
    ("            diagnostics.Add(DiagnosticKind.UnattributedInteractions, $\"{stillUnattributed} interaction record(s) could not be attributed to a test.\");\n",
     "            diagnostics.Add(DiagnosticKind.UnattributedInteractions, $\"{stillUnattributed} interaction record(s) could not be attributed to a test.\");\n        if (late is not null)\n            diagnostics.Add(DiagnosticKind.Other, late);\n"),
    # M10: a test id of white space reaches the report as written
    ("            if (records[i].TestId is { Length: > 0 } id && string.IsNullOrWhiteSpace(id))\n",
     "            if (!Mut.Is(\"M10\") && !Mut.Is(\"M11\") && records[i].TestId is { Length: > 0 } id && string.IsNullOrWhiteSpace(id))\n"),
    # M22: such an id is blanked before the host's rule is asked
    ("        records = DropUnattributed(records, testRecords, request, fold, setupScenarioId, diagnostics);\n",
     "        if (Mut.Is(\"M22\")) records = records.Select(r => string.IsNullOrWhiteSpace(r.TestId) ? r with { TestId = \"\" } : r).ToList();\n"
     "        records = DropUnattributed(records, testRecords, request, fold, setupScenarioId, diagnostics);\n"),
])

edit("Reports/OrphanedCalls.cs", [
    # M11: the report's check skips such an id instead, for an in-process run too
    ("!string.IsNullOrEmpty(l.TestId)", "!(Mut.Is(\"M11\") ? string.IsNullOrWhiteSpace(l.TestId) : string.IsNullOrEmpty(l.TestId))"),
])
print("mutants in")
