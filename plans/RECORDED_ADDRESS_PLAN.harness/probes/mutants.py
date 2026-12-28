"""Puts every mutant of the prototype into one build, each behind KRONIKOL_MUTANT=<name>. Run on a copy of the prototype's tree:
   python -I switches.py <tree>"""
import sys, pathlib
root = pathlib.Path(sys.argv[1])
R = "global::Kronikol.Tracking.RecordedUri"
def edit(path, pairs):
    p = root / path; b = p.read_bytes().decode()
    for old, new in pairs:
        assert b.count(old) == 1, (path, b.count(old), old[:110])
        b = b.replace(old, new)
    p.write_bytes(b.encode())
edit("src/Kronikol/Tracking/RecordedUri.cs", [
    ("internal static partial class RecordedUri\n{\n", "internal static partial class RecordedUri\n{\n    internal static readonly string? Mutant = Environment.GetEnvironmentVariable(\"KRONIKOL_MUTANT\");\n    internal static bool Is(string mutant) => Mutant == mutant;\n\n"),
    ("if (!Uri.TryCreate(text, UriKind.RelativeOrAbsolute, out var uri))\n            return null;\n",
     "if (!Uri.TryCreate(text, Is(\"read-absolute\") ? UriKind.Absolute : UriKind.RelativeOrAbsolute, out var uri))\n            return null;\n        if (Is(\"read-no-repair\"))\n            return uri;\n"),
    ("Enumerable.Repeat(\"%20\", text.Length - kept.Length)", "Enumerable.Repeat(\"%20\", Is(\"read-one-space\") ? 1 : text.Length - kept.Length)"),
    ("out var whole) ? whole : uri;", "out var whole) ? whole : Is(\"read-no-fallback\") ? null : uri;"),
    ("internal static string Escaped(Uri uri) => uri.IsAbsoluteUri", "internal static string Escaped(Uri uri) => Is(\"escaped-off\") ? uri.ToString() : uri.IsAbsoluteUri"),
    ("internal static string Visible(string text) => Unseen().Replace(text,", "internal static string Visible(string text) => Is(\"visible-space-only\") ? System.Text.RegularExpressions.Regex.Replace(text, @\" (?= |\\z)\", \"%20\") : Unseen().Replace(text,"),
    ("|| (part.Contains('%') && TryAbsolute(address, out var uri) && uri.AbsoluteUri.Contains(part, StringComparison.OrdinalIgnoreCase));",
     "|| (Is(\"holds-unescapes-the-needle\") ? part.Contains('%') && address.Contains(Uri.UnescapeDataString(part), StringComparison.OrdinalIgnoreCase)\n            : !Is(\"holds-stored-only\") && part.Contains('%') && TryAbsolute(address, out var uri) && uri.AbsoluteUri.Contains(part, StringComparison.OrdinalIgnoreCase));"),
])
edit("src/Kronikol/Query/CallPairing.cs", [
    ("RecordedUri.TryAbsolute(entry.Uri, out var uri) ? uri.PathAndQuery : entry.Uri;",
     "RecordedUri.Is(\"pairing-parses\") ? (entry.Uri.Contains(\"://\", StringComparison.Ordinal) && Uri.TryCreate(entry.Uri, UriKind.Absolute, out var own) ? own.PathAndQuery : entry.Uri)\n        : RecordedUri.TryAbsolute(entry.Uri, out var uri) ? uri.PathAndQuery : entry.Uri;"),
])
def off(name, expr, plain): return f"({R}.Is(\"{name}\") ? {plain} : {expr})"
edit("src/Kronikol/Query/ReportIndex.cs", [("return RecordedUri.Visible(Uri);", "return " + off("short-relative", "RecordedUri.Visible(Uri)", "Uri") + ";")])
edit("src/Kronikol/Query/QueryCommand.GroupBy.cs", [("QueryWriter.OneLine(RecordedUri.Visible(value), RouteWidth)", "QueryWriter.OneLine(" + off("route-cell", "RecordedUri.Visible(value)", "value") + ", RouteWidth)")])
edit("src/Kronikol/Query/QueryCommand.Payloads.cs", [("QueryWriter.OneLine(RecordedUri.Visible(interaction.Uri), 200)", "QueryWriter.OneLine(" + off("http-line", "RecordedUri.Visible(interaction.Uri)", "interaction.Uri") + ", 200)")])
edit("src/Kronikol/Query/QueryCommand.Search.cs", [("QueryWriter.OneLine(RecordedUri.Visible(interaction.Uri), 110)", "QueryWriter.OneLine(" + off("grep-line", "RecordedUri.Visible(interaction.Uri)", "interaction.Uri") + ", 110)")])
edit("src/Kronikol/Query/QueryCommand.NumberGrep.cs", [("QueryWriter.OneLine(RecordedUri.Visible(interaction.Uri), 100)", "QueryWriter.OneLine(" + off("number-grep-line", "RecordedUri.Visible(interaction.Uri)", "interaction.Uri") + ", 100)")])
edit("src/Kronikol/Query/QueryCommand.Diff.cs", [
    ("var shape = RecordedUri.Visible(pairing.Shape);", "var shape = " + off("diff-shape", "RecordedUri.Visible(pairing.Shape)", "pairing.Shape") + ";"),
    ("calls shaped {RecordedUri.Visible(pairing.Shape)} once", "calls shaped {" + off("diff-refusal", "RecordedUri.Visible(pairing.Shape)", "pairing.Shape").replace(":", ":", 1) + "} once"),
])
edit("src/Kronikol/Query/QueryCommand.Narrative.cs", [("var shape = RecordedUri.Visible(warmUp.Shape);", "var shape = " + off("flow-warm-up", "RecordedUri.Visible(warmUp.Shape)", "warmUp.Shape") + ";")])
edit("src/Kronikol/Query/QueryCommand.History.cs", [
    ('$"  new:  {InteractionShape.Shown(call)}"', '"  new:  " + ' + off("history-lines", "InteractionShape.Shown(call)", "call")),
    ('$"  gone: {InteractionShape.Shown(call)}"', '"  gone: " + ' + off("history-lines", "InteractionShape.Shown(call)", "call")),
])
edit("src/Kronikol/History/HistoryAnalyzer.cs", [("calls.Take(shown).Select(InteractionShape.Shown)", "calls.Take(shown).Select(call => " + off("history-evidence", "InteractionShape.Shown(call)", "call") + ")")])
edit("src/Kronikol/History/InteractionShape.cs", [("return path < 0 ? line :", "if (RecordedUri.Is(\"shown-whole-line\"))\n            return RecordedUri.Visible(line);\n        return path < 0 ? line :")])
edit("src/Kronikol/Reports/ReportGenerator.cs", [
    ("HtmlEncode(RecordedUri.Visible(row.Key.Path))", "HtmlEncode(" + off("background-table", "RecordedUri.Visible(row.Key.Path)", "row.Key.Path") + ")"),
    ("text.Append(RecordedUri.Visible(call.Shape))", "text.Append(" + off("tooltip", "RecordedUri.Visible(call.Shape)", "call.Shape") + ")"),
])
edit("src/Kronikol/Reports/DiagnosticReportGenerator.cs", [("{Escape(RecordedUri.Visible(r.Uri.ToString()))}", "{Escape(" + off("diagnostics-page", "RecordedUri.Visible(r.Uri.ToString())", "r.Uri.ToString()") + ")}")])
edit("src/Kronikol/Reports/FailuresDigestGenerator.cs", [(": RecordedUri.Visible(log.Uri.ToString());", ": " + off("digest-relative", "RecordedUri.Visible(log.Uri.ToString())", "log.Uri.ToString()") + ";")])
edit("src/Kronikol/Reports/Merge/MergeableReportReader.cs", [('Uri: RecordedUri.Read(GetString(element, "uri")) ?? new Uri("about:blank"),',
     'Uri: (RecordedUri.Is("merge-parses") ? (Uri.TryCreate(GetString(element, "uri"), UriKind.RelativeOrAbsolute, out var own) ? own : null) : RecordedUri.Read(GetString(element, "uri"))) ?? new Uri("about:blank"),')])
