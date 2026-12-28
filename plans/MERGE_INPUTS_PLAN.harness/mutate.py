#!/usr/bin/env python3
"""MERGE_INPUTS_PLAN.md harness: does each part of the change have a fact that fails without it? (#154)

    python mutate.py put    --tree <a worktree of its own, never the one you work in>   writes every mutant into the code, each behind a switch
    python mutate.py run    --bin <folder of the compiled facts, with the mutated DLLs beside them> --out <file> [--jobs 4] [--only m1,m2]

All the mutants are in one build, and KRONIKOL_MUTANT names the one a process runs with, so there is one build and not fifty.
Killed: at least one fact of the three classes fails with it on. The run without one must pass.
"""
import argparse
import concurrent.futures
import os
import re
import subprocess
import sys
import time

RECOGNITION = "src/Kronikol/Reports/Merge/MergeableReportReader.Recognition.cs"
STREAMING = "src/Kronikol/Reports/Merge/MergeableReportReader.Streaming.cs"
READER = "src/Kronikol/Reports/Merge/MergeableReportReader.cs"
MERGER = "src/Kronikol/Reports/Merge/MergeableReportMerger.cs"
QUERY = "src/Kronikol/Query/QueryCommand.cs"
FOLDERS = "src/Kronikol/Reports/ReportFolders.cs"
SWEEP = "src/Kronikol/Reports/FolderSweep.cs"
MERGE = "src/Kronikol.Tool/MergeCommand.cs"
INPUTS = "src/Kronikol.Tool/MergeInputs.cs"
MANIFEST = "src/Kronikol/Reports/RunManifest.cs"
COMMANDS = "src/Kronikol.Tool/Commands.cs"
IMPORT = "src/Kronikol.Tool/HistoryCommand.Maintenance.cs"
INGEST = "src/Kronikol.Tool/IngestCommand.cs"
SWITCH = "src/Kronikol/Mutant.cs"
CLASSES = ["Kronikol.Tests.Reports.Merge.MergeReadsWhatIsAReportTests", "Kronikol.Tests.Tool.SweepsKnowWhatTheyLookForTests", "Kronikol.Tests.Reports.RunManifestTests"]

NEAREST = {CLASSES[0]: [RECOGNITION, STREAMING, READER, MERGER, MERGE, INPUTS, FOLDERS, SWEEP], CLASSES[1]: [IMPORT, INGEST, QUERY, COMMANDS], CLASSES[2]: [MANIFEST]}

WHAT = {}
EDITS = []


def m(name, what, path, old, new):
    """One mutant: `new` stands in for `old`, with ON for the switch that names it."""
    WHAT[name] = what
    EDITS.append((name, path, old, new))


ON = "@@"

