"""Adds one switch per mutation to a copy of the sources, read from KRONIKOL_MUTANT, so that one build runs them all (plan section 8).

Usage: python mutate.py <repo> <out>

Copies what src/Kronikol needs to build from <repo> to <out>, a folder that does not exist yet, and patches the copy; <repo> is only
read. Then build <out>/src/Kronikol, put its Kronikol.dll in a copy of the tests' output folder, and run BodyAddressTests and UnreadableValueTests once per
name of MUTANTS with KRONIKOL_MUTANT set to it (run-mutants.sh does the last two). `python mutate.py --names` prints them.
"""
import os
import shutil
import subprocess
import sys

MUTANTS = {
    "never-lengthen": "every body keeps 8 digits",
    "never-forty": "16 digits even where two bodies share them",
    "lengthen-all": "every body gets 16 digits",
    "address-and-length": "the index is keyed by address and length (the issue's second suggestion)",
    "ignore-trailer": "a compressed body is keyed by $h and $n alone",
    "inflate-all": "the scan inflates every compressed body",
    "no-join": "one text stored in two forms stays two entries",
    "appended": "a joined body's occurrences are appended, not put back in file order",
    "stale-call": "the calls of a joined body still lead to the entry it had",
    "damaged-by-text": "a damaged payload is named by the hash of what could be read alone",
    "trust-any-hash": "a $h that is no address is believed",
    "next-call-inherits": "a call that carries no body gets the last one read before it",
    "damaged-short": "two damaged payloads under one $h take 8 digits of what could be read, not all the rest",
    "white-space-kept": "white space at the end of a $z counts as base64",
    "escapes-kept": "a $z spelled with escapes is read as it stands in the file",
    "unhandled-value": "a value the JSON reader cannot give is not caught (found beside)",
    "read-the-file": "settling reads the file and not the copy the scan decoded",
    "no-longer-form": "an address longer than the printed one is not found",
    "no-shorter-form": "one shorter than the printed one is not found, and a shared one is not refused",
    "seven-digits": "an address of 7 digits is accepted",
    "prefix-unchecked": "the digits past the printed ones are not checked",
    "sizes-cut": "sizes counts by the first 8 digits",
    "diff-by-address": "diff compares the addresses",
    "one-address-both-sides": "across two runs each side prints the address its own report gives",
    "lengths-as-settled": "the same, only where the two have different lengths",
    "damaged-side-renamed": "a damaged side takes the address of what could be read of it",
    "no-false": "no byteIdentical: false where only the writing differs",
    "verdict-in-the-line": "the line for two bodies only written differently holds the words byte-identical",
    "last-of-a-name": "of a key an object repeats only the last value is compared",
    "first-match": "a shared address answers with the first of its bodies",
    "body-flag": "body --keys names --body again (B1)",
    "budget-unasked": "the footer of --keys names the whole body where the budget refuses it",
}

if sys.argv[1:] == ["--names"]:
    sys.stdout.buffer.write("".join(f"{name}\t{what}\n" for name, what in MUTANTS.items()).encode())
    sys.exit()

REPO, OUT = sys.argv[1], sys.argv[2]
assert not os.path.exists(OUT), f"{OUT} exists"
listed = subprocess.run(["git", "-C", REPO, "ls-files", "-z", "--cached", "--others", "--exclude-standard", "--", "src/Kronikol/",
                         "src/Directory.Build.props", "src/Directory.Build.targets", "Directory.Build.props", "Directory.Build.targets",
                         "Directory.Packages.props", "global.json", "nuget-readme.md", "THIRD-PARTY-NOTICES.md", "LICENSE", "templates/skills",
                         "*.png"], capture_output=True, check=True).stdout.decode().split("\0")
for name in filter(None, listed):
    if os.path.isfile(os.path.join(REPO, name)) and not name.startswith(("plans/", "docs/", "tests/", "examples/")):
        os.makedirs(os.path.dirname(os.path.join(OUT, name)) or OUT, exist_ok=True)
        shutil.copyfile(os.path.join(REPO, name), os.path.join(OUT, name))

used = set()


def sub(path, pairs):
    file = os.path.join(OUT, "src/Kronikol", path)
    text = open(file, "rb").read().decode("utf-8")
    for old, new in pairs:
        assert text.count(old) == 1, (path, text.count(old), old[:110])
        text = text.replace(old, new)
        used.update(name for name in MUTANTS if f'"{name}"' in new)
    open(file, "wb").write(text.encode("utf-8"))


