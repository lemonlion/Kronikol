#:package Kronikol@5.35.2
#:package Kronikol.PlantUml.Ikvm@5.35.2
#:property TargetFramework=net10.0
#:property PublishAot=false
// A redacted value in an arrow's label, with the internal-flow link around it (the default) and without: what the source
// says, and what the Java engine draws. A label that ends in the replacement puts its "]" against the link's "]]".
using System.Text.RegularExpressions;
using System.Net;
using Kronikol;
using Kronikol.PlantUml;
using Kronikol.Tracking;

string[] urls =
[
    "https://svc.example/x?page=2&key=[REDACTED]",
    "https://svc.example/x?key=[REDACTED]&page=2",
    "https://svc.example/x?key=REDACTED",
    "https://svc.example/x?key=***",
    "https://svc.example/x?key=%5BREDACTED%5D",
    "https://svc.example/x?a=[REDACTED]&b=[REDACTED]",
    "https://svc.example/x?filter=[a]",              // an ordinary URL of today's with the same shape
    "https://svc.example/x?ids=[[1,2],[3]]",
];
foreach (var url in urls)
foreach (var linked in new[] { true, false })
{
    Guid t = Guid.NewGuid(), r = Guid.NewGuid();
    RequestResponseLog L(RequestResponseType type) => new("t", "id", HttpMethod.Get, null, new Uri(url), [], "Svc", "App", type, t, r, false, type == RequestResponseType.Response ? HttpStatusCode.OK : null);
    var source = PlantUmlCreator.GetPlantUmlImageTagsPerTestId([L(RequestResponseType.Request), L(RequestResponseType.Response)], internalFlowTracking: linked)
        .Single().PlantUmls.Single().PlainText;
    var line = source.Split('\n').First(l => l.Contains("GET:")).Trim();
    var svg = System.Text.Encoding.UTF8.GetString(IkvmPlantUmlRenderer.Render(source, PlantUmlImageFormat.Svg));
    var drawn = Regex.Matches(svg, "<text[^>]*>([^<]*)</text>").Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).Where(x => x.Contains("GET") || x.Contains("x?")).ToArray();
    var stray = Regex.Matches(svg, "<text[^>]*>([^<]*)</text>").Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).Where(x => x.Trim() is "]" or "]]" or "]]]").ToArray();
    Console.WriteLine($"{(linked ? "linked" : "plain "),-7} {url.Split('x', 3)[^1],-34} drawn: {string.Join(" | ", drawn),-52} stray: {string.Join(",", stray),-4} link: {Regex.IsMatch(svg, "href=\"#iflow-")}");
    if (linked) Console.WriteLine($"        source: {Regex.Replace(line, "iflow-[0-9a-f-]+", "iflow-ID")}");
}