# ---- what is a report
m("m1", "a report's name says nothing", QUERY, "return IsReportFile(path) ? Reports.Merge.SweptContent.Report", "return !@@ && IsReportFile(path) ? Reports.Merge.SweptContent.Report")
m("m2", "content says nothing", QUERY, ": Reports.Merge.MergeableReportReader.WhatItHolds(path);", ": @@ ? Reports.Merge.SweptContent.SomethingElse : Reports.Merge.MergeableReportReader.WhatItHolds(path);")
m("m3", "formatVersion is no version", RECOGNITION, 'version |= reader.ValueTextEquals("formatVersion"u8)', 'version |= !@@ && reader.ValueTextEquals("formatVersion"u8)')
m("m4", "kronikolVersion is no version", RECOGNITION, '|| reader.ValueTextEquals("kronikolVersion"u8);', '|| !@@ && reader.ValueTextEquals("kronikolVersion"u8);')
m("m5", "features say report alone", RECOGNITION, "if (features && (version || relationships))", "if (features && (@@ || version || relationships))")
m("m6", "a version beside features says nothing", RECOGNITION, "features |= reader.ValueTextEquals(\"features\"u8);", "features |= reader.ValueTextEquals(\"features\"u8); if (@@) version = false;")
m("m7", "mergeableFormatVersion says nothing", RECOGNITION, 'if (reader.ValueTextEquals("mergeableFormatVersion"u8))', 'if (!@@ && reader.ValueTextEquals("mergeableFormatVersion"u8))')
m("m21", "relationships beside features say nothing", RECOGNITION, 'relationships |= reader.ValueTextEquals("componentRelationships"u8);', 'relationships |= !@@ && reader.ValueTextEquals("componentRelationships"u8);')
m("m22", "a comment makes a file no JSON", RECOGNITION, "CommentHandling = JsonCommentHandling.Skip", "CommentHandling = @@ ? JsonCommentHandling.Disallow : JsonCommentHandling.Skip")
m("m25", "a compressed file that does not decode is left", RECOGNITION, "if (ReportFileFormat.IsCompressed(head))", "if (!@@ && ReportFileFormat.IsCompressed(head))")
m("m31", "a list is read for a report's keys", RECOGNITION, "if (reader.TokenType == JsonTokenType.StartArray)", "if (!@@ && reader.TokenType == JsonTokenType.StartArray)")
m("m65", "a text or a number is no JSON", RECOGNITION, "return window.Read(ref reader) ? SweptContent.NoJson : SweptContent.SomethingElse;", "return @@ || window.Read(ref reader) ? SweptContent.NoJson : SweptContent.SomethingElse;")
m("m66", "a text or a number is JSON whatever follows it", RECOGNITION, "            if (reader.TokenType != JsonTokenType.StartObject)\n", "            if (@@ && reader.TokenType != JsonTokenType.StartObject)\n                return SweptContent.SomethingElse;\n            if (reader.TokenType != JsonTokenType.StartObject)\n")
m("m67", "JSON may be no deeper than a report", RECOGNITION, "MaxDepth = int.MaxValue, CommentHandling", "MaxDepth = @@ ? ReportGenerator.DataFileMaxDepth : int.MaxValue, CommentHandling")
m("m68", "what begins as no report does is no JSON", RECOGNITION, "        return WhatTheJsonHolds(text);\n", "        return @@ ? SweptContent.NoJson : WhatTheJsonHolds(text);\n")
m("m32", "a file that cannot be opened is no report", QUERY, "            return Reports.Merge.SweptContent.Report;\n        }\n    }", "            return @@ ? Reports.Merge.SweptContent.SomethingElse : Reports.Merge.SweptContent.Report;\n        }\n    }")
m("m8", "the reader takes a file that states no version", STREAMING, "if (MergeableVersion is null && FormatVersion is null && !SawKronikolVersion)", "if (!@@ && MergeableVersion is null && FormatVersion is null && !SawKronikolVersion)")
m("m33", "any file without a version is said to be Kronikol4J's", STREAMING, '(SawRelationships ? " A merge fragment', '(@@ || SawRelationships ? " A merge fragment')

# ---- durations
m("m9", "a duration is cut, not rounded", READER, "var ticks = Math.Round(seconds * TimeSpan.TicksPerSecond);", "var ticks = @@ ? Math.Truncate(seconds * TimeSpan.TicksPerSecond) : Math.Round(seconds * TimeSpan.TicksPerSecond);")
m("m34", "a duration no run can have is taken", READER, "return Math.Abs(ticks) < long.MaxValue\n", "return @@ || Math.Abs(ticks) < long.MaxValue\n")
m("m27", "durations are compared to the tick", MERGER, "while ((long)(value.TotalSeconds * TimeSpan.TicksPerSecond) is var cut && cut != value.Ticks)", "while (!@@ && (long)(value.TotalSeconds * TimeSpan.TicksPerSecond) is var cut && cut != value.Ticks)")
m("m35", "a duration is cut once and not until nothing comes off", MERGER, "            value = TimeSpan.FromTicks(cut);\n", "        {\n            value = TimeSpan.FromTicks(cut);\n            if (@@) break;\n        }\n")
m("m36", "durations are not compared at all", MERGER, "        return value.Ticks.ToString(CultureInfo.InvariantCulture);\n    }", "        return @@ ? \"\" : value.Ticks.ToString(CultureInfo.InvariantCulture);\n    }")