sub("Reports/BodyDigest.cs", [
    ("namespace Kronikol.Reports;\n", """namespace Kronikol.Reports;

internal static class Mutant
{
    private static readonly string Which = Environment.GetEnvironmentVariable("KRONIKOL_MUTANT") ?? "";
    internal static bool Is(string name) => Which == name;
}
"""),
    ("sharing.Count < 2 ? Short :", 'sharing.Count < 2 || Mutant.Is("never-lengthen") ? Short :'),
    ("== sharing.Count ? Long : Whole;", '== sharing.Count || Mutant.Is("never-forty") ? Long : Whole;'),
])

sub("Query/ReportScanner.cs", [
    ("            index.Snapshot = snapshot;\n", '            if (!Mutant.Is("read-the-file")) index.Snapshot = snapshot;\n'),
    ("                _interaction = new InteractionEntry { Ordinal = _interactionOrdinal++ };\n                _body = null;\n",
     '                _interaction = new InteractionEntry { Ordinal = _interactionOrdinal++ };\n                if (!Mutant.Is("next-call-inherits")) _body = null;\n'),
    ("            if (!_bodyByKey.TryGetValue(key, out var body))\n            {", """            if (Mutant.Is("address-and-length") && key.Stored is null)
                key = new BodyKey(new BodyDigest(key.Digest.High & 0xFFFFFFFF00000000, 0, (uint)interaction.BodyLength), null);
            if (!_bodyByKey.TryGetValue(key, out var body))
            {"""),
    ("wrapper.Trailer ?? 0, wrapper.Trailer is null ? slice.Offset : -1",
     'Mutant.Is("ignore-trailer") ? 0 : wrapper.Trailer ?? 0, wrapper.Trailer is null && !Mutant.Is("ignore-trailer") ? slice.Offset : -1'),
    ("if (AddressOf(wrapper) is { } address && wrapper.Length is { } length)",
     'if (!Mutant.Is("inflate-all") && AddressOf(wrapper) is { } address && wrapper.Length is { } length)'),
    ("if ((AddressOf(wrapper) is null || wrapper.Length is null) && reader",
     'if ((Mutant.Is("inflate-all") || AddressOf(wrapper) is null || wrapper.Length is null) && reader'),
    ("out var digits) ? digits : null;", 'out var digits) ? digits : Mutant.Is("trust-any-hash") && wrapper.Hash is not null ? 0xc118u : null;'),
    ("var spelled = z.Length >= 6 ", 'var spelled = Mutant.Is("escapes-kept") ? 1 : z.Length >= 6 '),
    ("if (character is not (' ' or ", """if (Mutant.Is("white-space-kept") || character is not (' ' or """),
    ("group.Key + digest.Hex[BodyDigest.Short..]", 'group.Key + (Mutant.Is("damaged-short") ? digest.Hex[..BodyDigest.Short] : digest.Hex[BodyDigest.Short..])'),
    ("catch (InvalidOperationException exception)\n", 'catch (InvalidOperationException exception) when (!Mutant.Is("unhandled-value"))\n'),
    ("            if (shared is null)\n                return;\n", """            if (Mutant.Is("lengthen-all"))
            {
                index.Bodies.Clear();
                foreach (var body in _bodies)
                {
                    body.Digest ??= BodyDigest.Of(PayloadReader.Read(index, body.First) ?? "");
                    body.Hash = body.Digest.Value.Address(16);
                    index.Bodies.TryAdd(body.Hash, body);
                }
                return;
            }
            if (shared is null)
                return;
"""),
    ("if (!distinct.TryAdd(body.Digest.Value, body))", 'if (!distinct.TryAdd(body.Digest.Value, body) && !Mutant.Is("no-join"))'),
    ("digest.Address() == group.Key ?", 'Mutant.Is("damaged-by-text") || digest.Address() == group.Key ?'),
    ("                if (!joined.ContainsKey(body))\n                    index.Bodies.Add(body.Hash, body);", """                if (!joined.ContainsKey(body))
                    if (Mutant.Is("no-join") || Mutant.Is("never-lengthen")) index.Bodies.TryAdd(body.Hash, body); else
                    index.Bodies.Add(body.Hash, body);"""),
    ("            var grown = joined.Values.ToHashSet();\n", """            if (Mutant.Is("appended"))
            {
                foreach (var (body, into) in joined)
                    into.Occurrences.AddRange(body.Occurrences);
                foreach (var interaction in index.Scenarios.SelectMany(s => s.Interactions))
                    if (interaction.Carried is { } own && joined.TryGetValue(own, out var another))
                        interaction.Carried = another;
                return;
            }
            var grown = joined.Values.ToHashSet();
"""),
    ("                        interaction.Carried = body = other;\n", """                    {
                        body = other;
                        if (!Mutant.Is("stale-call")) interaction.Carried = other;
                    }
"""),
])

