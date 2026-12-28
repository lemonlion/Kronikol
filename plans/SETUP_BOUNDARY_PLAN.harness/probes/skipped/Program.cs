// Setup calls that a suite's SetupVerbosity leaves out (a SQL statement classed Other, at Summarised): what stands in each Setup box drawn.
using Kronikol;
using Kronikol.PlantUml;
using Kronikol.Tracking;

static void Call(string id, string path, bool skippedInSetup, string body = "")
{
    var (trace, pair, uri) = (Guid.NewGuid(), Guid.NewGuid(), new Uri($"http://db/{path}"));
    foreach (var type in new[] { RequestResponseType.Request, RequestResponseType.Response })
        RequestResponseLogger.Log(new RequestResponseLog(id, id, "GET", body, uri, [], "DB", "Test", type, trace, pair, false)
        {
            SetupVariant = new PhaseVariant("GET", uri, body, [], Skip: skippedInSetup),
            ActionVariant = new PhaseVariant("GET", uri, body, [], Skip: false),
        });
}
static void Bar(string id, string text) =>
    DefaultTrackingDiagramOverride.InsertPlantUml(id, $"hnote across <<stepDelimiter>> #black:<color:white>{text}", DiagramMarkerKind.Step);

var random = new Random(196);
var big = new string(Enumerable.Range(0, 6000).Select(_ => (char)random.Next('a', 'z' + 1)).ToArray());
var shapes = new (string Name, Action<string> Setup)[]
{
    ("K1 the only setup call is left out", id => Call(id, "setup", true)),
    ("K2 one is left out and one is drawn", id => { Call(id, "setup0", true); Call(id, "setup1", false); }),
    ("K3 a Given draws, its And's only call is left out", id => { Bar(id, "Given a"); Call(id, "setup0", false); Bar(id, "And b"); Call(id, "setup1", true); }),
    ("K4 a big setup call splits the diagram, one left out", id => { Call(id, "setup0", false, big); Call(id, "setup1", true); }),
};
foreach (var (name, setup) in shapes)
{
    setup(name);
    DefaultTrackingDiagramOverride.StartAction(name);
    Bar(name, "When c");
    Call(name, "act", false);
    var logs = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == name);
    var boxes = new List<string>();
    foreach (var diagram in PlantUmlCreator.GetPlantUmlImageTagsPerTestId(logs, separateSetup: true).Single().PlantUmls)
    {
        var lines = diagram.PlainText.Replace("\r", "").Split('\n');
        var open = Array.FindIndex(lines, l => l.StartsWith("partition") && l.TrimEnd().EndsWith("Setup"));
        if (open < 0) { boxes.Add("no box"); continue; }
        var held = lines[open..Array.FindIndex(lines, open, l => l.Trim() == "end")];
        var bars = held.Where(l => l.Contains("<<stepDelimiter>>")).Select(l => l[(l.LastIndexOf('>') + 1)..]);
        boxes.Add($"a box of {held.Count(l => l.Contains("]> ") || l.Contains("]-> "))} arrow(s){string.Concat(bars.Select(b => $" + bar '{b.Trim()}'"))}");
    }
    Console.WriteLine($"{name,-54} {string.Join(" | ", boxes)}");
}
