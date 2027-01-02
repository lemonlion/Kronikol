#:package Kronikol@5.35.2
#:property TargetFramework=net10.0
#:property PublishAot=false
// What CaptureRedaction.Apply costs a record on the published 5.35.2, for p7-policy.cs to be read against.
using System.Diagnostics;
using Kronikol.Tracking;
var p = CaptureRedaction.Secrets();
static double Ns(Action a, int n) { for (var i = 0; i < n / 5; i++) a(); var t = Stopwatch.GetTimestamp(); for (var i = 0; i < n; i++) a(); return Stopwatch.GetElapsedTime(t).TotalNanoseconds / n; }
RequestResponseLog Log(string u) => new("t", "id", HttpMethod.Get, "{}", new Uri(u), [("Accept", "application/json"), ("Host", "h"), ("traceparent", "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01"), ("User-Agent", "x/1.0 (a; b)")], "Svc", "App", RequestResponseType.Request, Guid.Empty, Guid.Empty, false);
var a = Log("https://h.example/orders/12"); var b = Log("https://h.example/orders?page=2&size=50&sort=name"); var c = Log("https://acct.blob.core.windows.net/c/b?sv=2025-01-05&ss=b&srt=sco&sp=rl&se=2030-01-01T00%3A00%3A00Z&sig=Ab%2BC%2Fd%3D");
Console.WriteLine($"Apply, ns a record: no query {Ns(() => p.Apply(a), 200_000):F0}, an ordinary query {Ns(() => p.Apply(b), 200_000):F0}, a SAS URL {Ns(() => p.Apply(c), 100_000):F0}");
