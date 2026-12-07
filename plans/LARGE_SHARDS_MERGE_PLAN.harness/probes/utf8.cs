// What 5.35.0's path (StreamReader -> string -> JsonDocument.Parse(string)) and a byte path (JsonDocument.ParseValue over raw bytes)
// make of invalid UTF-8 inside a JSON string, and whether StreamReader(Encoding.UTF8, detect: false) skips a UTF-8 BOM.
using System.Text;
using System.Text.Json;

byte[][] cases =
[
    [0x80],                    // lone continuation byte
    [0xC3],                    // sequence cut short
    [0xC0, 0xAF],              // overlong '/'
    [0xED, 0xA0, 0x80],        // encoded surrogate U+D800
];
foreach (var bad in cases)
{
    var json = Encoding.ASCII.GetBytes("{\"a\":\"x").Concat(bad).Concat(Encoding.ASCII.GetBytes("y\"}")).ToArray();
    string old;
    using (var r = new StreamReader(new MemoryStream(json), Encoding.UTF8, detectEncodingFromByteOrderMarks: false))
    using (var d = JsonDocument.Parse(r.ReadToEnd()))
        old = Show(d.RootElement.GetProperty("a").GetString()!);
    string now;
    try
    {
        var reader = new Utf8JsonReader(json, isFinalBlock: true, state: default);
        reader.Read();
        using var d = JsonDocument.ParseValue(ref reader);
        now = Show(d.RootElement.GetProperty("a").GetString()!);
    }
    catch (Exception e) { now = e.GetType().Name + ": " + e.Message; }
    Console.WriteLine($"{Convert.ToHexString(bad),-8} 5.35.0 path: {old,-24} byte path: {now}");
}
var bom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.ASCII.GetBytes("{\"a\":1}")).ToArray();
using (var r = new StreamReader(new MemoryStream(bom), Encoding.UTF8, detectEncodingFromByteOrderMarks: false))
    Console.WriteLine("UTF-8 BOM through StreamReader: first char U+" + ((int)r.ReadToEnd()[0]).ToString("X4"));
try { var rd = new Utf8JsonReader(bom); rd.Read(); Console.WriteLine("UTF-8 BOM through Utf8JsonReader: read " + rd.TokenType); }
catch (Exception e) { Console.WriteLine("UTF-8 BOM through Utf8JsonReader: " + e.GetType().Name); }

static string Show(string s) => string.Join(" ", s.Select(c => ((int)c).ToString("X4")));
