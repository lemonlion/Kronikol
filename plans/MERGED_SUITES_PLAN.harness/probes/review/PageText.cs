using System.Text.RegularExpressions;
namespace Probe;
static class PageText
{
    /// <summary>The page's feature cards and its parameter tables, from the HTML as written, or decoded where the page is written compressed.</summary>
    public static string Tables(string html)
    {
        var text = Decode(html);
        var features = Regex.Matches(text, "<details class=\"feature\"").Count;
        var tables = Regex.Matches(text, "<table class=\"param-test-table\"").Count;
        var rows = Regex.Matches(text, "data-row-idx=\"\\d+\"").Count;
        return $"{features} feature card(s), {tables} parameter table(s), {rows} row(s)";
    }
    public static string Decode(string html)
    {
        // A compressed page holds its body as base64 zstd or gzip in script elements; the largest of them is the page.
        var found = Regex.Matches(html, "<script[^>]*id=\"([^\"]+)\"[^>]*>([A-Za-z0-9+/=\\s]{400,})</script>");
        var all = html;
        foreach (Match m in found)
        {
            try
            {
                var bytes = Convert.FromBase64String(Regex.Replace(m.Groups[2].Value, "\\s", ""));
                using var stream = Kronikol.Compression.ReportFileFormat.Open(new MemoryStream(bytes)).Stream;
                using var reader = new StreamReader(stream);
                all += reader.ReadToEnd();
            }
            catch { }
        }
        return all;
    }
}