edit("src/Kronikol/Ingestion/InteractionMerger.cs", [("LastSegment(RecordedUri.Read(request.Uri)?.ToString() ?? request.Uri)", "LastSegment(" + off("fold-raw-text", "(RecordedUri.Read(request.Uri)?.ToString() ?? request.Uri)", "request.Uri") + ")")])
edit("src/Kronikol/Ingestion/InteractionRecord.cs", [
    ("new RecordedBefore(ParseMethod(Method), new Uri(AtUnknown(Uri)))", "new RecordedBefore(ParseMethod(Method), RecordedUri.Is(\"older-rules-repaired\") ? RecordedUri.Read(AtUnknown(Uri))! : new Uri(AtUnknown(Uri)))"),
    ("        if (RecordedUri.Read(uri) is { IsAbsoluteUri: true } read)\n            return read;\n",
     "        if (RecordedUri.Is(\"ingest-parses\") ? System.Uri.TryCreate(uri, UriKind.Absolute, out var own) : false)\n            return own!;\n        if (RecordedUri.Read(uri) is { IsAbsoluteUri: true } read)\n            return read;\n"),
    ("return hyphened ?? RecordedUri.Read(AtUnknown(uri))!;", "return hyphened ?? (RecordedUri.Is(\"unknown-unrepaired\") ? new Uri(AtUnknown(uri)) : RecordedUri.Read(AtUnknown(uri))!);"),
])
edit("src/Kronikol.Extensions.Otlp/MappedSpan.cs", [("var uri = InteractionRecord.AddressOf(Uri, out _);",
     "var uri = RecordedUri.Is(\"tap-drops-the-path\") ? (RecordedUri.Read(Uri) is { IsAbsoluteUri: true } own ? own : new Uri(\"http://unknown/\")) : InteractionRecord.AddressOf(Uri, out _);")])
for copy in ("templates/skills", ".claude/skills"):
    edit(copy + "/kronikol-test-debugging/scripts/query.py", [
        ('    unseen = r"', '    if os.environ.get("KRONIKOL_MUTANT") == "py-visible":\n        return address or ""\n    unseen = r"'),
        ('    escaped = quote(address,', '    if os.environ.get("KRONIKOL_MUTANT") == "py-holds":\n        return part.lower() in address.lower()\n    escaped = quote(address,'),
    ])
print("switched")
