#:package Microsoft.Playwright@1.59.0
#:property PublishAot=false
// R2 acceptance (#244, plans/LARGE_SHARDS_MERGE_PLAN.md 7): open a merged report whose internal-flow map was too large for
// one JSON value, in Playwright's bundled Chromium, and open a popup from it. Usage: dotnet run --file popup_probe.cs -- <html>
using System.Diagnostics;
using Microsoft.Playwright;

var path = Path.GetFullPath(args[0]);
var clock = Stopwatch.StartNew();
using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
var page = await browser.NewPageAsync();
page.SetDefaultTimeout(900_000);
await page.GotoAsync(new Uri(path).AbsoluteUri, new() { Timeout = 900_000 });
await page.WaitForFunctionAsync("() => window.__kronikolReady === true", null, new() { Timeout = 900_000, PollingInterval = 200 });
Console.WriteLine($"ready after {clock.Elapsed.TotalSeconds:F1} s");

var element = await page.EvaluateAsync<string>("""
    () => { const p = JSON.parse(document.getElementById('iflow-segments').textContent);
            const list = p.has ? 'has' : 'hidden';
            return JSON.stringify({ list, ids: (p[list] || []).length, first: (p.has || [])[0] || null, zIsToken: typeof p.z === 'string' && p.z.charCodeAt(0) === 1 }); }
    """);
Console.WriteLine("segment element: " + element);

var loaded = await page.EvaluateAsync<string>("""
    async () => { const t = performance.now(); const map = await window._iflowLoadSegments(); const keys = Object.keys(map);
                  return JSON.stringify({ keys: keys.length, first: keys[0], ms: Math.round(performance.now() - t) }); }
    """);
Console.WriteLine("map loaded: " + loaded);

var id = await page.EvaluateAsync<string>("async () => { const p = JSON.parse(document.getElementById('iflow-segments').textContent); return (p.has && p.has[0]) || Object.keys(await window._iflowLoadSegments())[0]; }");
await page.EvaluateAsync("id => window._iflowShowPopup(id)", id);
var title = await page.Locator(".iflow-popup h3").First.TextContentAsync(new() { Timeout = 900_000 });
Console.WriteLine($"popup for {id}: \"{title}\"");
await page.Locator(".iflow-popup .iflow-diagram svg, .iflow-popup .iflow-flame").First.WaitForAsync(new() { Timeout = 900_000 });
var drawn = await page.EvaluateAsync<string>("() => { const s = document.querySelector('.iflow-popup .iflow-diagram svg'); return s ? 'svg ' + s.textContent.length + ' chars' : 'flame chart'; }");
Console.WriteLine($"popup drawn: {drawn}; total {clock.Elapsed.TotalSeconds:F1} s");