sub("Query/ReportIndex.cs", [
    ("digits.Length is < BodyDigest.Short or > BodyDigest.Whole", 'digits.Length > BodyDigest.Whole || digits.Length < (Mutant.Is("seven-digits") ? 7 : BodyDigest.Short)'),
    ("body => body.Hash.StartsWith(address, StringComparison.Ordinal)", 'body => (Mutant.Is("no-shorter-form") ? body.Hash == address : body.Hash.StartsWith(address, StringComparison.Ordinal))'),
    ("|| (address.StartsWith(body.Hash, StringComparison.Ordinal)", '|| (!Mutant.Is("no-longer-form") && address.StartsWith(body.Hash, StringComparison.Ordinal)'),
    ("&& DigestOf(body)?.Hex.StartsWith(digits, StringComparison.Ordinal) == true)", '&& (Mutant.Is("prefix-unchecked") || DigestOf(body)?.Hex.StartsWith(digits, StringComparison.Ordinal) == true))'),
])

sub("Query/ReportSizes.cs", [
    ("                Body(BodyDigest.Of(utf8), reader", '                Body(Mutant.Is("sizes-cut") ? new BodyDigest(BodyDigest.Of(utf8).High >> 32, 0, 0) : BodyDigest.Of(utf8), reader'),
    ("frame.Digest = BodyDigest.Of(text);", 'frame.Digest = Mutant.Is("sizes-cut") ? new BodyDigest(BodyDigest.Of(text).High >> 32, 0, 0) : BodyDigest.Of(text);'),
])

sub("Query/QueryCommand.Diff.cs", [
    ("        var same = string.Equals(a, b, StringComparison.Ordinal);\n", """        var same = Mutant.Is("diff-by-address") ? left.Hash == right.Hash : string.Equals(a, b, StringComparison.Ordinal);
        if (Mutant.Is("one-address-both-sides")) return (left, right);
        if (Mutant.Is("lengths-as-settled") && left.Hash.Length != right.Hash.Length) return (left, right);
"""),
    ("        if (string.Equals(left.Content, right.Content, StringComparison.Ordinal))\n",
     '        if (Mutant.Is("diff-by-address") ? left.Hash == right.Hash : string.Equals(left.Content, right.Content, StringComparison.Ordinal))\n'),
    ('            writer.Data("byteIdentical", false);\n', '            if (!Mutant.Is("no-false")) writer.Data("byteIdentical", false);\n'),
    ("            digest.Address(hash.Length - 2) == hash ?", '            Mutant.Is("damaged-side-renamed") || digest.Address(hash.Length - 2) == hash ?'),
    ('writer.Line("the bytes differ, but no value does: the two are only written differently");',
     'writer.Line((Mutant.Is("verdict-in-the-line") ? "not byte-identical: " : "") + "the bytes differ, but no value does: the two are only written differently");'),
    ("        if (before is [var one] && after is [var other])\n", """        if (Mutant.Is("last-of-a-name") && before.Length > 0 && after.Length > 0)
            DiffElements(rows, before[^1], after[^1], path);
        else if (before is [var one] && after is [var other])
"""),
])

sub("Query/QueryCommand.Payloads.cs", [
    ("namespace Kronikol.Query;\n", "using Kronikol.Reports;\n\nnamespace Kronikol.Query;\n"),
    ("        body = bodies.Count == 1 ? bodies[0] : null;", '        body = bodies.Count == 1 || bodies.Count > 1 && Mutant.Is("first-match") ? bodies[0] : null;'),
    ("(PastBudget(options, PayloadReader.Pretty(body)) ?", '(!Mutant.Is("budget-unasked") && PastBudget(options, PayloadReader.Pretty(body)) ?'),
    ('"without --keys for all"', 'Mutant.Is("body-flag") ? "--body for all" : "without --keys for all"'),
])

assert used == set(MUTANTS), set(MUTANTS) ^ used
print(f"{len(MUTANTS)} mutants in {OUT}")
