// A service (/a) that makes one call of its own (/b), each stamped as Kronikol's taps stamp a call: DateTimeOffset.UtcNow.
var builder = WebApplication.CreateSlimBuilder(args); builder.Logging.ClearProviders();
var app = builder.Build(); var port = int.Parse(args[0]); app.Urls.Add($"http://127.0.0.1:{port}");
var client = new HttpClient();
static double Ms(DateTimeOffset t) => (t.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / 10000.0;
app.MapGet("/b", () => "b");
app.MapGet("/a", async (double? d) => { var aReq = DateTimeOffset.UtcNow; if (d > 0) { var w = System.Diagnostics.Stopwatch.StartNew(); while (w.Elapsed.TotalMilliseconds < d) { } } var bReq = DateTimeOffset.UtcNow; await client.GetStringAsync($"http://127.0.0.1:{port}/b"); var bRes = DateTimeOffset.UtcNow; return Results.Json(new { aReq = Ms(aReq), bReq = Ms(bReq), bRes = Ms(bRes), aRes = Ms(DateTimeOffset.UtcNow) }); });
app.MapGet("/now", () => Results.Json(new { at = Ms(DateTimeOffset.UtcNow) }));
app.MapGet("/stop", () => { app.Lifetime.StopApplication(); return "bye"; });
app.Run();