# ---- what a merge says and does with the rest
m("m10", "a stray is left without a word", INPUTS, "if (Left(_somethingElse) is { Length: > 0 } somethingElse)", "if (!@@ && Left(_somethingElse) is { Length: > 0 } somethingElse)")
m("m24", "what may be missing is not said on stderr", INPUTS, "foreach (var said in missing)\n", "foreach (var said in @@ ? [] : missing)\n")
m("m23", "what may be missing is not said in the merged report", MERGE, "if (found.Missing.Count > 0)", "if (!@@ && found.Missing.Count > 0)")
m("m26", "a damaged .json beside a .krkl of its name is a file like any other", INPUTS, "else if (holds == SweptContent.NoJson && f.EndsWith(\".json\", StringComparison.OrdinalIgnoreCase) && beside", "else if (!@@ && holds == SweptContent.NoJson && f.EndsWith(\".json\", StringComparison.OrdinalIgnoreCase) && beside")
m("m37", "JSON of another kind beside a .krkl of its name is the report", INPUTS, "holds == SweptContent.NoJson && f.EndsWith(\".json\", StringComparison.OrdinalIgnoreCase)", "(@@ || holds == SweptContent.NoJson) && f.EndsWith(\".json\", StringComparison.OrdinalIgnoreCase)")
m("m38", "a page a pattern finds may be a damaged shard", INPUTS, "&& !ReportFolders.IsAPageOrAText(name);", "&& (@@ || !ReportFolders.IsAPageOrAText(name));")
m("m69", "only a name with .json in it may be a damaged shard's", INPUTS, "        holds == SweptContent.NoJson && !ReportFolders.IsWrittenBesideAReport(name, holdsNoJson: true)", "        holds == SweptContent.NoJson && (!@@ || name.Contains(\".json\", StringComparison.OrdinalIgnoreCase)) && !ReportFolders.IsWrittenBesideAReport(name, holdsNoJson: true)")
m("m39", "what Kronikol writes is a stray like any other", INPUTS, "if (ReportFolders.IsWrittenBesideAReport(name, holdsNoJson: holds == SweptContent.NoJson) ||", "if (!@@ && ReportFolders.IsWrittenBesideAReport(name, holdsNoJson: holds == SweptContent.NoJson) ||")
m("m70", "a name like one of a run's own accounts for a damaged file", FOLDERS, "holdsNoJson ? WrittenBesideAReport", "!@@ && holdsNoJson ? WrittenBesideAReport")
m("m71", "and does in any case", FOLDERS, "WrittenBesideAReport.Contains(fileName, StringComparer.Ordinal)", "WrittenBesideAReport.Contains(fileName, @@ ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)")
m("m40", "a run's manifest accounts for nothing", INPUTS, "|| ManifestIn(FolderOf(f))?.WroteBesideItsReport(name, beside) is true)", "|| !@@ && ManifestIn(FolderOf(f))?.WroteBesideItsReport(name, beside) is true)")
m("m41", "the manifest accounts for a file whatever report is there, or none", MANIFEST, "&& reports.Any(report => Files.Contains(report, paths));", "&& (@@ || reports.Any(report => Files.Contains(report, paths)));")
m("m91", "a manifest with half a character in it is a crash", MANIFEST, "when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException\n", "when ((!@@ || exception is not InvalidOperationException) && exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException\n")
m("m11", "a shard in a reserved folder is left without a word", INPUTS, "if (!homes.Contains(home) && QueryCommand.WhatASweepFound(f) is var holds\n", "if (!@@ && !homes.Contains(home) && QueryCommand.WhatASweepFound(f) is var holds\n")
m("m12", "a run's own reserved folder is spoken of too", INPUTS, "!homes.Contains(home) && QueryCommand", "(@@ || !homes.Contains(home)) && QueryCommand")
m("m43", "whatever lies in a reserved folder is said to be a report left", INPUTS, "&& (holds == SweptContent.Report ||", "&& (@@ || holds == SweptContent.Report ||")
m("m72", "a damaged file in a reserved folder is left without a word", INPUTS, "|| !ReportFolders.IsAttachment(root, f) && MayBeAShard(", "|| !@@ && !ReportFolders.IsAttachment(root, f) && MayBeAShard(")
m("m73", "an empty attachment is said to be one", INPUTS, "!ReportFolders.IsAttachment(root, f) && MayBeAShard(", "(@@ || !ReportFolders.IsAttachment(root, f)) && MayBeAShard(")
m("m90", "a file that has a reserved folder's name is reserved", FOLDERS, "Below(root, file).SkipLast(1).Any(IsReservedName)", "Below(root, file).SkipLast(@@ ? 0 : 1).Any(IsReservedName)")
m("m29", "a report given by another input is still said to be left", INPUTS, "files.Where(file => !read.Contains(places.OfFile(file.Key)))", "files.Where(file => @@ || !read.Contains(places.OfFile(file.Key)))")
m("m44", "a report a link led to is still said to be left", SWEEP, "public string OfFile(string path) => Path.Combine(", "public string OfFile(string path) => @@ ? path : Path.Combine(")
m("m13", "a pattern reads all it matches", INPUTS, "        AddReports(input, root, matches);\n", "        if (@@) { foreach (var f in matches) Give(f); } else\n        AddReports(input, root, matches);\n")
m("m45", "a pattern that matches folders is not said to", INPUTS, "_error.WriteLine(folders.Length > 0\n", "_error.WriteLine(!@@ && folders.Length > 0\n")
m("m74", "nor one that matches files as well", INPUTS, "        if (folders.Length > 0)\n            _foldersMatched", "        if (!@@ && folders.Length > 0)\n            _foldersMatched")
m("m75", "a run's own folders count among those", INPUTS, ".Where(f => !ReportFolders.IsReservedName(Path.GetFileName(f)))", ".Where(f => @@ || !ReportFolders.IsReservedName(Path.GetFileName(f)))")
m("m46", "a wildcard in a folder's name is not said to be the fault", INPUTS, "_error.WriteLine(root.IndexOfAny(['*', '?']) >= 0", "_error.WriteLine(!@@ && root.IndexOfAny(['*', '?']) >= 0")
m("m47", "a file two inputs reach is left twice", INPUTS, "                _somethingElse.TryAdd(full, f);", "                _somethingElse.TryAdd(@@ ? f : full, f);")
m("m76", "an input that held no report is left without a word", INPUTS, "if (reports.Count == 0 && _noJson.Count", "if (!@@ && reports.Count == 0 && _noJson.Count")
m("m77", "and is on stderr", INPUTS, "if (_withoutAReport.Where(without => !without.IsOnStderr)", "if (!@@ && _withoutAReport.Where(without => !without.IsOnStderr)")
m("m78", "and is in the merged report", INPUTS, "            missing.Add($\"found no report in", "            if (!@@) missing.Add($\"found no report in")
m("m79", "one that is not there is not in the merged report", INPUTS, "_withoutAReport.Select(without => without.Input))}\");", "_withoutAReport.Where(without => !@@ || !without.IsOnStderr).Select(without => without.Input))}\");")
m("m80", "one whose report may be damaged is said twice", INPUTS, "&& _noJson.Count + _neverSearched.Count + _listedAndNotThere.Count == mayBeMissing)", "&& (@@ || _noJson.Count + _neverSearched.Count + _listedAndNotThere.Count == mayBeMissing))")
m("m81", "a run without its report is left without a word", INPUTS, "                _listedAndNotThere.TryAdd(FolderOf(f), report);", "                _ = !@@ && _listedAndNotThere.TryAdd(FolderOf(f), report);")
m("m82", "a report there under another name is not the run's", INPUTS, "&& !homes.Contains(FolderOf(f))))", "&& (@@ || !homes.Contains(FolderOf(f)))))")
m("m83", "a report the pattern does not match is said not to be there", INPUTS, "&& !File.Exists(report))", "&& (@@ || !File.Exists(report)))")
m("m84", "whatever a manifest lists is the run's report", INPUTS, "Files.FirstOrDefault(QueryCommand.IsReportFile)", "Files.FirstOrDefault(n => @@ || QueryCommand.IsReportFile(n))")
m("m85", "a report that ends as a schema does is one", INPUTS, "held.Where(f => f.Holds == SweptContent.Report)", "held.Where(f => f.Holds == SweptContent.Report && !(@@ && ReportFolders.IsASchema(f.File)))")
m("m86", "a schema is a stray like any other", INPUTS, "&& !ReportFolders.IsASchema(f.File)).ToArray();", "&& (@@ || !ReportFolders.IsASchema(f.File))).ToArray();")
m("m87", "a schema that is named is read", INPUTS, "if (ReportFolders.IsASchema(input) &&", "if (!@@ && ReportFolders.IsASchema(input) &&")
m("m88", "a report that is named and ends as a schema does is left", INPUTS, "&& !QueryCommand.IsAReport(input))", "&& (@@ || !QueryCommand.IsAReport(input)))")
m("m89", "a merge may write its schema over a shard", MERGE, "if (writeJson && schema)", "if (!@@ && writeJson && schema)")
m("m28", "any two files that differ in their extension are one report", QUERY, "path.EndsWith(\".krkl\", StringComparison.OrdinalIgnoreCase) || path.EndsWith(\".json\", StringComparison.OrdinalIgnoreCase)\n            ? Path.Combine", "@@ || path.EndsWith(\".krkl\", StringComparison.OrdinalIgnoreCase) || path.EndsWith(\".json\", StringComparison.OrdinalIgnoreCase)\n            ? Path.Combine")
m("m30", "a separator at the end of the input counts", FOLDERS, "return (Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine([root, .. segments[..at]]))), segments[at]);", "return (@@ ? Path.GetFullPath(Path.Combine([root, .. segments[..at]])) : Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine([root, .. segments[..at]]))), segments[at]);")

