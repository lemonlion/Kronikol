// one scenario drawn by the whole pipeline (steps, database, events, headers), long enough to be drawn in parts
using Kronikol.Reports;
using Kronikol.Tests.EndToEnd;
Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", "off"); Environment.SetEnvironmentVariable("KRONIKOL_KEEP_RUNS", "off");
var outDir = args[0]; var tmp = Path.Combine(outDir, "tmp"); Directory.CreateDirectory(tmp);
foreach (var calls in args.Skip(1).Select(int.Parse))
{
    var url = DenseReportFixture.GenerateWithFlows(tmp, outDir, $"dense{calls}.html", features: 1, scenariosPerFeature: 1, callsPerScenario: calls, everyFilter: true, internalFlow: false);
    File.WriteAllText(Path.Combine(outDir, $"dense{calls}.plain.html"), HtmlReportFile.ReadPlain(new Uri(url).LocalPath));
    Console.WriteLine($"dense{calls}: {new FileInfo(new Uri(url).LocalPath).Length / 1024} KB");
}
