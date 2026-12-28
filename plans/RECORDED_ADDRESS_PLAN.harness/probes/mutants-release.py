"""Puts every mutant of the two releases into one build, each behind KRONIKOL_MUTANT=<name>. Run it on a copy of the tree, never on the tree itself:
   python -I mutants.py <tree>
Those whose name begins with linux- are the same code on Windows, where a path is no absolute address whoever parses it."""
import sys, pathlib
root = pathlib.Path(sys.argv[1])
R = "global::Kronikol.Tracking.RecordedUri"
def edit(path, *pairs):
    p = root / path; b = p.read_bytes().decode()
    for old, new in pairs:
        assert b.count(old) == 1, (path, b.count(old), old[:110])
        b = b.replace(old, new)
    p.write_bytes(b.encode())
def off(name, expr, plain): return f"({R}.Is(\"{name}\") ? {plain} : {expr})"
def raw(path, *sites):
    """A site that prints an address: its mutant prints the stored text."""
    edit(path, *[(f"RecordedUri.Visible({arg})", off(name, f"RecordedUri.Visible({arg})", arg)) for name, arg in sites])

edit("src/Kronikol/Tracking/RecordedUri.cs",
    ("internal static partial class RecordedUri\n{\n", "internal static partial class RecordedUri\n{\n    internal static readonly string? Mutant = Environment.GetEnvironmentVariable(\"KRONIKOL_MUTANT\");\n    internal static bool Is(string mutant) => Mutant == mutant;\n\n"),
    ("if (!Uri.TryCreate(text, UriKind.RelativeOrAbsolute, out var uri))\n            return null;\n",
     "if (!Uri.TryCreate(text, Is(\"read-absolute\") ? UriKind.Absolute : UriKind.RelativeOrAbsolute, out var uri))\n            return null;\n        if (Is(\"read-no-repair\"))\n            return uri;\n"),
    ("|| !text.StartsWith(uri.Scheme + \":\", StringComparison.OrdinalIgnoreCase))", "|| (!Is(\"read-repairs-a-drive-path\") && !text.StartsWith(uri.Scheme + \":\", Is(\"read-scheme-case\") ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)))"),
    ("if (authority >= 0 && text.IndexOfAny", "if (!Is(\"read-repairs-a-host\") && authority >= 0 && text.IndexOfAny"),
    ("Enumerable.Repeat(\"%20\", text.Length - kept.Length)", "Enumerable.Repeat(\"%20\", Is(\"read-one-space\") ? 1 : text.Length - kept.Length)"),
    ("out var whole) ? whole : uri;", "out var whole) ? whole : Is(\"read-no-fallback\") ? null : uri;"),
    ("uri = address.Contains(\"://\", StringComparison.Ordinal) &&", "uri = (Is(\"absolute-without-authority\") || address.Contains(\"://\", StringComparison.Ordinal)) &&"),
    ("internal static string Visible(string text) => Unseen().Replace(text,", "internal static string Visible(string text) => Is(\"visible-space-only\") ? Regex.Replace(text, @\" (?= |\\z)\", \"%20\") : Is(\"visible-end-only\") ? Regex.Replace(text, @\"[\\p{Z}\\p{Cc}\\p{Cf}-[ ]]| (?=\\z)\", m => Uri.EscapeDataString(m.Value)) : Is(\"visible-every-space\") ? Regex.Replace(text, @\"[\\p{Z}\\p{Cc}\\p{Cf}]\", m => Uri.EscapeDataString(m.Value)) : Unseen().Replace(text,"),
    ("return In(address) || (Escape().IsMatch(part) && (In(Visible(address)) || (TryAbsolute(address, out var uri) && In(uri.AbsoluteUri))));",
     "if (Is(\"holds-unescapes-the-needle\"))\n            return In(address) || (Escape().IsMatch(part) && address.Contains(Uri.UnescapeDataString(part), StringComparison.OrdinalIgnoreCase));\n        if (Is(\"holds-stored-only\"))\n            return In(address);\n"
     "        return In(address) || ((Is(\"holds-without-an-escape\") || (Is(\"holds-any-percent\") ? part.Contains('%') : Escape().IsMatch(part))) && ((!Is(\"holds-not-as-shown\") && In(Visible(address))) || (!Is(\"holds-not-escaped\") && TryAbsolute(address, out var uri) && In(uri.AbsoluteUri))));"))
edit("src/Kronikol/Query/CallPairing.cs",
    ("InteractionEntry entry) => RecordedUri.TryAbsolute(entry.Uri, out var uri) ? uri.PathAndQuery : entry.Uri;",
     "InteractionEntry entry) => RecordedUri.Is(\"pairing-parses\") ? (entry.Uri.Contains(\"://\", StringComparison.Ordinal) && Uri.TryCreate(entry.Uri, UriKind.Absolute, out var own) ? own.PathAndQuery : entry.Uri)\n        : RecordedUri.TryAbsolute(entry.Uri, out var uri) ? uri.PathAndQuery : entry.Uri;"))
