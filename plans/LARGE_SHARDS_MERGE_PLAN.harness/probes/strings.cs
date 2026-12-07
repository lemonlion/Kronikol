// 5.35.0's Parse(string) path on a lone surrogate and on a leading U+FEFF; the throwing UTF-8 encoder R1 would use;
// and which of two repeated keys JsonElement.TryGetProperty finds.
using System.Text;
using System.Text.Json;

Try("JsonDocument.Parse(string), lone surrogate", () => { using var d = JsonDocument.Parse("{\"a\":\"x\uD800y\"}"); return d.RootElement.GetProperty("a").GetString()!; });
Try("JsonDocument.Parse(string), leading U+FEFF", () => { using var d = JsonDocument.Parse("\uFEFF{\"a\":1}"); return d.RootElement.GetRawText(); });
Try("UTF8Encoding(false, throw: true).GetBytes, lone surrogate", () => Convert.ToHexString(new UTF8Encoding(false, true).GetBytes("x\uD800y")));
Try("TryGetProperty with a repeated key", () => { using var d = JsonDocument.Parse("{\"a\":1,\"a\":2}"); return d.RootElement.GetProperty("a").GetRawText(); });

static void Try(string what, Func<string> f)
{
    try { Console.WriteLine($"{what}: {f()}"); }
    catch (Exception e) { Console.WriteLine($"{what}: {e.GetType().FullName} (is ArgumentException: {e is ArgumentException}; is JsonException: {e is JsonException}): {e.Message}"); }
}
