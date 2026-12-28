#:property PublishAot=false
#:property Nullable=enable
#:property InvariantGlobalization=false
using System.Runtime.InteropServices;
using System.Text;

// What a report's data file loses of an address: the run writes Uri.ToString(), and a reader parses that text again.
// For every escaped byte and a set of multi-byte characters, in every position, does the text parse back to the address
// the run captured (same PathAndQuery, same AbsoluteUri)?
Console.WriteLine($"{RuntimeInformation.FrameworkDescription}, {RuntimeInformation.RuntimeIdentifier}");

var singles = Enumerable.Range(0, 256).Select(b => ($"%{b:X2}", $"byte {b:X2}")).ToList();
(string, string)[] multi =
[
    (Esc("\u00E9"), "U+00E9 e acute"),
    (Esc("e\u0301"), "e + U+0301 combining acute (NFD)"),
    (Esc("\u00A0"), "U+00A0 no-break space"),
    (Esc("\u1680"), "U+1680 ogham space"),
    (Esc("\u2003"), "U+2003 em space"),
    (Esc("\u200B"), "U+200B zero-width space"),
    (Esc("\u200D"), "U+200D zero-width joiner"),
    (Esc("\u200E"), "U+200E left-to-right mark"),
    (Esc("\u200F"), "U+200F right-to-left mark"),
    (Esc("\u2028"), "U+2028 line separator"),
    (Esc("\u2029"), "U+2029 paragraph separator"),
    (Esc("\u202A"), "U+202A LRE"),
    (Esc("\u202B"), "U+202B RLE"),
    (Esc("\u202C"), "U+202C PDF"),
    (Esc("\u202D"), "U+202D LRO"),
    (Esc("\u202E"), "U+202E RLO"),
    (Esc("\u2066"), "U+2066 LRI"),
    (Esc("\u2069"), "U+2069 PDI"),
    (Esc("\u061C"), "U+061C arabic letter mark"),
    (Esc("\u3000"), "U+3000 ideographic space"),
    (Esc("\uFEFF"), "U+FEFF byte order mark"),
    (Esc("\u0085"), "U+0085 next line"),
    (Esc("\uE000"), "U+E000 private use"),
    (Esc("\uFFFD"), "U+FFFD replacement"),
    (Esc("\uFDD0"), "U+FDD0 noncharacter"),
    (Esc("\U0001F600"), "U+1F600 emoji"),
    (Esc("\U0001F468\u200D\U0001F469"), "emoji ZWJ sequence"),
    ("%20%20", "two spaces"),
    ("%20%09", "space, tab"),
    ("%2520", "an escaped percent then 20"),
    ("%252520", "escaped twice"),
    ("%25", "an escaped percent"),
    ("%5C%20", "backslash, space"),
];
static string Esc(string s) => string.Concat(Encoding.UTF8.GetBytes(s).Select(b => $"%{b:X2}"));

(string Name, Func<string, string> Build)[] positions =
[
    ("path end", c => "http://h/search/foo" + c),
    ("path middle", c => "http://h/foo" + c + "/bar"),
    ("path segment start", c => "http://h/" + c + "foo"),
    ("query end", c => "http://h/q?a=foo" + c),
    ("query middle", c => "http://h/q?a=foo" + c + "&b=1"),
    ("fragment end", c => "http://h/q#foo" + c),
    ("spanner path end", c => "spanner://p/foo" + c),
    ("spanner path middle", c => "spanner://p/foo" + c + "/bar"),
    ("empty-host path end", c => "redis:///0/foo" + c),
];

var summary = new Dictionary<string, List<string>>();
foreach (var (name, build) in positions)
{
    var lost = new List<string>();
    foreach (var (escape, label) in singles.Concat(multi))
    {
        var sent = build(escape);
        if (!Uri.TryCreate(sent, UriKind.Absolute, out var captured)) { lost.Add($"{label}: not an address"); continue; }
        var stored = captured.ToString();
        if (!Uri.TryCreate(stored, UriKind.Absolute, out var read)) { lost.Add($"{label}: stored text does not parse: {Show(stored)}"); continue; }
        if (read.AbsoluteUri != captured.AbsoluteUri)
            lost.Add($"{label}: captured {captured.AbsoluteUri}  stored {Show(stored)}  read {read.AbsoluteUri}");
    }
    Console.WriteLine();
    Console.WriteLine($"== {name}: {lost.Count} of {singles.Count + multi.Length} do not come back");
    foreach (var line in lost)
        Console.WriteLine("   " + line);
}

static string Show(string s) => "\"" + string.Concat(s.Select(c => c is < ' ' or > '~' ? $"\\u{(int)c:X4}" : c.ToString())) + "\"";