raw("src/Kronikol/Query/CallPairing.cs", ("describe-target", "target"))
raw("src/Kronikol/Query/ReportIndex.cs", ("short-relative", "Uri"))
raw("src/Kronikol/Query/QueryCommand.GroupBy.cs", ("route-cell", "value"), ("path-relative", "question < 0 ? uri : uri[..question]"))
raw("src/Kronikol/Query/QueryCommand.Payloads.cs", ("http-line", "interaction.Uri"))
raw("src/Kronikol/Query/QueryCommand.Search.cs", ("grep-line", "interaction.Uri"))
raw("src/Kronikol/Query/QueryCommand.NumberGrep.cs", ("number-grep-line", "interaction.Uri"))
edit("src/Kronikol/Query/QueryCommand.Payloads.cs", ("!RecordedUri.Holds(interaction.Uri, grep)", "!(RecordedUri.Is(\"filter-stored-only\") ? interaction.Uri.Contains(grep, StringComparison.OrdinalIgnoreCase) : RecordedUri.Holds(interaction.Uri, grep))"))
edit("src/Kronikol/Query/QueryCommand.Search.cs", ("RecordedUri.Holds(i.Uri, needle)", "(RecordedUri.Is(\"grep-stored-only\") ? i.Uri.Contains(needle, StringComparison.OrdinalIgnoreCase) : RecordedUri.Holds(i.Uri, needle))"))
edit("src/Kronikol/Query/QueryCommand.Diff.cs",
    ("matched on its shape {RecordedUri.Visible(pairing.Shape)} (the", "matched on its shape {" + off("diff-shape", "RecordedUri.Visible(pairing.Shape)", "pairing.Shape") + "} (the"),
    ("→ {RecordedUri.Visible(CallPairing.Target(pairing.PartnerCall!))}", "→ {" + off("diff-partner", "RecordedUri.Visible(CallPairing.Target(pairing.PartnerCall!))", "CallPairing.Target(pairing.PartnerCall!)") + "}"),
    ("calls shaped {RecordedUri.Visible(pairing.Shape)} once", "calls shaped {" + off("diff-refusal", "RecordedUri.Visible(pairing.Shape)", "pairing.Shape") + "} once"),
    ("OneLine(RecordedUri.Visible(CallPairing.Target(i)), 80)", "OneLine(" + off("diff-refusal-rows", "RecordedUri.Visible(CallPairing.Target(i))", "CallPairing.Target(i)") + ", 80)"))
raw("src/Kronikol/Query/QueryCommand.Narrative.cs", ("flow-warm-up", "warmUp.Shape"))
edit("src/Kronikol/Query/QueryCommand.History.cs",
    ('$"  {InteractionShape.Shown(call)}"', '"  " + ' + off("history-calls", "InteractionShape.Shown(call)", "call")),
    ('$"  new:  {InteractionShape.Shown(call)}"', '"  new:  " + ' + off("history-new", "InteractionShape.Shown(call)", "call")),
    ('$"  gone: {InteractionShape.Shown(call)}"', '"  gone: " + ' + off("history-gone", "InteractionShape.Shown(call)", "call")))
edit("src/Kronikol/History/HistoryAnalyzer.cs", ("calls.Take(shown).Select(InteractionShape.Shown)", "calls.Take(shown).Select(call => " + off("history-evidence", "InteractionShape.Shown(call)", "call") + ")"))
edit("src/Kronikol/History/InteractionShape.cs",
    ("        if (path < 0 && line.LastIndexOf(' ') is > 0 and var status)", "        if (path < 0 && !RecordedUri.Is(\"shown-needs-a-slash\") && line.LastIndexOf(' ') is > 0 and var status)"),
    (".TrimEnd(' ').LastIndexOfAny(' ', '/'));", ".TrimEnd(' ') is var before && RecordedUri.Is(\"shown-end-alone\") ? before.Length : line.AsSpan(0, status).TrimEnd(' ').LastIndexOfAny(' ', '/'));"),
    ("        return path < 0 ? line :", "        if (RecordedUri.Is(\"shown-whole-line\"))\n            return RecordedUri.Visible(line);\n        return path < 0 ? line :"))
raw("src/Kronikol/Reports/ReportGenerator.cs", ("background-table", "row.Key.Path"), ("tooltip", "call.Shape"))
raw("src/Kronikol/Reports/DiagnosticReportGenerator.cs", ("diagnostics-page", "r.Uri.ToString()"))
raw("src/Kronikol/Reports/FailuresDigestGenerator.cs", ("digest-relative", "log.Uri.ToString()"))
edit("src/Kronikol/Reports/Merge/MergeableReportReader.cs", ('Uri: RecordedUri.Read(GetString(element, "uri")) ?? new Uri("about:blank"),',
     'Uri: (RecordedUri.Is("merge-parses") ? (Uri.TryCreate(GetString(element, "uri"), UriKind.RelativeOrAbsolute, out var own) ? own : null) : RecordedUri.Read(GetString(element, "uri"))) ?? new Uri("about:blank"),'))