# ---- the other verbs
m("m17", "a file that is no JSON fails an import of CTRF", IMPORT, "if (exception is JsonException && !named", "if (!@@ && exception is JsonException && !named")
m("m18", "a CTRF document that was cut is left like a stray, whatever it is called", IMPORT, '&& !Path.GetFileName(file).Contains("ctrf", StringComparison.OrdinalIgnoreCase)', '&& (@@ || !Path.GetFileName(file).Contains("ctrf", StringComparison.OrdinalIgnoreCase))')
m("m48", "a CTRF document that was cut is not known by what is left of it", IMPORT, '&& !text.Contains("\\"CTRF\\"", StringComparison.Ordinal))', '&& (@@ || !text.Contains("\\"CTRF\\"", StringComparison.Ordinal)))')
m("m49", "a file that is given and no JSON is left", IMPORT, "exception is JsonException && !named", "exception is JsonException && (@@ || !named)")
m("m50", "results that is a list is a CTRF document", IMPORT, "&& results.ValueKind == JsonValueKind.Object && results.TryGetProperty(\"tests\", out var tests)", "&& (@@ || results.ValueKind == JsonValueKind.Object) && results.TryGetProperty(\"tests\", out var tests)")
m("m51", "tests that are no objects are a CTRF document", IMPORT, "(tests.GetArrayLength() == 0 || tests", "(@@ || tests.GetArrayLength() == 0 || tests")
m("m92", "one test that is none makes a document no CTRF document", IMPORT, "tests.EnumerateArray().Any(test => test.ValueKind == JsonValueKind.Object)", "(@@ ? tests.EnumerateArray().All(test => test.ValueKind == JsonValueKind.Object) : tests.EnumerateArray().Any(test => test.ValueKind == JsonValueKind.Object))")
m("m93", "JSON with a comment, or deep, is said to be none", IMPORT, "JsonDocumentOptions AnyJson = new() {", "JsonDocumentOptions AnyJson = @@ ? default : new JsonDocumentOptions {")
m("m52", "a value of another kind ends in a stack trace", IMPORT, "or FormatException or InvalidOperationException or ArgumentOutOfRangeException;", "or FormatException || !@@ && exception is InvalidOperationException || exception is ArgumentOutOfRangeException;")
m("m53", "a time out of range ends in a stack trace", IMPORT, "|| exception is ArgumentOutOfRangeException;", "|| !@@ && exception is ArgumentOutOfRangeException;")
m("m54", "any object is an Allure result", IMPORT, "            && (root.TryGetProperty(\"uuid\", out _)", "            && (@@ || root.TryGetProperty(\"uuid\", out _)")
m("m55", "a list is an Allure result", IMPORT, "static bool IsAllure(JsonElement root) =>\n            root.ValueKind == JsonValueKind.Object", "static bool IsAllure(JsonElement root) =>\n            (@@ || root.ValueKind == JsonValueKind.Object)")
m("m56", "an Allure result left is not said", IMPORT, "files that are\")} no Allure result: {CliInputs.FirstOf(left)}\");", "files that are\")} no Allure result: {(@@ ? \"\" : CliInputs.FirstOf(left))}\");")
m("m57", "a damaged Allure result is not named", IMPORT, "throw new FormatException($\"{file} is damaged", "if (@@) throw; throw new FormatException($\"{file} is damaged")
m("m20", "any JSON in baseline/ is a candidate", QUERY, "return DistinctReports(candidates.Length > 0 ? candidates", "return DistinctReports(!@@ && candidates.Length > 0 ? candidates")
m("m58", "only a report in baseline/ is a candidate", QUERY, " ? candidates : files.Where(", " ? candidates : @@ ? Enumerable.Empty<string>() : files.Where(")
m("m98", "a damaged file beside a report in baseline/ is left without a word", QUERY, "string[] candidates = [.. reports, .. damaged];", "string[] candidates = [.. reports, .. (@@ ? Enumerable.Empty<string>() : damaged)];")
m("m99", "a failing run's own empty file there is one", QUERY, "&& run?.WroteBesideItsReport(name, reports.Select(r => Path.GetFileName(r))) is not true);", "&& (@@ || run?.WroteBesideItsReport(name, reports.Select(r => Path.GetFileName(r))) is not true));")
m("m59", "several reports in baseline/ are said to be none", QUERY, "if (candidates.Length > 1)\n", "if (!@@ && candidates.Length > 1)\n")
m("m60", "a baseline/ that may not be listed is a crash", QUERY, "catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)\n            {\n                Refuse(error, RefusalKinds.NotFound, $\"Could not look", "catch (Exception exception) when (!@@ && (exception is IOException || exception is UnauthorizedAccessException))\n            {\n                Refuse(error, RefusalKinds.NotFound, $\"Could not look")
m("m19", "an ingest reads what Kronikol wrote", INGEST, "if (ReportFolders.IsJsonLinesKronikolWrites(Path.GetFileName(f)) &&", "if (!@@ && ReportFolders.IsJsonLinesKronikolWrites(Path.GetFileName(f)) &&")
m("m94", "a capture that has a name Kronikol writes is left", INGEST, "&& !HoldsACapture(f))", "&& (@@ || !HoldsACapture(f)))")
m("m95", "such a capture is known by its first line alone", INGEST, "            while (reader.ReadLine() is { } line)\n            {\n", "            while (reader.ReadLine() is { } line)\n            {\n                if (@@ && line.Length > 0) return IsACall(line);\n")
m("m96", "a file of spans with one of those names is left", INGEST, "if (IngestCommand.IsALineOfSpans(line) || IsACall(line))", "if (!@@ && IngestCommand.IsALineOfSpans(line) || IsACall(line))")
m("m97", "one that is named in other letters is another file on Windows", INGEST, "var written = new SortedSet<string>(StringComparer.FromComparison(FolderSweep.PathComparison));", "var written = new SortedSet<string>(@@ ? StringComparer.Ordinal : StringComparer.FromComparison(FolderSweep.PathComparison));")
m("m61", "the copy a failed write leaves is a capture", FOLDERS, "internal static bool IsJsonLinesKronikolWrites(string fileName) => Names(JsonLinesKronikolWrites, fileName);", "internal static bool IsJsonLinesKronikolWrites(string fileName) => @@ ? JsonLinesKronikolWrites.Contains(fileName) : Names(JsonLinesKronikolWrites, fileName);")
m("m62", "one that is named beside a pattern is said to be skipped", INGEST, "written.ExceptWith(result);", "if (!@@) written.ExceptWith(result);")
m("m63", "a pattern for captures reads what Kronikol wrote", INGEST, "AddFound(matches);", "if (@@) { foreach (var f in matches) Add(f); } else AddFound(matches);")
m("m16", "a file error no verb expects is a crash", COMMANDS, "catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)", "catch (Exception exception) when (!@@ && (exception is IOException || exception is UnauthorizedAccessException))")
m("m64", "a folder is named as Windows was asked about it", SWEEP, "exception.Message.Replace(Exact(folder.Real), folder.Shown, StringComparison.Ordinal)", "(@@ ? exception.Message : exception.Message.Replace(Exact(folder.Real), folder.Shown, StringComparison.Ordinal))")


