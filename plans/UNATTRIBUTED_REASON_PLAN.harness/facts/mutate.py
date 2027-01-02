"""Compiles every mutation of R1 and R2 into one build, each switched on by KRONIKOL_MUTANT, so one build serves all.

    mutate.py <a copy of the tree that holds src/Kronikol as released>
"""
import pathlib, sys

root = pathlib.Path(sys.argv[1])
ing = root / "src/Kronikol/Ingestion"
(ing / "Mutant.cs").write_text('namespace Kronikol.Ingestion;\n\ninternal static class Mutant\n{\n    private static readonly string? On = Environment.GetEnvironmentVariable("KRONIKOL_MUTANT");\n    public static bool Is(string name) => On == name;\n}\n', encoding="utf-8", newline="\n")

def edit(name, pairs):
    path = ing / name
    text = path.read_text(encoding="utf-8")
    for old, new in pairs:
        assert text.count(old) == 1, (name, text.count(old), old[:100])
        text = text.replace(old, new)
    path.write_text(text, encoding="utf-8", newline="\n")

NEEDS = "IngestAttribution.NeedsAttribution(record, request.WindowAttributionFallbackId)"

edit("TestsInFlight.cs", [
    # M1: a response is judged by its own time, as the issue's workaround judges it
    ("        IngestAttribution.IsResponse(record) && record.RequestResponseId", "        !Mutant.Is(\"M1\") && IngestAttribution.IsResponse(record) && record.RequestResponseId"),
])
edit("ContestedCalls.cs", [
    # M13: a contested call is known by its record, which the merge copies. M14: a contested record with no pair id is forgotten.
    ("        if (record.RequestResponseId is { Length: > 0 } id)\n", "        if (!Mutant.Is(\"M13\") && record.RequestResponseId is { Length: > 0 } id)\n"),
    ("        else\n            _alone[record]", "        else if (!Mutant.Is(\"M14\"))\n            _alone[record]"),
    ("        record.RequestResponseId is { Length: > 0 } id ? _byPairId", "        !Mutant.Is(\"M13\") && record.RequestResponseId is { Length: > 0 } id ? _byPairId"),
    # M26: the line that names the contests counts a call once for its two records
    ("        .. records.Select(Of).OfType<string>()\n", "        .. (Mutant.Is(\"M26\") ? records.DistinctBy(r => r.RequestResponseId) : records).Select(Of).OfType<string>()\n"),
])
edit("TestsInFlight.cs", [
    # M33: between two edges stands who ran at the first of them. M34: a test is over in the instant it ends. M35: windows are counted, not tests.
    (": _after[~edge - 1];", ": (Mutant.Is(\"M33\") ? _at : _after)[~edge - 1];"),
    ("            _after[i] = Read(running);\n", "            _after[i] = Read(running);\n            if (Mutant.Is(\"M34\"))\n                _at[i] = _after[i];\n"),
    ("running.Count switch", "(Mutant.Is(\"M35\") ? running.Values.Sum() : running.Count) switch"),
])
edit("IngestPipeline.cs", [
    # M25: the contest is asked before the time, and M27 the name of an unknown test. M4: no time reads as outside. M5: one running test reads as none.
    ("            InFlight.None => UnattributedReason.OutsideAnyTest,\n",
     "            _ when Mutant.Is(\"M25\") && contested.Of(record) is not null => UnattributedReason.Contested,\n"
     f"            _ when Mutant.Is(\"M27\") && !{NEEDS} => UnattributedReason.UnknownTest,\n"
     "            InFlight.Untimed when Mutant.Is(\"M4\") => UnattributedReason.OutsideAnyTest,\n"
     "            InFlight.One when Mutant.Is(\"M5\") => UnattributedReason.OutsideAnyTest,\n"
     "            InFlight.None => UnattributedReason.OutsideAnyTest,\n"),
    # M21: a contested call stays contested when its span named somebody. M3: a call naming an unknown test is judged by its time alone.
    (f"            _ when !{NEEDS} => UnattributedReason.UnknownTest,\n",
     "            _ when Mutant.Is(\"M21\") && contested.Of(record) is not null => UnattributedReason.Contested,\n"
     f"            _ when !Mutant.Is(\"M3\") && !{NEEDS} => UnattributedReason.UnknownTest,\n"),
    # M2: the claims pass's word is not kept
    ("            _ when contested.Of(record) is not null => UnattributedReason.Contested,\n", "            _ when !Mutant.Is(\"M2\") && contested.Of(record) is not null => UnattributedReason.Contested,\n"),
    # M28: the line that names the contests counts the answer to a call made before any test. M29: a contest over the span half is lost at the merge.
    (" && inFlight.WhenMade(r) != InFlight.None));", " && (Mutant.Is(\"M28\") || inFlight.WhenMade(r) != InFlight.None)));"),
    ("request.WindowAttributionFallbackId, contested.Fold);", "request.WindowAttributionFallbackId, Mutant.Is(\"M29\") ? null : contested.Fold);"),
    # M30 to M32, a reviewer's: the start-up is known to the filter by its host's id; it is handed to the synthesis under its private one; the
    # line about overlapping windows is written with the window pass off
    ("        records = DropUnattributed(records, testRecords, request, fold, setupScenarioId, ReasonOf, diagnostics);\n", "        records = DropUnattributed(records, testRecords, request, fold, Mutant.Is(\"M30\") ? request.SetupWindow?.ScenarioId : setupScenarioId, ReasonOf, diagnostics);\n"),
    ("        var setupKept = setupRecords > 0 ? request.SetupWindow : null;\n", "        var setupKept = setupRecords > 0 ? Mutant.Is(\"M31\") ? setup : request.SetupWindow : null;\n"),
    ("        if (request.AttributeByTestWindow && request.WindowAttribution == WindowAttributionMode.ExclusiveOnly)\n", "        if ((request.AttributeByTestWindow || Mutant.Is(\"M32\")) && request.WindowAttribution == WindowAttributionMode.ExclusiveOnly)\n"),
    # M6: the half that goes with its partner is counted as start-up traffic
    ("droppedPairs.TryGetValue(id, out var why))\n                {\n                    dropped.Add(why);\n", "droppedPairs.TryGetValue(id, out var why))\n                {\n                    dropped.Add(Mutant.Is(\"M6\") ? UnattributedReason.OutsideAnyTest : why);\n"),
    # M7: the split is written when there is nothing to split
    ("        return during == 0 ? \"\" :", "        return during == 0 && !Mutant.Is(\"M7\") ? \"\" :"),
    # M8: the unattributed line is not split
    ("could not be attributed to a test{MadeDuringTests(stillUnattributed)}.", "could not be attributed to a test{(Mutant.Is(\"M8\") ? \"\" : MadeDuringTests(stillUnattributed))}."),
    # M9: with both options set only the older is asked. M10: a rule that throws drops the record. M11: it is named as the other.
    ("() => request.DropUnattributedWhen?.Invoke(record, reason));", "() => Mutant.Is(\"M9\") && request.DropUnattributed is not null ? null : request.DropUnattributedWhen?.Invoke(record, reason));"),
    ("                diagnostics.Add(DiagnosticKind.Other, $\"{option} threw for", "                diagnostics.Add(DiagnosticKind.Other, $\"{(Mutant.Is(\"M11\") ? nameof(IngestRequest.DropUnattributed) : option)} threw for"),
    ("{ex.GetType().Name}: {ex.Message}\");\n                return false;\n", "{ex.GetType().Name}: {ex.Message}\");\n                return Mutant.Is(\"M10\");\n"),
    # M12: when a call was made is read only with the window pass on. M24: a retried test runs from its first start to its last end.
    ("        var inFlight = new TestsInFlight(records, windows);\n",
     "        var inFlight = new TestsInFlight(records, Mutant.Is(\"M12\") && !request.AttributeByTestWindow ? [] : Mutant.Is(\"M24\")\n"
     "            ? [.. windows.GroupBy(w => w.TestId).Select(g => new IngestAttribution.TestWindow(g.Key, g.Min(w => w.Start), g.Max(w => w.End)))] : windows);\n"),
    # M16: the line names one option only
    ("            var options = request.DropUnattributedWhen is null ?", "            var options = request.DropUnattributedWhen is null || (Mutant.Is(\"M16\") && request.DropUnattributed is not null) ?"),
    # M17: the start-up goes by the tap's id while the steps run (5.37.4). M19: it goes by an id of its own whatever id its host gave it.
    ("        if (setupWindow is not null && setupWindow.ScenarioId == request.WindowAttributionFallbackId)\n",
     "        if (setupWindow is not null && !Mutant.Is(\"M17\") && (setupWindow.ScenarioId == request.WindowAttributionFallbackId || Mutant.Is(\"M19\")))\n"),
    # M18: its host's id is not given back
    ("        if (setup is not null && setup.ScenarioId != request.SetupWindow!.ScenarioId)\n", "        if (setup is not null && !Mutant.Is(\"M18\") && setup.ScenarioId != request.SetupWindow!.ScenarioId)\n"),
    # M23: the reason is asked after the id of white space is blanked, which writes another record
    ("            stillUnattributed.Add(ReasonOf(records[i]));\n", "            if (!Mutant.Is(\"M23\"))\n                stillUnattributed.Add(ReasonOf(records[i]));\n"),
    ("                records[i] = records[i] with { TestId = \"\" };\n        }\n", "                records[i] = records[i] with { TestId = \"\" };\n            if (Mutant.Is(\"M23\"))\n                stillUnattributed.Add(ReasonOf(records[i]));\n        }\n"),
])
print("M1 M2 M3 M4 M5 M6 M7 M8 M9 M10 M11 M12 M13 M14 M16 M17 M18 M19 M21 M23 M24 M25 M26 M27 M28 M29 M30 M31 M32 M33 M34 M35")