raw("src/Kronikol/Ingestion/IngestPipeline.cs", ("throwing-predicate", "record.Uri"))
edit("src/Kronikol/Ingestion/InteractionRecord.cs",
    *[(f"public required string {m} {{ get; init => field = value ?? \"\"; }}", f"public required string {m} {{ get; init => field = RecordedUri.Is(\"null-{m.lower()}\") ? value : value ?? \"\"; }}") for m in ("Uri", "ServiceName", "CallerName", "TestId")],
    ("init => field = value is not null && Array.Exists", "init => field = !RecordedUri.Is(\"null-header\") && value is not null && Array.Exists"),
    ("new RecordedBefore(ParseMethod(Method), new Uri(AtUnknown(Uri)))", "new RecordedBefore(ParseMethod(Method), RecordedUri.Is(\"older-rules-repaired\") ? RecordedUri.Read(AtUnknown(Uri))! : new Uri(AtUnknown(Uri)))"),
    ("        if (RecordedUri.Read(Schemed(uri)) is { IsAbsoluteUri: true } read)\n            return read;\n",
     "        if (RecordedUri.Is(\"ingest-parses\") ? System.Uri.TryCreate(uri, UriKind.Absolute, out var own) : false)\n            return own!;\n        if (RecordedUri.Read(RecordedUri.Is(\"ingest-without-a-scheme\") ? uri : Schemed(uri)) is { IsAbsoluteUri: true } read)\n            return read;\n"),
    ("return hyphened ?? RecordedUri.Read(AtUnknown(uri))!;", "return hyphened ?? (RecordedUri.Is(\"unknown-unrepaired\") ? new Uri(AtUnknown(uri)) : RecordedUri.Read(AtUnknown(uri))!);"),
    ("return RecordedUri.Read(uri[..colon].Replace('_', '-') + uri[colon..]) is { IsAbsoluteUri: true } mended ? mended : null;",
     "if (RecordedUri.Is(\"mended-unrepaired\"))\n            return System.Uri.TryCreate(uri[..colon].Replace('_', '-') + uri[colon..], UriKind.Absolute, out var own) ? own : null;\n        return RecordedUri.Read(uri[..colon].Replace('_', '-') + uri[colon..]) is { IsAbsoluteUri: true } mended ? mended : null;"))
edit("src/Kronikol.Extensions.Otlp/MappedSpan.cs", ("var uri = InteractionRecord.AddressOf(Uri, out _);",
     "var uri = RecordedUri.Is(\"tap-drops-the-path\") ? (RecordedUri.Read(Uri) is { IsAbsoluteUri: true } own ? own : new Uri(\"http://unknown/\")) : InteractionRecord.AddressOf(Uri, out _);"))
edit("src/Kronikol.Extensions.Otlp/SpanToInteractionMapper.cs", ("if (host is null && RecordedUri.Read(InteractionRecord.Schemed(url)) is { IsAbsoluteUri: true } parsed)",
     "if (host is null && (RecordedUri.Is(\"linux-span-host-parses\") ? (Uri.TryCreate(url, UriKind.Absolute, out var own) ? own : null) : RecordedUri.Read(RecordedUri.Is(\"span-host-without-a-scheme\") ? url : InteractionRecord.Schemed(url))) is { IsAbsoluteUri: true } parsed)"))
for copy in ("templates/skills", ".claude/skills"):
    edit(copy + "/kronikol-test-debugging/scripts/query.py",
        ('    unseen = r"', '    if os.environ.get("KRONIKOL_MUTANT") == "py-visible":\n        return address or ""\n    unseen = r"'),
        ('    forms = [address]\n', '    mutant = os.environ.get("KRONIKOL_MUTANT")\n    forms = [address]\n'),
        ('    if re.search("%[0-9A-Fa-f]{2}", part):\n        forms.append(visible(address))\n        if "://" in address:\n            forms.append(quote(address, safe="%/:?#[]@!$&\'()*+,;=-._~"))\n',
         '    if mutant != "py-holds-stored-only" and ("%" in part if mutant == "py-any-percent" else re.search("%[0-9A-Fa-f]{2}", part)):\n        if mutant != "py-holds-not-as-shown":\n            forms.append(visible(address))\n        if mutant != "py-holds-not-escaped" and ("://" in address or mutant == "py-relative-escaped"):\n            forms.append(quote(address, safe="%/:?#[]@!$&\'()*+,;=-._~" + ("|" if mutant == "py-pipe" else "")))\n'))
if (root / "src/Kronikol/Ingestion/InteractionMerger.cs").read_text(encoding="utf-8").count("RecordedUri.Read(request.Uri)"):   # the second release
    edit("src/Kronikol/Ingestion/InteractionMerger.cs", ("LastSegment(RecordedUri.Read(request.Uri)?.ToString() ?? request.Uri)", "LastSegment(" + off("fold-raw-text", "(RecordedUri.Read(request.Uri)?.ToString() ?? request.Uri)", "request.Uri") + ")"))
    edit("src/Kronikol/Tracking/RecordedUri.cs", ("internal static string Escaped(Uri uri) => uri.IsAbsoluteUri", "internal static string Escaped(Uri uri) => Is(\"escaped-off\") ? uri.ToString() : uri.IsAbsoluteUri"))
print("switched")