def main():
    sys.stdout.reconfigure(encoding="utf-8")  # Whatever code page the shell has.
    p = argparse.ArgumentParser()
    p.add_argument("what", choices=["put", "run"])
    p.add_argument("--tree")
    p.add_argument("--bin")
    p.add_argument("--out")
    p.add_argument("--only")
    p.add_argument("--jobs", type=int, default=4)
    a = p.parse_args()

    if a.what == "put":
        for name, rel, old, new in EDITS:
            path = os.path.join(a.tree, rel)
            with open(path, "rb") as f:
                raw = f.read().decode("utf-8")
            text = raw.replace("\r\n", "\n")
            new = new.replace(ON, 'global::Kronikol.Mutant.On("%s")' % name)
            # An edit may stand on an earlier one, whose switch is in the text by then.
            old = re.escape(old).replace(re.escape(ON), r'global::Kronikol\.Mutant\.On\("m\d+"\)')
            found = re.findall(old, text)
            if len(found) != 1:
                sys.exit("%s %s: %d matches for %r" % (name, rel, len(found), old[:120]))
            text = text.replace(found[0], new)
            with open(path, "wb") as f:
                f.write((text.replace("\n", "\r\n") if "\r\n" in raw else text).encode("utf-8"))
        with open(os.path.join(a.tree, SWITCH), "wb") as f:
            f.write(b"namespace Kronikol;\n\ninternal static class Mutant\n{\n    private static readonly string? Name = Environment.GetEnvironmentVariable(\"KRONIKOL_MUTANT\");\n\n    public static bool On(string name) => Name == name;\n}\n")
        print("put: %d mutants" % len(WHAT))
        return

    def facts(name, classes):
        args = [os.path.join(a.bin, "Kronikol.Tests.exe"), "-maxThreads", "2"] + ([] if name == "none" else ["-stopOnFail"])
        for c in classes:
            args += ["-class", c]
        try:
            r = subprocess.run(args, cwd=a.bin, capture_output=True, env=dict(os.environ, KRONIKOL_HISTORY="off", KRONIKOL_MUTANT=name), timeout=600)
        except subprocess.TimeoutExpired:
            return "did not end in 600 s", ["the run never ends"]
        text = r.stdout.decode("utf-8", "replace")
        found = re.search(r"Total: (\d+), Errors: (\d+), Failed: (\d+)", text)
        failed = sorted({l.strip()[:-7].split("Tests.")[-1].split("(")[0] for l in text.splitlines() if l.strip().endswith("[FAIL]")})
        return found.group(0) if found else "NO SUMMARY", failed

    def run(name):
        """One fact that fails is enough, so a run stops at it, and the class that is nearest to the code goes first. A mutant is
        said to survive only when every class has passed with it on."""
        started = time.time()
        nearest = [] if name == "none" else [c for c, paths in NEAREST.items() if {path for n, path, *_ in EDITS if n == name} & set(paths)][:1]
        rounds = [nearest, [c for c in CLASSES if c not in nearest]] if nearest else [CLASSES]
        for classes in rounds:
            sums, failed = facts(name, classes)
            if failed or sums == "NO SUMMARY":
                break
        return name, sums, failed, time.time() - started

    lines = []
    names = a.only.split(",") if a.only else list(WHAT)
    with concurrent.futures.ThreadPoolExecutor(a.jobs) as pool:
        for name, sums, failed, took in pool.map(run, ["none"] + names):
            verdict = ("passes" if not failed else "FAILS") if name == "none" else ("killed" if failed else "NO SUMMARY" if sums == "NO SUMMARY" else "SURVIVED")
            lines.append("%s %s: %s; %s; %s" % (name, WHAT.get(name, "unchanged"), verdict, sums, ", ".join(failed)[:300]))
            print(lines[-1] + " (%.0f s)" % took, flush=True)
    if a.out:
        with open(a.out, "wb") as f:
            f.write((chr(10).join(lines) + chr(10)).encode("utf-8"))


if __name__ == "__main__":
    main()
