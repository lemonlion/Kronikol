// Writes the lined-up bench's report as LinedUpPartsTests' fact 10 makes it, compressed (as the suite opens it) and plain
// (one HTML file whose page scripts a probe can edit), plus a small one for facts that count rather than time.
using Kronikol;
using Kronikol.Reports;
using static Kronikol.DefaultDiagramsFetcher;

var outDir = args[0];
Directory.CreateDirectory(outDir);
string[] p = ["c", "g", "s", "d"];

// ReportTestHelper.PlantUmlSource, whose notes a toggle draws again too: one layout more than the diagram in parts takes
const string SecondDiagram = """
    @startuml
    actor "Caller" as caller
    participant "OrderService" as svc
    participant "Database" as db

    caller -> svc : POST /api/orders
    note left
    Content-Type: application/json
    {"item":"Widget","qty":2}
    end note

    svc -> db : INSERT INTO Orders
    note left
    INSERT INTO Orders (Item, Qty)
    VALUES ('Widget', 2)
    end note
    db --> svc : OK
    svc --> caller : 201 Created
    note left
    {"id":"abc-123","status":"created"}
    end note
    @enduml
    """;

string PartsSource(int calls, Dictionary<int, int>? wide, bool notes, int extra = 0)
{
    var sb = new System.Text.StringBuilder();
    sb.Append("@startuml\n!pragma teoz true\nskinparam wrapWidth 800\nautonumber 1\n\n");
    sb.Append("actor \"Client\" as c\nparticipant \"Gateway\" as g\nparticipant \"Service\" as s\ndatabase \"Store\" as d\n\n");
    for (var k = 1; k <= calls; k++)
    {
        var (from, to) = (p[k % 3], p[k % 3 + 1]);
        var w = wide != null && wide.TryGetValue(k, out var n) ? " " + new string('w', n) : "";
        sb.Append($"{from} -> {to} : call{k}{w}\n{to} --> {from} : ok{k}\n");
        if (!notes) continue;
        sb.Append($"note right\n{{\n  \"call\": {k},\n  \"status\": \"ok\",\n  \"items\": [1, 2, 3],\n");
        for (var f = 1; f <= extra; f++) sb.Append($"  \"field{f}\": {f},\n");
        sb.Append("  \"done\": true\n}\nend note\n");
    }
    return sb.Append("@enduml").ToString();
}

void Write(string name, string source, int partHeight)
{
    Feature[] features = [new Feature { DisplayName = "Parts Feature", Scenarios = [
        new Scenario { Id = "p1", DisplayName = "Parts", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) },
        new Scenario { Id = "p2", DisplayName = "Short diagram", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) }] }];
    DiagramAsCode[] diagrams = [new("p1", "", source), new("p2", "", SecondDiagram)];
    var path = ReportGenerator.GenerateHtmlReport(diagrams, features, DateTime.UtcNow, DateTime.UtcNow, null, Path.Combine(outDir, name + ".html"),
        "Test Report", true, diagramFormat: DiagramFormat.PlantUml, plantUmlRendering: PlantUmlRendering.BrowserJs, browserFragmentMaxHeight: partHeight);
    File.WriteAllText(Path.Combine(outDir, name + ".plain.html"), HtmlReportFile.ReadPlain(path));
    Console.WriteLine($"{name}: {new FileInfo(path).Length / 1024} KB, plain {new FileInfo(Path.Combine(outDir, name + ".plain.html")).Length / 1024} KB");
}

Write("bench17", PartsSource(735, new() { [2] = 180 }, true), 12000);
// the shape of the bench at a size a fact can afford
Write("bench6", PartsSource(48, new() { [2] = 180 }, true), 2400);
// notes longer than the report's ten lines, so that Truncated and Expanded differ, a wide label in each gap
Write("toggle", PartsSource(12, new() { [2] = 100, [6] = 100, [10] = 100 }, true, 16), 2000);
