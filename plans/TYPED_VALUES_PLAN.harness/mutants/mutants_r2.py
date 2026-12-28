# The rules of the second release, `..` in a path, each broken once. Used as mutants_r1.py is, and with the same runner.
# usage: mutants_r2.py <worktree> on|off|count
import os, shutil, sys
root, mode = sys.argv[1], sys.argv[2]
Q = root + '/src/Kronikol/Query/'
M = [
('PathEngine', 'return segments.Count(s => s.Descend) > 1 ? found.Distinct(OneValue.Comparer) : found;', 'return segments.Count(s => s.Descend) > 1 && !{M} ? found.Distinct(OneValue.Comparer) : found;'),
('PathEngine', 'one.Path == other.Path && one.Value.Equals(other.Value);', 'one.Path == other.Path && ({M} || one.Value.Equals(other.Value));'),
('PathEngine', "                    if (i == text.Length || text[i] == '.')\n", "                    if (i == text.Length && !{M} || i < text.Length && text[i] == '.')\n"),
('PathEngine', "i < text.Length && text[i] == '.')\n                    {\n                        error = $\"`..` needs", "i < text.Length && text[i] == '.' && !{M})\n                    {\n                        error = $\"`..` needs"),
('PathEngine', '                if (descend)\n', '                if (descend && !{M})\n'),
('PathEngine', '            if (name == "*")\n', '            if (name == "*" && !{M})\n'),
('PathEngine', '            descend = false;\n        }\n    }\n', '            descend = descend && {M};\n        }\n    }\n'),
('PathEngine', 'if (segment.Wildcard || (segment.Name is { } name && JsonText.TryGetMember(element, name, out _)))', 'if (segment.Wildcard && !{M} || (segment.Name is { } name && JsonText.TryGetMember(element, name, out _)))'),
('PathEngine', '(segment.Name is { } name && JsonText.TryGetMember(element, name, out _))', '(segment.Name is { } name && ({M} ? element.TryGetProperty(name, out _) : JsonText.TryGetMember(element, name, out _)))'),
('PathEngine', 'Append(Written(crumb.Above), JsonText.NameOf(property))', 'Append(Written(crumb.Above), {M} ? property.Name : JsonText.NameOf(property))'),
('PathEngine', 'if (segment.Wildcard || segment.Index < element.GetArrayLength())', 'if (segment.Wildcard && !{M} || segment.Index < element.GetArrayLength())'),
('PathEngine', '|| segment.Index < element.GetArrayLength())', '|| segment.Index < element.GetArrayLength() && !{M})'),
('PathEngine', '                    if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)\n', '                    if (property.Value.ValueKind is JsonValueKind.Object || property.Value.ValueKind == JsonValueKind.Array && !{M})\n'),
('PathEngine', '                    if (item.ValueKind is JsonValueKind.Object or JsonValueKind.Array)\n', '                    if (item.ValueKind is JsonValueKind.Object || item.ValueKind == JsonValueKind.Array && !{M})\n'),
('PathEngine', 'Visit(item, new Crumb(crumb, null, index));', 'Visit(item, new Crumb({M} ? null : crumb, null, index));'),
('PathEngine', '        Visit(root, null);\n        return found;\n', '        Visit(root, null);\n        if ({M}) found.Reverse();\n        return found;\n'),
('PathEngine', 'if (segment.Name is not { } wanted || Holders(current, path, segment).Count > 0)', 'if (segment.Name is not { } wanted || !{M} && Holders(current, path, segment).Count > 0)'),
('PathEngine', '{Append("", wanted).TrimStart(\'.\')}', '{({M} ? wanted : Append("", wanted).TrimStart(\'.\'))}'),
('PathEngine', '.OrderBy(h => h.Edits)', '.OrderBy(h => {M} ? 0 : h.Edits)'),
('PathEngine', '                bestDistance = 0;\n', '                bestDistance = {M} ? 3 : 0;\n'),
('PathEngine', 'name.Length == 0 || name == "*" ||', 'name.Length == 0 || name == "*" && !{M} ||'),
('PathEngine', 'name.Length == 0 || name', 'name.Length == 0 && !{M} || name'),
('QueryCommand.Payloads', 'var fansOut = segments.Any(s => s.Wildcard || s.Descend);', 'var fansOut = segments.Any(s => s.Wildcard || s.Descend && !{M});'),
]
files = sorted({m[0] for m in M})
if mode == 'off':
    for f in files: shutil.move(Q + f + '.cs.orig', Q + f + '.cs')
    os.remove(Q + 'Mutant.cs'); sys.exit()
if mode == 'count': print(len(M)); sys.exit()
text = {f: open(Q + f + '.cs', encoding='utf-8', newline='').read() for f in files}
for n, (f, old, new) in enumerate(M, 1):
    assert text[f].count(old) == 1, (n, f, text[f].count(old), old)
    text[f] = text[f].replace(old, new.replace('{M}', f'Mutant.Is({n})'))
for f in files:
    shutil.copy2(Q + f + '.cs', Q + f + '.cs.orig'); open(Q + f + '.cs', 'w', encoding='utf-8', newline='').write(text[f])
open(Q + 'Mutant.cs', 'w').write('namespace Kronikol.Query;\ninternal static class Mutant\n{\n    private static readonly int On = int.Parse(Environment.GetEnvironmentVariable("MUTANT") ?? "0");\n    public static bool Is(int n) => On == n;\n}\n')
print(len(M), 'mutants in')
