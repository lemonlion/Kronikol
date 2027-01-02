#pragma warning disable CS0618 // pins the monospace note control, obsolete until 4.0.0 removes it
using Kronikol.ComponentDiagram;
using Kronikol.InternalFlow;
using Kronikol.PlantUml;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tracking;
using static Kronikol.DefaultDiagramsFetcher;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// Shared helper for generating test reports with diagrams for Playwright tests.
/// </summary>
public static class ReportTestHelper
{
    /// <summary>
    /// The start states the fixtures here were written for: headers shown and notes as JSON, as 3.x reports opened,
    /// and assertions hidden with payloads truncated at 40 lines, as 4.x reports opened. 4.0.0 opens a report with
    /// headers hidden and notes as YAML (<c>plans/V4_PLAN.md</c> R8), and 5.0.0 with assertions shown and payloads
    /// truncated at 10 lines (the owner, 2026-10-19). A fixture whose facts drive those controls from the older start
    /// pins it, so each fact starts where it was written to start; the current start itself is pinned by
    /// <c>ToggleDefaultsTests</c>.
    /// </summary>
    public static readonly ResolvedToggleDefaults ClassicStart =
        ResolvedToggleDefaults.BuiltIn with
        {
            HeadersShown = true, NotePayloadFormat = NotePayloadFormat.Json, AssertionsShown = false,
            TruncateLines = TruncateLineCount.Lines40
        };

    /// <summary>
    /// <paramref name="start"/> with every payload drawn in full (<see cref="ResolvedToggleDefaults.PayloadScrollLines"/>
    /// at 0), as through 5.3. Since 5.4.0 an expanded payload longer than 40 body lines is drawn 40 lines tall, with its
    /// whole body in a scroll box (<c>plans/LONG_NOTE_SCROLL_PLAN.md</c>). A fixture whose facts need a long note drawn in
    /// full (cut across diagrams, a diagram drawn in parts by it, buttons following its height) pins this; the capped
    /// drawing is <c>LongPayloadScrollTests</c>'. Fixtures whose facts pass either way stay on the default.
    /// </summary>
    public static ResolvedToggleDefaults InFull(ResolvedToggleDefaults start) => start with { PayloadScrollLines = 0 };

    private const string PlantUmlSource = """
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

    /// <summary>
    /// A wide PlantUML diagram with many participants that exceeds typical container widths.
    /// Used by zoom tests that need a diagram wider than the viewport.
    /// </summary>
    private const string WidePlantUmlSource = """
        @startuml
        participant "AuthenticationService" as a1
        participant "AuthorizationEngine" as a2
        participant "UserProfileManager" as a3
        participant "OrderProcessingUnit" as a4
        participant "InventoryTracker" as a5
        participant "PaymentGateway" as a6
        participant "NotificationHub" as a7
        participant "AuditLogService" as a8
        participant "CacheManager" as a9
        participant "ExternalApiClient" as a10
        participant "ReportingEngine" as a11
        participant "DataWarehouse" as a12
        participant "EventStreamProcessor" as a13
        participant "ConfigurationStore" as a14

        a1 -> a2 : validatePermissions
        a2 -> a3 : getUserProfile
        a3 -> a4 : processOrder
        a4 -> a5 : checkInventory
        a5 -> a6 : processPayment
        a6 -> a7 : sendNotification
        a7 -> a8 : logActivity
        a8 -> a9 : updateCache
        a9 -> a10 : callExternalApi
        a10 -> a11 : generateReport
        a11 -> a12 : storeResults
        a12 -> a13 : processEventStream
        a13 -> a14 : getConfiguration
        a14 --> a1 : complete
        @enduml
        """;

    public static (Feature[] Features, DiagramAsCode[] Diagrams) CreateTestData()
    {
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Order Feature",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "t1", DisplayName = "Create order successfully", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(2),
                        Tags = ["Smoke", "API"],
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "the system is running", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "When", Text = "I create an order", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "the order is created", Status = ExecutionResult.Passed }
                        ]
                    },
                    new Scenario
                    {
                        Id = "t2", DisplayName = "Delete order fails gracefully", IsHappyPath = false,
                        Result = ExecutionResult.Failed, Duration = TimeSpan.FromSeconds(5),
                        Tags = ["API"],
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "the system is running", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "When", Text = "I delete a non-existent order", Status = ExecutionResult.Failed },
                            new ScenarioStep { Keyword = "Then", Text = "an error is returned", Status = ExecutionResult.Skipped }
                        ]
                    },
                    new Scenario
                    {
                        Id = "t3", DisplayName = "List orders returns paginated results", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Tags = ["Smoke"]
                    }
                ]
            },
            new Feature
            {
                DisplayName = "Payment Feature",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "t4", DisplayName = "Process payment", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromMilliseconds(500)
                    },
                    new Scenario
                    {
                        Id = "t5", DisplayName = "Refund payment", IsHappyPath = false,
                        Result = ExecutionResult.Skipped, Duration = TimeSpan.FromMilliseconds(100)
                    }
                ]
            }
        };

        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", PlantUmlSource),
            new DiagramAsCode("t2", "", PlantUmlSource)
        };

        return (features, diagrams);
    }

    public static string GenerateReport(string tempDir, string outputDir, string fileName)
    {
        var (features, diagrams) = CreateTestData();

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// A report long enough that a jump into its middle crosses features the browser has never drawn, and
    /// leaves more below than a screen, so a jump that overshoots to the bottom of the page cannot still
    /// show its target: <paramref name="featureCount"/> closed features, "Feature 01" onwards, of three scenarios each
    /// ("Scenario 01.1" to "Scenario 01.3"). No scenario has a diagram, so a scenario's height is its step
    /// alone and does not change once a jump has landed on it. Each feature has a category of its own,
    /// which gives the filter panel many rows to fold at a phone's width. The scenarios
    /// <paramref name="failing"/> names fail with one message, so they form one failure cluster.
    /// </summary>
    public static string GenerateLongReport(string tempDir, string outputDir, string fileName,
        int featureCount = 60, params string[] failing)
    {
        var features = Enumerable.Range(1, featureCount).Select(f => new Feature
        {
            DisplayName = $"Feature {f:00}",
            Scenarios = Enumerable.Range(1, 3).Select(s =>
            {
                var name = $"Scenario {f:00}.{s}";
                var result = failing.Contains(name) ? ExecutionResult.Failed : ExecutionResult.Passed;
                return new Scenario
                {
                    Id = $"f{f}s{s}", DisplayName = name, Result = result,
                    Duration = TimeSpan.FromMilliseconds(10 * s), Tags = [$"area-{f:00}"],
                    ErrorMessage = result == ExecutionResult.Failed ? "the batch was not baked" : null,
                    Steps = [new ScenarioStep { Keyword = "Then", Text = "it bakes", Status = result }]
                };
            }).ToArray()
        }).ToArray();

        var path = ReportGenerator.GenerateHtmlReport(
            [], features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Long Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    public static string GenerateReportWithWideDiagram(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", WidePlantUmlSource),
            new DiagramAsCode("t2", "", WidePlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// One scenario ("Several diagrams") whose diagram is both wider than the page and long enough for the page to draw
    /// it in parts: fourteen participants and 260 calls with their replies, two parts at a 1920 px viewport. With
    /// <paramref name="headerNotes"/> every 40th call carries a note with a header line, so the headers toggle draws
    /// the diagram again.
    /// </summary>
    public static string GenerateReportWithWideDiagramInParts(string tempDir, string outputDir, string fileName, bool headerNotes = false)
    {
        var participants = string.Join("\n", Enumerable.Range(1, 14).Select(i => $"participant \"WideParticipantNumber{i}\" as a{i}"));
        var calls = string.Join("\n", Enumerable.Range(1, 260).Select(i =>
            $"a{1 + i % 13} -> a{2 + i % 13} : call {i}\n"
            + (headerNotes && i % 40 == 0 ? $"note left\n<color:gray>[X-Call={i}]\n\n{{\"call\": {i}}}\nend note\n" : "")
            + $"a{2 + i % 13} --> a{1 + i % 13} : reply {i}"));
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Zoom Feature",
                Scenarios =
                [
                    new Scenario { Id = "t1", DisplayName = "Several diagrams", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) }
                ]
            }
        };
        var diagrams = new[] { new DiagramAsCode("t1", "", $"@startuml\n{participants}\n{calls}\n@enduml") };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// One scenario ("Several diagrams") whose diagram is wider than the page and carries one long note, cut to the line
    /// limit until it is expanded: fourteen participants, the note of <paramref name="noteLines"/> payload lines on the
    /// first call, then six calls. Expanded, a note of 900 lines makes the diagram tall enough to be drawn in parts. With
    /// <paramref name="headerLine"/> the note starts with a header line, so the headers toggle draws the diagram again.
    /// </summary>
    public static string GenerateReportWithWideLongNoteDiagram(string tempDir, string outputDir, string fileName, int noteLines,
        bool headerLine = false)
    {
        var participants = string.Join("\n", Enumerable.Range(1, 14).Select(i => $"participant \"WideParticipantNumber{i}\" as a{i}"));
        var note = "note left\n" + (headerLine ? "<color:gray>[X-Request=long]\n\n" : "") + "{\n"
            + string.Join("\n", Enumerable.Range(1, noteLines).Select(k => $"  \"field{k}\": \"value {k}\",")) + "\n}\nend note\n";
        var calls = string.Join("\n", Enumerable.Range(1, 6).Select(i =>
            $"a{1 + i % 13} -> a{2 + i % 13} : call {i}\na{2 + i % 13} --> a{1 + i % 13} : reply {i}"));
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Zoom Feature",
                Scenarios =
                [
                    new Scenario { Id = "t1", DisplayName = "Several diagrams", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) }
                ]
            }
        };
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", $"@startuml\n{participants}\na3 -> a4 : request with a long body\n{note}a4 --> a3 : reply\n{calls}\n@enduml")
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            // a long note drawn in full: its facts need it to draw the diagram in parts
            toggleDefaults: InFull(ResolvedToggleDefaults.BuiltIn));

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// A feature of <paramref name="scenarios"/> scenarios ("Wide diagram 01" on), each a diagram wider than the page
    /// (fourteen participants) and taller than the window, drawn whole: <paramref name="calls"/> calls with their replies,
    /// each request with a note whose first line is a header line, so the headers toggle draws every diagram again and
    /// each grows. The report a reader reads down with diagrams above the one they read (<c>plans/TOGGLE_JUMP_PLAN.md</c>,
    /// the harness's <c>wide-many</c>); sequence diagrams only, which a CI runner draws a few a second. With
    /// <paramref name="firstInParts"/> the first scenario's diagram is long enough for the page to draw it in parts: 260
    /// calls, every 40th with such a note. <paramref name="labelWords"/>, when given, ends every call's label.
    /// </summary>
    public static string GenerateReportWithTallWideDiagrams(string tempDir, string outputDir, string fileName, int scenarios = 8,
        int calls = 40, bool firstInParts = false, string? labelWords = null)
    {
        var participants = string.Join("\n", Enumerable.Range(1, 14).Select(i => $"participant \"WideParticipantNumber{i}\" as a{i}"));
        var words = labelWords is null ? "" : " " + labelWords;
        string Call(int s, int i, bool note) => $"a{1 + (i + s) % 13} -> a{2 + (i + s) % 13} : call {i}{words}\n"
            + (note ? $"note left\n<color:gray>[X-Request=s{s}c{i}]\n\n{{\n  \"field\": \"value {i}\"\n}}\nend note\n" : "")
            + $"a{2 + (i + s) % 13} --> a{1 + (i + s) % 13} : reply {i}";
        string Body(int s) => firstInParts && s == 1
            ? string.Join("\n", Enumerable.Range(1, 260).Select(i => Call(s, i, i % 40 == 0)))
            : string.Join("\n", Enumerable.Range(1, calls).Select(i => Call(s, i, true)));
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Wide Feature",
                Scenarios = Enumerable.Range(1, scenarios).Select(s => new Scenario
                {
                    Id = "w" + s, DisplayName = $"Wide diagram {s:00}", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1)
                }).ToArray()
            }
        };
        var diagrams = Enumerable.Range(1, scenarios)
            .Select(s => new DiagramAsCode("w" + s, "", $"@startuml\n{participants}\n{Body(s)}\n@enduml")).ToArray();

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// The owner's case for zooming every diagram (<c>plans/ZOOM_EVERY_DIAGRAM_PLAN.md</c>): the first scenario's
    /// diagram is wider than the page ("Create order successfully", fourteen participants) and the second's fits it
    /// ("Delete order fails gracefully", three).
    /// </summary>
    public static string GenerateReportWithWideThenFittingDiagram(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", WidePlantUmlSource),
            new DiagramAsCode("t2", "", PlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// The participants of <see cref="PartsSource"/>: a caller, two services and a store, each of its own kind, so a
    /// gap between two of them starts from a width of its own.
    /// </summary>
    public static readonly string[] PartsParticipants = ["c", "g", "s", "d"];

    /// <summary>
    /// A generated-looking sequence diagram (teoz, numbered) for the facts on a diagram drawn in parts: four participants
    /// (<see cref="PartsParticipants"/>) and <paramref name="calls"/> calls with their replies, call k from participant
    /// k % 3 to the next, labelled <c>callk</c> and <c>okk</c> (one word each: under <c>wrapWidth</c> the engine paints each
    /// word of a label as a text of its own). <paramref name="wideCalls"/> gives call k (1-based) that many "w"s after its
    /// label; <paramref name="replyNotes"/> puts a six-line note right of every reply, and <paramref name="extraNoteFields"/>
    /// makes each that many lines longer (past the report's ten lines, Truncated and Expanded draw it differently).
    /// </summary>
    public static string PartsSource(int calls, IReadOnlyDictionary<int, int>? wideCalls = null, bool replyNotes = false,
        int extraNoteFields = 0)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("@startuml\n!pragma teoz true\nskinparam wrapWidth 800\nautonumber 1\n\n");
        sb.Append("actor \"Client\" as c\nparticipant \"Gateway\" as g\nparticipant \"Service\" as s\ndatabase \"Store\" as d\n\n");
        for (var k = 1; k <= calls; k++)
        {
            var from = PartsParticipants[k % 3];
            var to = PartsParticipants[k % 3 + 1];
            var wide = wideCalls != null && wideCalls.TryGetValue(k, out var n) ? " " + new string('w', n) : "";
            sb.Append($"{from} -> {to} : call{k}{wide}\n");
            sb.Append($"{to} --> {from} : ok{k}\n");
            if (replyNotes)
            {
                sb.Append($"note right\n{{\n  \"call\": {k},\n  \"status\": \"ok\",\n  \"items\": [1, 2, 3],\n");
                for (var f = 1; f <= extraNoteFields; f++) sb.Append($"  \"field{f}\": {f},\n");
                sb.Append("  \"done\": true\n}\nend note\n");
            }
        }
        sb.Append("@enduml");
        return sb.ToString();
    }

    /// <summary>
    /// One scenario ("Parts") whose diagram (<paramref name="source"/>, by default <see cref="PartsSource"/> of 30 calls)
    /// the page draws in parts: the page's part height is set to <paramref name="partHeight"/> px, and it estimates 45 px a
    /// message, so 900 px cuts the diagram every ten calls. A second scenario follows with a short diagram that
    /// fits ("Short diagram", which the report lists after "Parts"), so the page has room below the diagram in parts.
    /// </summary>
    public static string GenerateReportWithDiagramInParts(string tempDir, string outputDir, string fileName,
        string? source = null, int partHeight = 900)
    {
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Parts Feature",
                Scenarios =
                [
                    new Scenario { Id = "p1", DisplayName = "Parts", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) },
                    new Scenario { Id = "p2", DisplayName = "Short diagram", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) }
                ]
            }
        };
        var diagrams = new[]
        {
            new DiagramAsCode("p1", "", source ?? PartsSource(30)),
            new DiagramAsCode("p2", "", PlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            browserFragmentMaxHeight: partHeight);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// One scenario ("Several diagrams") whose diagram has two calls and one note: a header line, then a body of one
    /// word, "Accepted". Folded with the headers hidden, the note's preview is the whole of what it shows.
    /// </summary>
    public static string GenerateReportWithShortNoteAndHeader(string tempDir, string outputDir, string fileName)
    {
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Note Feature",
                Scenarios =
                [
                    new Scenario { Id = "t1", DisplayName = "Several diagrams", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) }
                ]
            }
        };
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "",
                "@startuml\nparticipant \"Caller\" as a1\nparticipant \"Kitchen\" as a2\na1 -> a2 : order\nnote right\n<color:gray>[X-Request=long]\n\nAccepted\nend note\na2 --> a1 : accepted\n@enduml")
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// One scenario ("Several diagrams") whose diagram is narrow, three participants, but carries one note of
    /// <paramref name="noteLines"/> lines of about 300 characters: shown, cut to the line limit or whole, the note makes
    /// the diagram wider than the page, and folded to its one-line preview the diagram fits its box. After the note come
    /// <paramref name="callPairs"/> calls with their replies between the three participants.
    /// </summary>
    public static string GenerateReportWithNarrowDiagramAndWideNote(string tempDir, string outputDir, string fileName,
        int noteLines, int callPairs)
    {
        var filler = new string('x', 280);
        var note = "note right\n{\n"
            + string.Join("\n", Enumerable.Range(1, noteLines).Select(k => $"  \"field{k}\": \"{filler}\",")) + "\n}\nend note\n";
        var calls = string.Join("\n", Enumerable.Range(1, callPairs).Select(i =>
            $"a{1 + i % 2} -> a{2 + i % 2} : call {i}\na{2 + i % 2} --> a{1 + i % 2} : reply {i}"));
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Zoom Feature",
                Scenarios =
                [
                    new Scenario { Id = "t1", DisplayName = "Several diagrams", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) }
                ]
            }
        };
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "",
                $"@startuml\nparticipant \"Caller\" as a1\nparticipant \"Kitchen\" as a2\nparticipant \"Store\" as a3\na1 -> a2 : request with a long body\n{note}a2 --> a1 : reply\n{calls}\n@enduml")
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// A wide PlantUML diagram that also contains notes (for testing zoom + note interaction).
    /// </summary>
    private const string WideWithNotesPlantUmlSource = """
        @startuml
        participant "AuthenticationService" as a1
        participant "AuthorizationEngine" as a2
        participant "UserProfileManager" as a3
        participant "OrderProcessingUnit" as a4
        participant "InventoryTracker" as a5
        participant "PaymentGateway" as a6
        participant "NotificationHub" as a7
        participant "AuditLogService" as a8
        participant "CacheManager" as a9
        participant "ExternalApiClient" as a10
        participant "ReportingEngine" as a11
        participant "DataWarehouse" as a12
        participant "EventStreamProcessor" as a13
        participant "ConfigurationStore" as a14

        a1 -> a2 : validatePermissions
        note left
        Authorization request
        {"user":"admin","action":"create"}
        end note
        a2 -> a3 : getUserProfile
        a3 -> a4 : processOrder
        note left
        Order payload
        {"item":"Widget","qty":2}
        end note
        a4 -> a5 : checkInventory
        a5 -> a6 : processPayment
        a6 -> a7 : sendNotification
        a7 -> a8 : logActivity
        a8 -> a9 : updateCache
        a9 -> a10 : callExternalApi
        a10 -> a11 : generateReport
        a11 -> a12 : storeResults
        a12 -> a13 : processEventStream
        a13 -> a14 : getConfiguration
        a14 --> a1 : complete
        @enduml
        """;

    public static string GenerateReportWithWideNoteDiagram(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", WideWithNotesPlantUmlSource),
            new DiagramAsCode("t2", "", WideWithNotesPlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Generates a report with an embedded component diagram for testing
    /// the dependency-type coloring and embedded component diagram section.
    /// </summary>
    /// <summary>
    /// A BrowserJs report with internal-flow tracking on, written by the real emitters: one scenario whose request
    /// carries a 2,450-character query inside its <c>[[#iflow-…]]</c> link, and a component diagram whose edge lists
    /// thirty ClickHouse operations inside its <c>[[#iflow-rel-…]]</c> link (the user-reported shape of
    /// <c>ComponentDiagramGeneratorTests</c>). A Chromium worker overflowed its stack parsing either link and drew
    /// nothing of the diagram (plans/ENGINE_PIN_PLAN.md S0).
    /// </summary>
    public static string GenerateReportWithLongLinkedLabels(string tempDir, string outputDir, string fileName)
    {
        var at = new DateTimeOffset(2026, 9, 26, 10, 0, 0, TimeSpan.Zero);
        var pairId = Guid.NewGuid();
        var url = "http://orders.internal/orders/search?" + string.Join("&", Enumerable.Range(0, 140).Select(i => $"filter{i}=value{i}"));
        var request = new RequestResponseLog("Search orders", "long-linked-1", HttpMethod.Get, null, new Uri(url), [],
            "OrderService", "Api", RequestResponseType.Request, Guid.NewGuid(), pairId, false) { Timestamp = at };
        var response = new RequestResponseLog("Search orders", "long-linked-1", HttpMethod.Get, "{ \"orders\": [] }", new Uri(url), [],
            "OrderService", "Api", RequestResponseType.Response, request.TraceId, pairId, false, System.Net.HttpStatusCode.OK) { Timestamp = at.AddMilliseconds(40) };
        var source = Kronikol.PlantUml.PlantUmlCreator.GetPlantUmlImageTagsPerTestId([request, response], internalFlowTracking: true)
            .Single().PlantUmls.First().PlainText;

        var componentLogs = new List<RequestResponseLog>();
        for (var i = 0; i < 30; i++)
        {
            var trace = Guid.NewGuid(); var id = Guid.NewGuid();
            componentLogs.Add(new RequestResponseLog("Search orders", "long-linked-1", $"SELECT FROM location_performance_{i:D2}", "{}",
                new Uri("clickhouse://analytics.internal/"), [], "ClickHouse", "Data Insights API", RequestResponseType.Request, trace, id, false,
                null, RequestResponseMetaType.Default, "ClickHouse") { Timestamp = at.AddSeconds(i) });
            componentLogs.Add(new RequestResponseLog("Search orders", "long-linked-1", $"SELECT FROM location_performance_{i:D2}", "{}",
                new Uri("clickhouse://analytics.internal/"), [], "ClickHouse", "Data Insights API", RequestResponseType.Response, trace, id, false,
                System.Net.HttpStatusCode.OK, RequestResponseMetaType.Default, "ClickHouse") { Timestamp = at.AddSeconds(i).AddMilliseconds(25) });
        }
        var relationships = Kronikol.ComponentDiagram.ComponentDiagramGenerator.ExtractRelationships(componentLogs);
        var stats = Kronikol.ComponentDiagram.ComponentFlowSegmentBuilder.ComputeRelationshipStats(relationships, componentLogs.ToArray());
        var componentSource = Kronikol.ComponentDiagram.ComponentDiagramGenerator.GeneratePlantUml(relationships, stats: stats, useC4: false);

        var features = new[]
        {
            new Feature
            {
                DisplayName = "Order search",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "long-linked-1", DisplayName = "Search orders", IsHappyPath = true, Result = ExecutionResult.Passed,
                        Duration = TimeSpan.FromMilliseconds(40),
                        Steps = [new ScenarioStep { Keyword = "When", Text = "the orders are searched", Status = ExecutionResult.Passed }]
                    }
                ]
            }
        };

        var path = ReportGenerator.GenerateHtmlReport(
            [new DiagramAsCode("long-linked-1", "", source)], features,
            at.UtcDateTime, at.UtcDateTime.AddSeconds(30),
            null, Path.Combine(tempDir, fileName), "Test Run Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            internalFlowTracking: true,
            componentDiagramPlantUml: componentSource,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    public static string GenerateReportWithEmbeddedComponentDiagram(string tempDir, string outputDir, string fileName,
        int browserRenderWorkers = Constants.TrackingDefaults.BrowserRenderWorkers)
    {
        var (features, diagrams) = CreateTestData();

        // PlantUML for a component diagram with typed shapes
        const string componentPlantUml = """
            @startuml
            left to right direction
            skinparam defaultTextAlignment center
            skinparam wrapWidth 200
            skinparam shadowing false
            skinparam rectangle<<person>> {
              BackgroundColor #08427B
              FontColor #FFFFFF
              BorderColor #073B6F
              RoundCorner 25
            }
            skinparam rectangle<<system>> {
              BackgroundColor #438DD5
              FontColor #FFFFFF
              BorderColor #3C7FC0
              RoundCorner 25
            }
            skinparam database {
              BackgroundColor #E74C3C
              FontColor #FFFFFF
              BorderColor #C0392B
            }
            skinparam queue {
              BackgroundColor #9B59B6
              FontColor #FFFFFF
              BorderColor #7D3C98
            }
            skinparam arrow {
              Color #666666
              FontColor #666666
              FontSize 11
            }

            title Component Diagram

            rectangle "**Client**\n<size:10>[Person]</size>" as client <<person>>
            rectangle "**API**\n<size:10>[Software System]</size>" as api <<system>>
            database "CosmosDB" as cosmosDB
            queue "ServiceBus" as serviceBus

            client -[#438DD5]-> api : "HTTP: GET - 10 calls across 5 tests"
            api -[#E74C3C]-> cosmosDB : "CosmosDB: Query - 8 calls across 4 tests"
            api -[#9B59B6]-> serviceBus : "ServiceBus: Send - 3 calls across 2 tests"
            @enduml
            """;

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            componentDiagramPlantUml: componentPlantUml,
            browserRenderWorkers: browserRenderWorkers);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// A report carrying scenario descriptions at BOTH emission sites — a plain scenario and the
    /// per-row detail panels of a grouped parameterized scenario — for the description spacing facts.
    /// </summary>
    public static string GenerateReportWithScenarioDescriptions(string tempDir, string outputDir, string fileName)
    {
        var scenarios = new[]
        {
            new Scenario
            {
                Id = "d1", DisplayName = "Stale muffins never reach a caller", IsHappyPath = true,
                Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                Description = "Every diagnostic batch is baked to order from the complete ingredient list.",
                Steps =
                [
                    new ScenarioStep { Keyword = "Given", Text = "a fresh batch", Status = ExecutionResult.Passed },
                    new ScenarioStep { Keyword = "Then", Text = "the muffins are fresh", Status = ExecutionResult.Passed }
                ]
            },
            new Scenario
            {
                Id = "p1", DisplayName = "Process(region: US, amount: 100)", IsHappyPath = true,
                Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                OutlineId = "Process",
                ExampleValues = new Dictionary<string, string> { ["region"] = "US", ["amount"] = "100" },
                Description = "Each region settles against its own ledger before the batch closes.",
                Steps =
                [
                    new ScenarioStep { Keyword = "Given", Text = "a valid region US", Status = ExecutionResult.Passed },
                    new ScenarioStep { Keyword = "Then", Text = "the result is success", Status = ExecutionResult.Passed }
                ]
            },
            new Scenario
            {
                Id = "p2", DisplayName = "Process(region: DE, amount: 200)", IsHappyPath = true,
                Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                OutlineId = "Process",
                ExampleValues = new Dictionary<string, string> { ["region"] = "DE", ["amount"] = "200" },
                Description = "Each region settles against its own ledger before the batch closes.",
                Steps =
                [
                    new ScenarioStep { Keyword = "Given", Text = "a valid region DE", Status = ExecutionResult.Passed },
                    new ScenarioStep { Keyword = "Then", Text = "the result is success", Status = ExecutionResult.Passed }
                ]
            }
        };

        var features = new[] { new Feature { DisplayName = "Breakfast Feature", Scenarios = scenarios } };
        var diagrams = scenarios.Select(s => new DiagramAsCode(s.Id, "", "")).ToArray();

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            groupParameterizedTests: true);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// A report whose scenario diagram carries a database participant, step delimiters and
    /// assertion notes AND whose embedded component diagram declares database/collections
    /// nodes — for the facts pinning that the scenario filter toggles never rewrite the
    /// component diagram (its database/collections declarations would otherwise match
    /// stripDatabaseCalls and silently drop dependency nodes and edges from the overview).
    /// </summary>
    public static string GenerateReportWithComponentDiagramAndDatabases(
        string tempDir, string outputDir, string fileName,
        Action<ReportConfigurationOptions>? configure = null)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", WideDatabaseParticipantPlantUmlSource)
        };

        const string componentPlantUml = """
            @startuml
            left to right direction
            skinparam defaultTextAlignment center

            title Component Diagram

            rectangle "**Caller**\n<size:10>[Person]</size>" as caller <<person>>
            rectangle "**Breakfast Provider**\n<size:10>[Software System]</size>" as breakfastProvider <<system>>
            database "Spanner" as spanner
            collections "Redis" as redis

            caller -[#438DD5]-> breakfastProvider : "HTTP: PUT - 10 calls across 5 tests"
            breakfastProvider -[#E74C3C]-> spanner : "Spanner: InsertOrUpdate - 8 calls across 4 tests"
            breakfastProvider -[#F39C12]-> redis : "Redis: Get, Set - 6 calls across 3 tests"
            @enduml
            """;

        var options = new ReportConfigurationOptions();
        configure?.Invoke(options);

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            componentDiagramPlantUml: componentPlantUml,
            toggleDefaults: ReportToggleDefaultsResolver.Resolve(options, specifications: false));

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Generates a combined report by simulating two parallel CI runners: each emits a mergeable
    /// TestRunReport.json (disjoint features, diagrams and component relationships), then the two are
    /// merged and rendered into a single HTML report. Exercises the full merge pipeline end-to-end.
    /// </summary>
    public static string GenerateMergedReport(string tempDir, string outputDir, string fileName, ReportConfigurationOptions? options = null)
    {
        var outputPath = Path.Combine(tempDir, fileName);
        MergeableReportRenderer.MergeFilesToHtml(WriteTwoRunners(tempDir, ExecutionResult.Failed), outputPath, "Combined Test Run Report", options);

        File.Copy(outputPath, Path.Combine(outputDir, fileName), true);
        return new Uri(outputPath).AbsoluteUri;
    }

    /// <summary>
    /// The folder a merge of the two runners writes, report and all that stands beside it, with every test passed: the specifications of a red run are
    /// blank, a merge's as a run's. With <paramref name="suites"/>, a name for each runner, they are two test projects.
    /// </summary>
    public static string GenerateMergedRunOutputs(string tempDir, string outputDir, string folder, params string[] suites)
    {
        var directory = Directory.CreateDirectory(Path.Combine(tempDir, folder)).FullName;
        var merged = MergeableReportRenderer.MergeFiles(WriteTwoRunners(tempDir, ExecutionResult.Passed, suites));
        var html = MergeableReportRenderer.Render(merged, Path.Combine(directory, "TestRunReport.html"));
        MergedRunOutputs.Write(merged, html, null, merged.RunOptions(), TextWriter.Null, TextWriter.Null, _ => null);

        foreach (var name in new[] { "Specifications.html", "ComponentDiagram.html" })
            File.Copy(Path.Combine(directory, name), Path.Combine(outputDir, $"{folder}-{name}"), true);
        return directory;
    }

    /// <summary>The <c>ComponentDiagram.html</c> of a merge of so many test projects, each with a service and a database of its own.</summary>
    public static string GenerateComponentDiagramOfSuites(string tempDir, string outputDir, string folder, int suites)
    {
        var directory = Directory.CreateDirectory(Path.Combine(tempDir, folder)).FullName;
        var start = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);
        var files = Enumerable.Range(1, suites).Select(n =>
        {
            var file = Path.Combine(directory, $"suite-{n:00}.json");
            File.WriteAllText(file, ReportGenerator.GenerateMergeableReportJson(
                [new Feature { DisplayName = $"Feature {n}", Scenarios = [new Scenario { Id = $"s{n}", DisplayName = $"Test {n}", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) }] }],
                start, start.AddMinutes(1), diagramLookup: null,
                [ new ComponentRelationship("Caller", $"Service{n}", "HTTP", new HashSet<string> { "GET" }, 1, 1, "http"), new ComponentRelationship($"Service{n}", $"Store{n}", "SQL", new HashSet<string> { "SELECT" }, 1, 1, "sql") ],
                internalFlowSegmentData: null, wholeTestFlow: null, WholeTestFlowVisualization.None, ciMetadata: null, suite: $"Project{n:00}.Prüfung.Tests"));
            return file;
        }).ToArray();
        var merged = MergeableReportRenderer.MergeFiles(files);
        MergedRunOutputs.Write(merged, MergeableReportRenderer.Render(merged, Path.Combine(directory, "TestRunReport.html")), null, merged.RunOptions(), TextWriter.Null, TextWriter.Null, _ => null);

        var page = Path.Combine(directory, "ComponentDiagram.html");
        File.Copy(page, Path.Combine(outputDir, $"{folder}-ComponentDiagram.html"), true);
        return page;
    }

    /// <summary>The mergeable files of two runners: one with an order feature of two tests, the second of which ended as <paramref name="deletion"/>, and one that pays.</summary>
    private static string[] WriteTwoRunners(string tempDir, ExecutionResult deletion, params string[] suites)
    {
        var start = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);

        // Runner 1: the "Order Feature".
        var runner1 = new[]
        {
            new Feature
            {
                DisplayName = "Order Feature",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "m1", DisplayName = "Create order successfully", IsHappyPath = true, Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(2), Tags = ["Smoke"],
                        Steps =
                        [
                            new ScenarioStep
                            {
                                Keyword = "Given", Text = "a muffin recipe", Status = ExecutionResult.Passed,
                                TextSegments = [StepTextSegment.Literal("a muffin "), StepTextSegment.TableRef("recipe")],
                                Parameters =
                                [
                                    new StepParameter
                                    {
                                        Name = "recipe", Kind = StepParameterKind.Tabular,
                                        TabularValue = new TabularParameterValue(
                                            [new TabularColumn("Name", false), new TabularColumn("Flour", false)],
                                            [new TabularRow(TableRowType.Matching,
                                                [new TabularCell("Classic", null, VerificationStatus.NotApplicable),
                                                 new TabularCell("Plain Flour", null, VerificationStatus.NotApplicable)])])
                                    }
                                ]
                            },
                            new ScenarioStep { Keyword = "Then", Text = "the order is created", Status = ExecutionResult.Passed }
                        ]
                    },
                    new Scenario { Id = "m2", DisplayName = "Delete order fails gracefully", Result = deletion, ErrorMessage = deletion == ExecutionResult.Failed ? "404" : null, Duration = TimeSpan.FromSeconds(1) }
                ]
            }
        };
        var json1 = ReportGenerator.GenerateMergeableReportJson(
            runner1, start, start.AddMinutes(3),
            new[] { new DiagramAsCode("m1", "", PlantUmlSource), new DiagramAsCode("m2", "", PlantUmlSource) }.ToLookup(d => d.TestRuntimeId, d => d.CodeBehind),
            [ new ComponentRelationship("Caller", "OrderService", "HTTP", new HashSet<string> { "POST /api/orders" }, 2, 1, "http"),
              new ComponentRelationship("OrderService", "Database", "SQL", new HashSet<string> { "INSERT" }, 2, 1, "sql") ],
            internalFlowSegmentData: null, wholeTestFlow: null, WholeTestFlowVisualization.None, ciMetadata: null, suite: suites.ElementAtOrDefault(0));

        // Runner 2: the "Payment Feature".
        var runner2 = new[]
        {
            new Feature
            {
                DisplayName = "Payment Feature",
                Scenarios =
                [
                    new Scenario { Id = "m3", DisplayName = "Process payment", IsHappyPath = true, Result = ExecutionResult.Passed, Duration = TimeSpan.FromMilliseconds(500) }
                ]
            }
        };
        var json2 = ReportGenerator.GenerateMergeableReportJson(
            runner2, start.AddMinutes(1), start.AddMinutes(4),
            new[] { new DiagramAsCode("m3", "", PlantUmlSource) }.ToLookup(d => d.TestRuntimeId, d => d.CodeBehind),
            [ new ComponentRelationship("Caller", "PaymentService", "HTTP", new HashSet<string> { "POST /api/pay" }, 1, 1, "http") ],
            internalFlowSegmentData: null, wholeTestFlow: null, WholeTestFlowVisualization.None, ciMetadata: null, suite: suites.ElementAtOrDefault(1));

        var file1 = Path.Combine(tempDir, "runner1.json");
        var file2 = Path.Combine(tempDir, "runner2.json");
        File.WriteAllText(file1, json1);
        File.WriteAllText(file2, json2);
        return [file1, file2];
    }

    /// <summary>
    /// PlantUML source with one long note (more lines than the default truncation of 40)
    /// and one short note (2 lines). Used by tests that verify the 3-state note cycle
    /// for long notes vs the 2-state cycle for short notes.
    /// </summary>
    private const string LongNotePlantUmlSource = """
        @startuml
        actor "Caller" as caller
        participant "OrderService" as svc
        participant "Database" as db

        caller -> svc : POST /api/orders
        note left
        Line 1
        Line 2
        Line 3
        Line 4
        Line 5
        Line 6
        Line 7
        Line 8
        Line 9
        Line 10
        Line 11
        Line 12
        Line 13
        Line 14
        Line 15
        Line 16
        Line 17
        Line 18
        Line 19
        Line 20
        Line 21
        Line 22
        Line 23
        Line 24
        Line 25
        Line 26
        Line 27
        Line 28
        Line 29
        Line 30
        Line 31
        Line 32
        Line 33
        Line 34
        Line 35
        Line 36
        Line 37
        Line 38
        Line 39
        Line 40
        Line 41
        Line 42
        Line 43
        Line 44
        Line 45
        end note
        svc -> db : INSERT INTO Orders
        note left
        Short note line 1
        Short note line 2
        Short note line 3
        Short note line 4
        end note
        db --> svc : OK
        svc --> caller : 201 Created
        @enduml
        """;

    public static string GenerateReportWithLongNotes(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        // Only one diagram to avoid ambiguity in Playwright selectors
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", LongNotePlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    private const string PartitionPlantUmlSource = """
        @startuml
        actor "Caller" as caller
        participant "SetupService" as setup
        participant "OrderService" as svc
        participant "Database" as db

        partition #F6F6F6 Setup
          caller -> setup : POST /api/setup
          note left
          Content-Type: application/json
          {"env":"test"}
          end note
          setup --> caller : 200 OK
        end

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
        @enduml
        """;

    private static string PartitionLongNotePlantUmlSource
    {
        get
        {
            // Build PlantUML source with long notes (> 40 lines) to trigger truncation
            var longContent = string.Join("\n", Enumerable.Range(1, 50).Select(i => $"Line {i}: some content here"));
            return $"""
                @startuml
                actor "Caller" as caller
                participant "SetupService" as setup
                participant "OrderService" as svc
                participant "Database" as db

                partition #F6F6F6 Setup
                  caller -> setup : POST /api/setup
                  note left
                {longContent}
                  end note
                  setup --> caller : 200 OK
                end

                caller -> svc : POST /api/orders
                note left
                {longContent}
                end note
                svc -> db : INSERT INTO Orders
                note left
                {longContent}
                end note
                db --> svc : OK
                svc --> caller : 201 Created
                @enduml
                """;
        }
    }

    public static string GenerateReportWithPartitionLongNotes(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", PartitionLongNotePlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    public static string GenerateReportWithPartitionDiagram(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", PartitionPlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// PlantUML source with long notes (10+ lines) for testing truncation across
    /// multiple diagrams. Each scenario gets its own diagram with notes that exceed
    /// a truncation limit of 5 lines.
    /// </summary>
    private static string TwoScenarioLongNotePlantUmlSource(int scenarioIndex)
    {
        var longContent = string.Join("\n", Enumerable.Range(1, 15).Select(i => $"Scenario {scenarioIndex} - Line {i}"));
        return $"""
            @startuml
            actor "Caller" as caller
            participant "Service{scenarioIndex}" as svc
            participant "Database" as db

            caller -> svc : POST /api/items
            note left
            {longContent}
            end note
            svc -> db : INSERT INTO Items
            db --> svc : OK
            svc --> caller : 201 Created
            note right
            {longContent}
            end note
            @enduml
            """;
    }

    public static string GenerateReportWithTwoLongNoteDiagrams(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", TwoScenarioLongNotePlantUmlSource(1)),
            new DiagramAsCode("t2", "", TwoScenarioLongNotePlantUmlSource(2))
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Generates a report where ONE scenario has TWO diagram containers (simulating a
    /// split diagram). Each diagram has long notes that exceed a truncation limit of 5.
    /// Used to test that hover buttons appear on ALL diagrams within a single scenario
    /// after a truncation dropdown change.
    /// </summary>
    public static string GenerateReportWithSplitDiagramLongNotes(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();

        // Generate long note content (50+ lines) to simulate real-world split diagrams
        var longContent1 = string.Join("\n",
            Enumerable.Range(1, 50).Select(i => $"  \"field{i}\": \"value {i}\","));
        var longContent2 = string.Join("\n",
            new[] { "..Continued From Previous Diagram.." }.Concat(
                Enumerable.Range(1, 50).Select(i => $"  \"continued_{i}\": \"data {i}\",")));

        var source1 = $$"""
            @startuml
            !pragma teoz true
            skinparam wrapWidth 800
            autonumber 1
            actor "Caller" as caller
            entity "Service" as svc
            caller -> svc : GET /api/spec
            note left
            <color:#686868>[traceparent=00-abc-123-00]
            end note
            svc --> caller : OK
            note right
            <color:#686868>[X-Correlation-Id=test-123]

            {
            {{longContent1}}
            ..Continued On Next Diagram..
            end note
            @enduml
            """;

        var source2 = $$"""
            @startuml
            !pragma teoz true
            skinparam wrapWidth 800
            autonumber 2
            actor "Caller" as caller
            entity "Service" as svc
            svc --> caller : OK
            note right
            {{longContent2}}
            }
            end note
            @enduml
            """;

        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", source1),
            new DiagramAsCode("t1", "", source2)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Generates a report with THREE diagram containers for ONE scenario, matching a real-world
    /// split diagram with a very large response body (like an AsyncAPI spec).
    /// Structure: diagram 1 has no notes, diagram 2 has 2 notes (short header + long body),
    /// diagram 3 has 1 note (continuation with "..Continued From Previous Diagram..").
    /// </summary>
    public static string GenerateReportWithThreeDiagramSplit(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();

        // Diagram 1: simple request/response with NO notes (like puml-0 in the real report)
        const string source1 = """
            @startuml
            !pragma teoz true
            skinparam wrapWidth 800
            autonumber 1
            actor "Caller" as caller
            entity "Service" as svc
            caller -[#438DD5]> svc : GET /api/spec
            @enduml
            """;

        // Diagram 2: response with 2 notes — short header + VERY long JSON body (200+ lines)
        var longJsonContent = string.Join("\n",
            Enumerable.Range(1, 200).Select(i =>
                $"    \"field_{i}\": {{\"type\": \"string\", \"description\": \"Field {i} description\"}},"
            ));
        var source2 = $$"""
            @startuml
            !pragma teoz true
            skinparam wrapWidth 800
            autonumber 1
            actor "Caller" as caller
            entity "Service" as svc
            caller -[#438DD5]> svc : GET /api/spec
            note left
            <color:#686868>[traceparent=00-abc-def-00]
            end note
            svc -[#438DD5]-> caller: OK
            note right
            <color:#686868>[X-Correlation-Id=test-456]

            {
              "asyncapi": "3.0.0",
              "info": {
                "title": "Breakfast Provider",
                "version": "1.0.0"
              },
              "components": {
                "schemas": {
            {{longJsonContent}}
              ..Continued On Next Diagram..
            end note
            @enduml
            """;

        // Diagram 3: continuation note with "..Continued From Previous Diagram.."
        var continuedContent = string.Join("\n",
            Enumerable.Range(201, 100).Select(i =>
                $"    \"continued_{i}\": {{\"type\": \"integer\", \"description\": \"Continued field {i}\"}},"
            ));
        var source3 = $$"""
            @startuml
            !pragma teoz true
            skinparam wrapWidth 800
            autonumber 2
            actor "Caller" as caller
            entity "Service" as svc
            svc -[#438DD5]-> caller: OK
            note right
            ..Continued From Previous Diagram..
            {{continuedContent}}
                }
              }
            }
            end note
            @enduml
            """;

        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", source1),
            new DiagramAsCode("t1", "", source2),
            new DiagramAsCode("t1", "", source3)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// PlantUML source where the note has 5 gray header lines + 1 blank + 38 body lines = 44 total.
    /// Total lines exceed 40 (so it's "long" when headers visible), but non-gray effective lines = 38
    /// (so it's NOT "long" when headers are hidden). Used by tests that verify the expand arrow
    /// does NOT appear when all visible content already fits within the truncation limit.
    /// </summary>
    private const string BarelyOverLimitWithHeadersPlantUmlSource = """
        @startuml
        actor "Caller" as caller
        participant "OrderService" as svc
        participant "Database" as db

        caller -> svc : POST /api/orders
        note left
        <color:#686868>[Content-Type=application/json]
        <color:#686868>[Authorization=Bearer token123]
        <color:#686868>[Accept=application/json]
        <color:#686868>[X-Request-Id=req-001]
        <color:#686868>[X-Correlation-Id=corr-abc]

        Line 1
        Line 2
        Line 3
        Line 4
        Line 5
        Line 6
        Line 7
        Line 8
        Line 9
        Line 10
        Line 11
        Line 12
        Line 13
        Line 14
        Line 15
        Line 16
        Line 17
        Line 18
        Line 19
        Line 20
        Line 21
        Line 22
        Line 23
        Line 24
        Line 25
        Line 26
        Line 27
        Line 28
        Line 29
        Line 30
        Line 31
        Line 32
        Line 33
        Line 34
        Line 35
        Line 36
        Line 37
        Line 38
        end note
        svc -> db : INSERT INTO Orders
        db --> svc : OK
        svc --> caller : 201 Created
        @enduml
        """;

    public static string GenerateReportWithBarelyOverLimitHeaders(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", BarelyOverLimitWithHeadersPlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// PlantUML source with one long note (45+ body lines, exceeds default truncation of 40)
    /// AND header lines (<c>&lt;color:#686868&gt;</c>, the emitter's header ink), plus one short note (4 body lines + headers).
    /// Used by tests that verify note hover button behavior after hiding headers.
    /// </summary>
    private const string LongNoteWithHeadersPlantUmlSource = """
        @startuml
        actor "Caller" as caller
        participant "OrderService" as svc
        participant "Database" as db

        caller -> svc : POST /api/orders
        note left
        <color:#686868>Content-Type: application/json
        <color:#686868>Authorization: Bearer token123

        Line 1
        Line 2
        Line 3
        Line 4
        Line 5
        Line 6
        Line 7
        Line 8
        Line 9
        Line 10
        Line 11
        Line 12
        Line 13
        Line 14
        Line 15
        Line 16
        Line 17
        Line 18
        Line 19
        Line 20
        Line 21
        Line 22
        Line 23
        Line 24
        Line 25
        Line 26
        Line 27
        Line 28
        Line 29
        Line 30
        Line 31
        Line 32
        Line 33
        Line 34
        Line 35
        Line 36
        Line 37
        Line 38
        Line 39
        Line 40
        Line 41
        Line 42
        Line 43
        Line 44
        Line 45
        end note
        svc -> db : INSERT INTO Orders
        note left
        <color:#686868>Content-Type: text/plain
        <color:#686868>X-Request-Id: abc-123

        Short note line 1
        Short note line 2
        Short note line 3
        Short note line 4
        end note
        db --> svc : OK
        svc --> caller : 201 Created
        @enduml
        """;

    public static string GenerateReportWithLongNotesAndHeaders(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        // Only one diagram to avoid ambiguity in Playwright selectors
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", LongNoteWithHeadersPlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// PlantUML source where note 1 is ALL gray headers (no body content) and note 2
    /// has actual body content. When headers are hidden, note 1 becomes empty, testing
    /// the index alignment between SVG groups and source note blocks.
    /// </summary>
    private const string HeaderOnlyNotePlantUmlSource = """
        @startuml
        actor "Caller" as caller
        participant "OrderService" as svc
        participant "Database" as db

        caller -> svc : GET /api/orders
        note left
        <color:#686868>Authorization: Bearer token123
        <color:#686868>Accept: application/json
        <color:#686868>X-Request-Id: req-001
        end note
        svc -> db : SELECT * FROM Orders
        note left
        <color:#686868>Content-Type: text/plain

        SELECT Id, Name, Status
        FROM Orders
        WHERE Active = 1
        end note
        db --> svc : OK
        note right
        <color:#686868>Content-Type: application/json

        [{"id":1,"name":"Order A"},{"id":2,"name":"Order B"}]
        end note
        svc --> caller : 200 OK
        @enduml
        """;

    /// <summary>
    /// PlantUML source with multiple header-only notes interspersed with content notes.
    /// Notes 1 and 3 are all-headers; notes 2 and 4 have body content.
    /// </summary>
    private const string MultipleHeaderOnlyNotesPlantUmlSource = """
        @startuml
        actor "Caller" as caller
        participant "OrderService" as svc
        participant "PaymentService" as pay
        participant "Database" as db

        caller -> svc : GET /api/orders
        note left
        <color:#686868>Authorization: Bearer token123
        <color:#686868>Accept: application/json
        end note
        svc -> db : SELECT * FROM Orders
        note left
        <color:#686868>X-DB-Hint: readonly

        SELECT Id, Name FROM Orders
        end note
        db --> svc : OK
        svc -> pay : POST /api/charge
        note left
        <color:#686868>Content-Type: application/json
        <color:#686868>X-Idempotency-Key: abc-123
        end note
        pay --> svc : 200 OK
        note right
        <color:#686868>Content-Type: application/json

        {"chargeId":"ch_001","status":"succeeded"}
        end note
        svc --> caller : 200 OK
        @enduml
        """;

    public static string GenerateReportWithHeaderOnlyNotes(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", HeaderOnlyNotePlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    public static string GenerateReportWithMultipleHeaderOnlyNotes(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", MultipleHeaderOnlyNotesPlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Generates a report with TWO scenarios, each having assertion notes (hnote across assertionNote)
    /// plus regular notes. Used to test that Show/Hide assertions on one scenario
    /// does not affect the other scenario.
    /// </summary>
    public static string GenerateReportWithAssertionNotes(string tempDir, string outputDir, string fileName)
    {
        // Use a minimal feature set with exactly 2 happy-path scenarios that sort adjacently,
        // ensuring they appear as details.scenario:nth(0) and nth(1) in the DOM.
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Assertion Feature",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "a1", DisplayName = "Alpha scenario", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "alpha precondition", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "alpha result", Status = ExecutionResult.Passed }
                        ]
                    },
                    new Scenario
                    {
                        Id = "a2", DisplayName = "Beta scenario", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "beta precondition", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "beta result", Status = ExecutionResult.Passed }
                        ]
                    }
                ]
            }
        };

        var diagrams = new[]
        {
            new DiagramAsCode("a1", "", AssertionNotePlantUmlSource("Scenario1")),
            new DiagramAsCode("a2", "", AssertionNotePlantUmlSource("Scenario2"))
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    private static string AssertionNotePlantUmlSource(string label) => $$"""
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
        db --> svc : OK

        hnote across <<assertionNote>> #d4edda
        ✓ {{label}} status code should be created
        end note
        '__^*__:OrderTests.cs:L42

        svc --> caller : 201 Created

        hnote across <<assertionNote>> #d4edda
        ✓ {{label}} response id should not be empty
        end note
        '__^*__:OrderTests.cs:L45

        @enduml
        """;

    /// <summary>
    /// PlantUML source with a regular note containing multiple lines that will render as
    /// separate SVG text elements. Used to test that "Copy Highlighted Text" normalizes
    /// text against the original note source (removing artificial newlines from word-wrap).
    /// </summary>
    private const string LongLineNotePlantUmlSource = """
        @startuml
        actor "Caller" as caller
        participant "OrderService" as svc
        participant "Database" as db

        caller -> svc : POST /api/orders
        note left
        <color:#686868>[Content-Type=application/json]
        <color:#686868>[Authorization=Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJ1c2VyMSJ9.abc123]

        {"orderId":"ord-12345","customerName":"John Smith","items":[{"sku":"WIDGET-001","quantity":2,"price":29.99}],"shippingAddress":"123 Main Street, Springfield, IL 62701"}
        end note
        svc -> db : INSERT INTO Orders
        db --> svc : OK
        svc --> caller : 201 Created
        @enduml
        """;

    public static string GenerateReportWithLongLineNote(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", LongLineNotePlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// A note whose line the width budget broke, marked the way the generator marks a break that took a space
    /// (<c>&lt;U+200B&gt;&lt;U+200B&gt;</c>), under the <c>skinparam wrapWidth</c> every generated sequence diagram
    /// carries. That skinparam makes the engine paint each word, and each space, as its own <c>&lt;text&gt;</c>,
    /// and it paints the marker as real zero-width spaces.
    /// </summary>
    private const string WrappedLineNotePlantUmlSource = """
        @startuml
        skinparam wrapWidth 800
        actor "Caller" as caller
        participant "NoteService" as svc

        caller -> svc : POST /api/notes
        note left
        <color:#686868>[Content-Type=text/plain]

        the first half of a line the width budget broke<U+200B><U+200B>
        and the second half of it
        end note
        svc --> caller : 201 Created
        @enduml
        """;

    public static string GenerateReportWithWrappedLineNote(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", WrappedLineNotePlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// PlantUML source with entity, queue, and database participant types that generate
    /// SVG path+text groups similar to notes. Tests that findNoteGroups correctly
    /// distinguishes notes from participant shapes using fold-triangle detection.
    /// Mirrors the BreakfastProvider report structure where clicking minus on one note
    /// was collapsing a different note due to index misalignment.
    /// </summary>
    private const string MixedParticipantNotesPlantUmlSource = """
        @startuml
        !pragma teoz true
        <style>
         .eventNote {
             BackgroundColor #cfecf7
             FontSize 11
             RoundCorner 10
         }
        </style>
        skinparam wrapWidth 800
        autonumber 1

        actor "Caller" as caller
        entity "Service A" as svcA
        entity "Service B" as svcB
        queue "Message Broker" as broker
        database "Database" as db

        caller -[#438DD5]> svcA: GET /api/items
        note left
        <color:#686868>[traceparent=00-abc-def-00]
        <color:#686868>[X-Request-Id=req-001]
        end note
        svcA -[#438DD5]> svcB: GET /api/data
        note left
        <color:#686868>[X-Request-Id=req-001]
        <color:#686868>[X-Correlation-Id=cor-001]
        end note
        svcB -[#438DD5]-> svcA: OK
        note right
        <color:#686868>[Content-Type=application/json]

        {
          "data": "value1"
        }
        end note
        broker -[#9B59B6]> svcA: Consume: /events
        note<<eventNote>> right
        {
          "eventId": "evt-001",
          "type": "ItemCreated",
          "payload": {
            "id": "item-001",
            "name": "Test Item"
          }
        }
        end note
        svcA -[#9B59B6]-> broker: Ack
        svcA -[#E74C3C]> db: Insert: /Items
        db -[#E74C3C]-> svcA: OK
        svcA -[#438DD5]-> caller: Created
        note right
        <color:#686868>[X-Correlation-Id=cor-001]

        {
          "id": "item-001",
          "status": "created"
        }
        end note
        @enduml
        """;

    public static string GenerateReportWithMixedParticipantNotes(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", MixedParticipantNotesPlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Generates a report with a step that has a TableRef toggle button and a tabular parameter table.
    /// Used for testing the ▴ toggle button click functionality.
    /// </summary>
    public static string GenerateReportWithStepTableToggle(string tempDir, string outputDir, string fileName)
    {
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Step Toggle Feature",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "st1", DisplayName = "Step with table toggle", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Steps =
                        [
                            new ScenarioStep
                            {
                                Keyword = "Given",
                                Text = "a muffin recipe",
                                Status = ExecutionResult.Passed,
                                TextSegments =
                                [
                                    StepTextSegment.Literal("a muffin "),
                                    StepTextSegment.TableRef("recipe")
                                ],
                                Parameters =
                                [
                                    new StepParameter
                                    {
                                        Name = "recipe",
                                        Kind = StepParameterKind.Tabular,
                                        TabularValue = new TabularParameterValue(
                                            [new TabularColumn("Name", false), new TabularColumn("Flour", false)],
                                            [new TabularRow(TableRowType.Matching,
                                                [new TabularCell("Classic", null, VerificationStatus.NotApplicable),
                                                 new TabularCell("Plain Flour", null, VerificationStatus.NotApplicable)])])
                                    }
                                ]
                            },
                            new ScenarioStep { Keyword = "When", Text = "I bake the muffin", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "it should be delicious", Status = ExecutionResult.Passed }
                        ]
                    }
                ]
            }
        };

        var diagrams = new[]
        {
            new DiagramAsCode("st1", "", PlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    private const string StepDelimiterWithNotesPlantUmlSource = """
        @startuml
        actor "Caller" as caller
        participant "OrderService" as svc
        participant "Database" as db

        hnote across <<stepDelimiter>> #black:<color:white>Given the system is running
        caller -> svc : POST /api/orders
        note left
        Content-Type: application/json
        {"item":"Widget","qty":2}
        end note
        hnote across <<stepDelimiter>> #black:<color:white>When I create an order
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

    /// <summary>
    /// A diagram whose step bars carry a Gherkin data table and a doc string, built with the real
    /// emitter (<see cref="Kronikol.Ingestion.InteractionRecord.StepDelimiterPlantUml"/>) so the
    /// fixture cannot drift from what step tracking draws, plus the <c>.stepBody</c> style
    /// <c>PlantUmlCreator</c> injects for it, a legacy bar, and a payload note for the notes machinery.
    /// </summary>
    public static string GenerateReportWithStepTableBars(string tempDir, string outputDir, string fileName)
    {
        var tableBar = Kronikol.Ingestion.InteractionRecord.StepDelimiterPlantUml(
            "Given", "the following muffins exist",
            table: [["name", "price"], ["Blueberry", "3.50"], ["Double Chocolate", "4.00"]]);
        var docStringBar = Kronikol.Ingestion.InteractionRecord.StepDelimiterPlantUml(
            "When", "the order payload is submitted",
            docString: "{ \"muffin\": \"Blueberry\",\n  \"qty\": 2 }");

        var source = $$"""
            @startuml
            {{Kronikol.PlantUml.StepBarPlantUml.BodyStyle}}
            actor "Caller" as caller
            participant "OrderService" as svc

            {{tableBar}}
            caller -> svc : POST /api/orders
            note left
            Content-Type: application/json
            {"item":"Blueberry","qty":2}
            end note
            {{docStringBar}}
            hnote across <<stepDelimiter>> #black:<color:white>Then the order is confirmed
            svc --> caller : 201 Created
            @enduml
            """;

        var (features, _) = CreateTestData();
        var diagrams = new[] { new DiagramAsCode("t1", "", source) };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    public static string GenerateReportWithStepDelimitersAndNotes(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", StepDelimiterWithNotesPlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Generates a report with Gherkin Rule grouping:
    /// - Feature 1: 1 scenario outside any rule, then 2 rules with 2 scenarios each
    /// - Feature 2: 1 rule with 2 scenarios (no scenarios outside rules)
    /// </summary>
    public static string GenerateReportWithRules(string tempDir, string outputDir, string fileName)
    {
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Order Management Feature",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "r1", DisplayName = "Health check returns OK", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "the service is running", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "When", Text = "I call the health endpoint", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "I receive 200 OK", Status = ExecutionResult.Passed }
                        ]
                    },
                    new Scenario
                    {
                        Id = "r2", DisplayName = "Create order with valid data", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(2),
                        Rule = "Valid Order Creation",
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "I have a valid order payload", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "When", Text = "I submit the order", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "the order is created", Status = ExecutionResult.Passed }
                        ]
                    },
                    new Scenario
                    {
                        Id = "r3", DisplayName = "Create order with express shipping", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(3),
                        Rule = "Valid Order Creation",
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "I have an express order payload", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "When", Text = "I submit the order", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "the order is created with express flag", Status = ExecutionResult.Passed }
                        ]
                    },
                    new Scenario
                    {
                        Id = "r4", DisplayName = "Missing required field returns 400", IsHappyPath = false,
                        Result = ExecutionResult.Failed, Duration = TimeSpan.FromSeconds(1),
                        Rule = "Invalid Order Handling",
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "I have an order missing the name field", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "When", Text = "I submit the order", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "I receive a 400 Bad Request", Status = ExecutionResult.Failed }
                        ]
                    },
                    new Scenario
                    {
                        Id = "r5", DisplayName = "Invalid quantity returns 400", IsHappyPath = false,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Rule = "Invalid Order Handling",
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "I have an order with negative quantity", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "When", Text = "I submit the order", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "I receive a 400 Bad Request", Status = ExecutionResult.Passed }
                        ]
                    }
                ]
            },
            new Feature
            {
                DisplayName = "Payment Feature",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "r6", DisplayName = "Charge card successfully", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(2),
                        Rule = "Card Payments",
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "I have a valid card", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "When", Text = "I charge the card", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "the payment succeeds", Status = ExecutionResult.Passed }
                        ]
                    },
                    new Scenario
                    {
                        Id = "r7", DisplayName = "Declined card returns error", IsHappyPath = false,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Rule = "Card Payments",
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "I have a declined card", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "When", Text = "I charge the card", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "the payment is declined", Status = ExecutionResult.Passed }
                        ]
                    }
                ]
            }
        };

        var diagrams = Array.Empty<DiagramAsCode>();

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    public static string GenerateReportWithBackground(string tempDir, string outputDir, string fileName, bool separateBackgroundSteps = false)
    {
        var features = new[]
        {
            new Feature
            {
                DisplayName = "User Registration Feature",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "bg1", DisplayName = "Register with valid email", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(2),
                        BackgroundSteps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "the registration service is running", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "And", Text = "the database is available", Status = ExecutionResult.Passed }
                        ],
                        Steps =
                        [
                            new ScenarioStep { Keyword = "When", Text = "I register with a valid email", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "my account is created", Status = ExecutionResult.Passed }
                        ]
                    },
                    new Scenario
                    {
                        Id = "bg2", DisplayName = "Register with duplicate email", IsHappyPath = false,
                        Result = ExecutionResult.Failed, Duration = TimeSpan.FromSeconds(3),
                        BackgroundSteps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "the registration service is running", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "And", Text = "the database is available", Status = ExecutionResult.Passed }
                        ],
                        Steps =
                        [
                            new ScenarioStep { Keyword = "When", Text = "I register with a duplicate email", Status = ExecutionResult.Failed },
                            new ScenarioStep { Keyword = "Then", Text = "I receive a conflict error", Status = ExecutionResult.Skipped }
                        ]
                    },
                    new Scenario
                    {
                        Id = "bg3", DisplayName = "View profile without background", IsHappyPath = false,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "I am logged in", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "When", Text = "I view my profile", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "my details are shown", Status = ExecutionResult.Passed }
                        ]
                    },
                    // The Given/Given seam: a background ending on Given followed by a scenario opening on
                    // Given is what keyword collapsing exists for, and the three above never exercise it.
                    new Scenario
                    {
                        Id = "bg4", DisplayName = "Withdraw a pending registration", IsHappyPath = false,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(2),
                        BackgroundSteps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "the registration service is running", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "And", Text = "the database is available", Status = ExecutionResult.Passed }
                        ],
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "a pending registration exists", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "When", Text = "I withdraw it", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "the registration is gone", Status = ExecutionResult.Passed }
                        ]
                    }
                ]
            }
        };

        var diagrams = Array.Empty<DiagramAsCode>();

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            separateBackgroundSteps: separateBackgroundSteps);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>The same fixture with the opt-in <c>Background Steps</c> disclosure instead of one combined list.</summary>
    public static string GenerateReportWithSeparatedBackground(string tempDir, string outputDir, string fileName) =>
        GenerateReportWithBackground(tempDir, outputDir, fileName, separateBackgroundSteps: true);

    public static string GenerateReportWithAttachments(string tempDir, string outputDir, string fileName)
    {
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Upload Feature",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "att1", DisplayName = "Upload with screenshot", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(2),
                        Steps =
                        [
                            new ScenarioStep
                            {
                                Keyword = "When", Text = "I upload a file", Status = ExecutionResult.Passed,
                                Attachments = [new FileAttachment("screenshot.png", "files/screenshot.png")]
                            },
                            new ScenarioStep { Keyword = "Then", Text = "the file is stored", Status = ExecutionResult.Passed }
                        ]
                    },
                    new Scenario
                    {
                        Id = "att2", DisplayName = "Upload with multiple attachments", IsHappyPath = false,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(3),
                        Steps =
                        [
                            new ScenarioStep
                            {
                                Keyword = "When", Text = "I upload multiple files", Status = ExecutionResult.Passed,
                                Attachments =
                                [
                                    new FileAttachment("log.txt", "files/log.txt"),
                                    new FileAttachment("trace.json", "files/trace.json")
                                ]
                            },
                            new ScenarioStep { Keyword = "Then", Text = "all files are stored", Status = ExecutionResult.Passed }
                        ]
                    },
                    new Scenario
                    {
                        Id = "att3", DisplayName = "Step without attachments", IsHappyPath = false,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Steps =
                        [
                            new ScenarioStep { Keyword = "When", Text = "I do nothing special", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "no attachments exist", Status = ExecutionResult.Passed }
                        ]
                    }
                ]
            }
        };

        // The files it links, so an image is drawn because it loaded (#148 F12): linked to files that were never written,
        // the image facts passed on broken images.
        var files = Directory.CreateDirectory(Path.Combine(tempDir, "files")).FullName;
        File.WriteAllBytes(Path.Combine(files, "screenshot.png"), OnePixelPng);
        File.WriteAllText(Path.Combine(files, "log.txt"), "log");
        File.WriteAllText(Path.Combine(files, "trace.json"), "{}");

        var diagrams = Array.Empty<DiagramAsCode>();

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>A 1×1 PNG, so an image's naturalWidth says whether it loaded.</summary>
    public static readonly byte[] OnePixelPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    /// <summary>
    /// A report beside its own <c>attachments/</c> folder, holding two images whose names a URL reads otherwise:
    /// <c>shot#1.png</c> (a fragment) and <c>50%.png</c> (an escape), both copied there by the run's copier (#148 F11).
    /// </summary>
    /// <summary>
    /// A scenario's own image, a step's, and a parameterized row's (the first row, whose panel shows when its group
    /// opens), each a real one-pixel PNG copied into the report's attachments folder.
    /// </summary>
    public static string GenerateReportWithScenarioImages(string tempDir, string outputDir, string fileName)
    {
        var sources = Directory.CreateDirectory(Path.Combine(tempDir, "image-sources")).FullName;
        string Image(string name)
        {
            var path = Path.Combine(sources, name);
            File.WriteAllBytes(path, OnePixelPng);
            return path;
        }

        var features = new[]
        {
            new Feature
            {
                DisplayName = "Scenario images",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "own", DisplayName = "A scenario with its own screenshot", IsHappyPath = true,
                        Result = ExecutionResult.Failed, Duration = TimeSpan.FromSeconds(1),
                        Attachments = [new FileAttachment("own.png", Image("own.png"))],
                        Steps =
                        [
                            new ScenarioStep
                            {
                                Keyword = "Then", Text = "the page is captured", Status = ExecutionResult.Failed,
                                Attachments = [new FileAttachment("step.png", Image("step.png"))]
                            }
                        ]
                    },
                    new Scenario
                    {
                        Id = "row-1", DisplayName = "A row with a screenshot", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        OutlineId = "outline", ExampleValues = new() { ["n"] = "1" },
                        Attachments = [new FileAttachment("row.png", Image("row.png"))],
                        Steps = [new ScenarioStep { Keyword = "Then", Text = "row 1 passes", Status = ExecutionResult.Passed }]
                    },
                    new Scenario
                    {
                        Id = "row-2", DisplayName = "A row without one", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        OutlineId = "outline", ExampleValues = new() { ["n"] = "2" },
                        Steps = [new ScenarioStep { Keyword = "Then", Text = "row 2 passes", Status = ExecutionResult.Passed }]
                    }
                ]
            }
        };

        var reportsDir = Path.Combine(tempDir, "Reports");
        Directory.CreateDirectory(reportsDir);
        ReportGenerator.CopyAttachmentsToReportsFolder(features, reportsDir);

        var path = ReportGenerator.GenerateHtmlReport(
            Array.Empty<DiagramAsCode>(), features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(reportsDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    public static string GenerateReportWithAwkwardAttachmentNames(string tempDir, string outputDir, string fileName)
    {
        var sources = Directory.CreateDirectory(Path.Combine(tempDir, "sources")).FullName;
        var shot = Path.Combine(sources, "shot#1.png");
        var percent = Path.Combine(sources, "50%.png");
        File.WriteAllBytes(shot, OnePixelPng);
        File.WriteAllBytes(percent, OnePixelPng);

        var features = new[]
        {
            new Feature
            {
                DisplayName = "Awkward names",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "awkward1", DisplayName = "Screenshots with awkward names", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Steps =
                        [
                            new ScenarioStep
                            {
                                Keyword = "Then", Text = "the screenshots are attached",
                                Status = ExecutionResult.Passed,
                                Attachments = [new FileAttachment("shot#1.png", shot), new FileAttachment("50%.png", percent)]
                            }
                        ]
                    }
                ]
            }
        };

        var reportsDir = Path.Combine(tempDir, "Reports");
        Directory.CreateDirectory(reportsDir);
        ReportGenerator.CopyAttachmentsToReportsFolder(features, reportsDir);

        var path = ReportGenerator.GenerateHtmlReport(
            Array.Empty<DiagramAsCode>(), features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(reportsDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// A report with attachments it does not hold (#148 R3): <c>lost.png</c> on a scenario, <c>lost-step.png</c> on a step and
    /// <c>lost-outline.png</c> on each example of an outline, none of which exists; <c>shot.png</c>, which it holds;
    /// and <c>gone.png</c>, which it held when it was written and which is deleted afterwards, as a folder copied without
    /// its <c>attachments/</c> loses it. Written into <c>Reports/</c> beside its <c>attachments/</c> folder.
    /// </summary>
    public static string GenerateReportWithMissingAttachments(string tempDir, string outputDir, string fileName)
    {
        var sources = Directory.CreateDirectory(Path.Combine(tempDir, "sources")).FullName;
        var shot = Path.Combine(sources, "shot.png");
        var gone = Path.Combine(sources, "gone.png");
        File.WriteAllBytes(shot, OnePixelPng);
        File.WriteAllBytes(gone, OnePixelPng);
        var nowhere = Path.Combine(tempDir, "nowhere");

        static Scenario Example(string method, string lost) => new()
        {
            Id = "refund-" + method, DisplayName = $"Refund by {method}", Result = ExecutionResult.Passed,
            Duration = TimeSpan.FromSeconds(1), OutlineId = "Refund",
            ExampleValues = new Dictionary<string, string> { ["Method"] = method },
            // The example's own, which the outline's parameterized panel draws.
            Attachments = [new FileAttachment("lost-outline.png", lost)],
            Steps = [new ScenarioStep { Keyword = "Then", Text = "the refund is recorded", Status = ExecutionResult.Passed }]
        };

        var features = new[]
        {
            new Feature
            {
                DisplayName = "Missing attachments",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "missing1", DisplayName = "Pay with a screenshot the report does not hold", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Attachments = [new FileAttachment("lost.png", Path.Combine(nowhere, "lost.png")), new FileAttachment("shot.png", shot)],
                        Steps =
                        [
                            new ScenarioStep
                            {
                                Keyword = "When", Text = "the card is charged", Status = ExecutionResult.Passed,
                                Attachments = [new FileAttachment("lost-step.png", Path.Combine(nowhere, "lost-step.png")), new FileAttachment("gone.png", gone)]
                            }
                        ]
                    },
                    Example("card", Path.Combine(nowhere, "lost-outline.png")),
                    Example("cash", Path.Combine(nowhere, "lost-outline.png")),
                ]
            }
        };

        var reportsDir = Path.Combine(tempDir, "Reports");
        Directory.CreateDirectory(reportsDir);
        ReportGenerator.CopyAttachmentsToReportsFolder(features, reportsDir);

        var path = ReportGenerator.GenerateHtmlReport(
            Array.Empty<DiagramAsCode>(), features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(reportsDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);
        File.Delete(Path.Combine(reportsDir, "attachments", "gone.png"));

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    public static string GenerateReportWithCopiedAttachment(string tempDir, string outputDir, string fileName)
    {
        // Create a real source file with an absolute path
        var sourceFile = Path.Combine(tempDir, "openapi.json");
        File.WriteAllText(sourceFile, "{\"openapi\":\"3.0.0\"}");

        var features = new[]
        {
            new Feature
            {
                DisplayName = "API Spec Feature",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "copy1", DisplayName = "Spec is written to disk", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Steps =
                        [
                            new ScenarioStep
                            {
                                Keyword = "Then", Text = "the openapi spec is written to disk",
                                Status = ExecutionResult.Passed,
                                Attachments = [new FileAttachment("OpenAPI Spec", sourceFile)]
                            }
                        ]
                    }
                ]
            }
        };

        // Run the copy logic (rewrites RelativePath to attachments/openapi.json)
        var reportsDir = Path.Combine(tempDir, "Reports");
        Directory.CreateDirectory(reportsDir);
        ReportGenerator.CopyAttachmentsToReportsFolder(features, reportsDir);

        var diagrams = Array.Empty<DiagramAsCode>();

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    public static string GenerateReportWithComplexInlineParams(string tempDir, string outputDir, string fileName)
    {
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Complex Param Feature",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "cp1", DisplayName = "Small complex param renders inline", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Steps =
                        [
                            new ScenarioStep
                            {
                                Keyword = "Given",
                                Text = "a small recipe",
                                Status = ExecutionResult.Passed,
                                TextSegments =
                                [
                                    StepTextSegment.Literal("a small "),
                                    StepTextSegment.TableRef("recipe")
                                ],
                                Parameters =
                                [
                                    new StepParameter
                                    {
                                        Name = "recipe",
                                        Kind = StepParameterKind.Inline,
                                        InlineValue = new InlineParameterValue(
                                            "MuffinRecipeTestData { Name = Classic, Flour = Plain Flour }",
                                            null, VerificationStatus.NotApplicable)
                                    }
                                ]
                            },
                            new ScenarioStep
                            {
                                Keyword = "When",
                                Text = "I apply a large config",
                                Status = ExecutionResult.Passed,
                                TextSegments =
                                [
                                    StepTextSegment.Literal("I apply a large "),
                                    StepTextSegment.TableRef("config")
                                ],
                                Parameters =
                                [
                                    new StepParameter
                                    {
                                        Name = "config",
                                        Kind = StepParameterKind.Inline,
                                        InlineValue = new InlineParameterValue(
                                            "AppConfig { Host = localhost, Port = 8080, Timeout = 30, RetryCount = 3, Debug = True }",
                                            null, VerificationStatus.NotApplicable)
                                    }
                                ]
                            },
                            new ScenarioStep { Keyword = "Then", Text = "it should succeed", Status = ExecutionResult.Passed }
                        ]
                    }
                ]
            }
        };

        var diagrams = new[]
        {
            new DiagramAsCode("cp1", "", PlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    private const string DatabaseParticipantPlantUmlSource = """
        @startuml
        actor "Caller" as caller
        participant "OrderService" as svc
        database "CosmosDB" as cosmosdb #E74C3C

        caller -> svc : POST /api/orders
        note left
        Content-Type: application/json
        {"item":"Widget","qty":2}
        end note
        svc -[#E74C3C]> cosmosdb: CreateItemAsync
        note left
        {"id":"abc","item":"Widget","qty":2}
        end note
        cosmosdb -[#E74C3C]-> svc: 201 Created
        svc --> caller : 201 Created
        @enduml
        """;

    public static string GenerateReportWithDatabaseParticipant(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", DatabaseParticipantPlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    private const string WideDatabaseParticipantPlantUmlSource = """
        @startuml
        !pragma teoz true
        <style>
         .eventNote {
             BackgroundColor #cfecf7
             FontSize 11
             RoundCorner 10
         }
        </style>
        <style>
         .assertionNote {
             FontSize 11
             RoundCorner 5
         }
        </style>
        skinparam wrapWidth 800
        autonumber 1
        
        actor "Caller" as caller
        entity "Breakfast Provider" as breakfastProvider
        database "Spanner" as spanner
        
        
        hnote across <<stepDelimiter>> #black:<color:white>Given a valid customer preference request
        
        
        hnote across <<stepDelimiter>> #black:<color:white>When the customer preferences are saved
        
        caller -[#438DD5]> breakfastProvider: [[#iflow-67a2a680-5cb1-4b1e-a145-e5046cd095af PUT: /customer-preferences/d37d5aba2a244807b7fe008d01f6ba0f]]
        note left
        <color:#686868>[traceparent=00-22c760ca8f8c3943bc8a2430baf4bb99-1ce90250d46976e6-00]
        
        {
          "customerId": "d37d5aba2a244807b7fe008d01f6ba0f",
          "customerName": "Customer-5cb476e1634b4b6e885875b3ee037a3e",
          "preferredMilkType": "Oat",
          "likesExtraToppings": true,
          "favouriteItem": "Blueberry Pancakes"
        }
        end note
        breakfastProvider -[#E74C3C]> spanner: [[#iflow-81f4874d-c8e9-4174-9f48-9f50155ac238 InsertOrUpdate: /breakfast-db/CustomerPreferences]]
        note<<eventNote>> left
        UPSERT CustomerPreferences
        end note
        spanner -[#E74C3C]-> breakfastProvider: 
        breakfastProvider -[#438DD5]-> caller: OK
        note right
        {
          "customerId": "d37d5aba2a244807b7fe008d01f6ba0f",
          "customerName": "Customer-5cb476e1634b4b6e885875b3ee037a3e",
          "preferredMilkType": "Oat",
          "likesExtraToppings": true,
          "favouriteItem": "Blueberry Pancakes",
          "updatedAt": "2026-05-14T14:38:15.9062722Z"
        }
        end note
        
        hnote across <<stepDelimiter>> #black:<color:white>Then the preference response should contain the saved preferences
        
        
        hnote across <<assertionNote>> #d4edda
        ✓ Put steps response message status code should be OK
        end note
        
        
        hnote across <<assertionNote>> #d4edda
        ✓ Response content is valid json should be true
        end note
        
        
        hnote across <<assertionNote>> #d4edda
        ✓ Put steps response preferred milk type should be "Oat"
        end note
        
        
        hnote across <<assertionNote>> #d4edda
        ✓ Put steps response favourite item should be "Blueberry Pancakes"
        end note
        
        @enduml
        """;

    /// <summary>
    /// The wide-database fixture (JSON note + gray header, step bars, assertion notes, database
    /// participant — every toolbar gate ON) generated with configured toggle defaults resolved
    /// through the real options record. The workhorse fixture for ToggleDefaultsTests.
    /// </summary>
    public static string GenerateToggleDefaultsReport(string tempDir, string outputDir, string fileName,
        Action<ReportConfigurationOptions> configure, string? plantUmlSource = null)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", plantUmlSource ?? WideDatabaseParticipantPlantUmlSource)
        };

        var options = new ReportConfigurationOptions();
        configure(options);

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ReportToggleDefaultsResolver.Resolve(options, specifications: false));

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>The 45-line long-note fixture with configured toggle defaults — for the
    /// Details radio and truncate-lines zero-click facts.</summary>
    public static string GenerateLongNoteToggleDefaultsReport(string tempDir, string outputDir, string fileName,
        Action<ReportConfigurationOptions> configure) =>
        GenerateToggleDefaultsReport(tempDir, outputDir, fileName, configure, LongNotePlantUmlSource);

    /// <summary>
    /// A sequence diagram plus whole-test-flow activity and flame views for the same scenario
    /// (three diagram-type tabs), with configured toggle defaults: for the DiagramTab facts, and,
    /// given a stylesheet, for the painted-colour facts (the tabs render with or without
    /// internal-flow tracking; only the popup sheet depends on it).
    /// </summary>
    public static string GenerateWholeTestFlowToggleDefaultsReport(string tempDir, string outputDir, string fileName,
        Action<ReportConfigurationOptions> configure, string? stylesheet = null, bool internalFlowTracking = true)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", WideDatabaseParticipantPlantUmlSource)
        };

        using var activitySource = new System.Diagnostics.ActivitySource("Kronikol.Tests.ToggleDefaults.E2E");
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        System.Diagnostics.Activity.Current = null;
        var baseTime = DateTime.UtcNow;

        var root = activitySource.StartActivity("HTTP PUT /customer-preferences", System.Diagnostics.ActivityKind.Server)!;
        root.SetStartTime(baseTime);
        root.SetEndTime(baseTime.AddMilliseconds(500));
        var rootCtx = new System.Diagnostics.ActivityContext(root.TraceId, root.SpanId, System.Diagnostics.ActivityTraceFlags.Recorded);
        var child = activitySource.StartActivity("Spanner: InsertOrUpdate", System.Diagnostics.ActivityKind.Internal, rootCtx)!;
        child.SetStartTime(baseTime.AddMilliseconds(20));
        child.SetEndTime(baseTime.AddMilliseconds(400));

        var segments = new Dictionary<string, InternalFlowSegment>
        {
            ["iflow-test-t1"] = new(
                Guid.Empty, RequestResponseType.Request, "t1",
                baseTime, baseTime.AddMilliseconds(500), [root, child])
        };

        var options = new ReportConfigurationOptions();
        configure(options);

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            stylesheet, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            internalFlowTracking: internalFlowTracking,
            wholeTestSegments: segments,
            wholeTestVisualization: WholeTestFlowVisualization.Both,
            toggleDefaults: ReportToggleDefaultsResolver.Resolve(options, specifications: false));

        child.Dispose();
        root.Dispose();

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// One feature of <paramref name="scenarios"/> scenarios, each with a sequence diagram and its own whole-test flow,
    /// so each has the Sequence, Activity and Flame tabs on its "Diagrams" title line: a page several screens long of tab
    /// bars, for the bars far from the screen.
    /// </summary>
    public static string GenerateReportWithManyDiagramTabs(string tempDir, string outputDir, string fileName, int scenarios = 14)
    {
        var ids = Enumerable.Range(1, scenarios).Select(k => "tab-" + k).ToArray();
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Tabs Feature",
                Scenarios = ids.Select((id, k) => new Scenario
                {
                    Id = id, DisplayName = "Tabs scenario " + (k + 1), Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                    Steps =
                    [
                        new ScenarioStep { Keyword = "Given", Text = "the system is running", Status = ExecutionResult.Passed },
                        new ScenarioStep { Keyword = "When", Text = "I save my preferences", Status = ExecutionResult.Passed }
                    ]
                }).ToArray()
            }
        };
        var diagrams = ids.Select(id => new DiagramAsCode(id, "", WideDatabaseParticipantPlantUmlSource)).ToArray();

        using var activitySource = new System.Diagnostics.ActivitySource("Kronikol.Tests.ManyTabs.E2E");
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        var baseTime = DateTime.UtcNow;
        var segments = new Dictionary<string, InternalFlowSegment>();
        var spans = new List<System.Diagnostics.Activity>();
        foreach (var id in ids)
        {
            System.Diagnostics.Activity.Current = null;
            var root = activitySource.StartActivity("HTTP PUT /customer-preferences", System.Diagnostics.ActivityKind.Server)!;
            root.SetStartTime(baseTime);
            root.SetEndTime(baseTime.AddMilliseconds(500));
            var rootCtx = new System.Diagnostics.ActivityContext(root.TraceId, root.SpanId, System.Diagnostics.ActivityTraceFlags.Recorded);
            var child = activitySource.StartActivity("Spanner: InsertOrUpdate", System.Diagnostics.ActivityKind.Internal, rootCtx)!;
            child.SetStartTime(baseTime.AddMilliseconds(20));
            child.SetEndTime(baseTime.AddMilliseconds(400));
            segments["iflow-test-" + id] = new(Guid.Empty, RequestResponseType.Request, id, baseTime, baseTime.AddMilliseconds(500), [root, child]);
            spans.Add(child);
            spans.Add(root);
        }
        System.Diagnostics.Activity.Current = null;

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            internalFlowTracking: true,
            wholeTestSegments: segments,
            wholeTestVisualization: WholeTestFlowVisualization.Both,
            toggleDefaults: ReportToggleDefaultsResolver.Resolve(new ReportConfigurationOptions(), specifications: false));

        spans.ForEach(s => s.Dispose());
        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Two scenarios whose records hold markers as a run writes them (#100): "Two calls" made a GET and a POST around a
    /// step bar and an assertion note, "No call" wrote only a step bar and an assertion note. Its whole-test segments and
    /// the flame chart's boundary lines come from the real builder, fed the records as report generation feeds them.
    /// </summary>
    public static string GenerateReportWithMarkersInTheWholeTestFlow(string tempDir, string outputDir, string fileName)
    {
        using var activitySource = new System.Diagnostics.ActivitySource("Kronikol.Tests.MarkersInTheWholeTestFlow.E2E");
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = s => s.Name == "Kronikol.Tests.MarkersInTheWholeTestFlow.E2E",
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);

        var t0 = new DateTimeOffset(2026, 9, 27, 10, 0, 0, TimeSpan.Zero);
        var getTrace = System.Diagnostics.ActivityTraceId.CreateRandom();
        var postTrace = System.Diagnostics.ActivityTraceId.CreateRandom();
        var spans = new[]
        {
            Span(activitySource, "HTTP GET /orders", getTrace, t0.AddMilliseconds(9), 45),
            Span(activitySource, "SELECT orders", getTrace, t0.AddMilliseconds(20), 10),
            Span(activitySource, "HTTP POST /payments", postTrace, t0.AddMilliseconds(99), 45),
        };

        RequestResponseLog Marker(string testId, DateTimeOffset at, DiagramMarkerKind kind, bool start, string? plantUml = null) =>
            new(testId, testId, "", "", new Uri("http://override.com"), [], "", "", RequestResponseType.Request,
                Guid.NewGuid(), Guid.NewGuid(), false)
            { IsOverrideStart = start, IsOverrideEnd = !start, MarkerKind = kind, PlantUml = plantUml, Timestamp = at };

        RequestResponseLog Call(HttpMethod method, string path, Guid id, System.Diagnostics.ActivityTraceId trace, RequestResponseType type, DateTimeOffset at) =>
            new("Two calls", "calls", method, null, new Uri("http://orders" + path), [], "Orders", "Caller", type,
                Guid.NewGuid(), id, false, type == RequestResponseType.Response ? System.Net.HttpStatusCode.OK : null)
            { Timestamp = at, ActivityTraceId = trace.ToString() };

        var get = Guid.NewGuid();
        var post = Guid.NewGuid();
        var logs = new[]
        {
            Marker("calls", t0, DiagramMarkerKind.Step, true, "hnote across <<stepDelimiter>> #black:<color:white>Given a basket"),
            Marker("calls", t0.AddMilliseconds(1), DiagramMarkerKind.Step, false),
            Call(HttpMethod.Get, "/orders", get, getTrace, RequestResponseType.Request, t0.AddMilliseconds(10)),
            Call(HttpMethod.Get, "/orders", get, getTrace, RequestResponseType.Response, t0.AddMilliseconds(60)),
            Marker("calls", t0.AddMilliseconds(70), DiagramMarkerKind.Assertion, true, "hnote across <<assertionNote>> #DFF0D8\n✓ one order\nend note"),
            Marker("calls", t0.AddMilliseconds(71), DiagramMarkerKind.Assertion, false),
            Call(HttpMethod.Post, "/payments", post, postTrace, RequestResponseType.Request, t0.AddMilliseconds(100)),
            Call(HttpMethod.Post, "/payments", post, postTrace, RequestResponseType.Response, t0.AddMilliseconds(150)),
            Marker("quiet", t0.AddMilliseconds(30), DiagramMarkerKind.Step, true, "hnote across <<stepDelimiter>> #black:<color:white>Given nothing to call"),
            Marker("quiet", t0.AddMilliseconds(31), DiagramMarkerKind.Step, false),
            Marker("quiet", t0.AddMilliseconds(40), DiagramMarkerKind.Assertion, true, "hnote across <<assertionNote>> #DFF0D8\n✓ nothing called\nend note"),
            Marker("quiet", t0.AddMilliseconds(41), DiagramMarkerKind.Assertion, false),
        };

        var features = new[]
        {
            new Feature
            {
                DisplayName = "Whole test flow",
                Scenarios =
                [
                    new Scenario { Id = "calls", DisplayName = "Two calls", Result = ExecutionResult.Passed },
                    new Scenario { Id = "quiet", DisplayName = "No call", Result = ExecutionResult.Passed },
                ]
            }
        };

        var path = ReportGenerator.GenerateHtmlReport(
            [], features,
            t0.UtcDateTime, t0.UtcDateTime.AddSeconds(1),
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            internalFlowTracking: true,
            wholeTestSegments: InternalFlowSegmentBuilder.BuildWholeTestSegments(logs, spans),
            trackedLogs: logs,
            wholeTestVisualization: WholeTestFlowVisualization.Both);

        foreach (var span in spans) span.Dispose();

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;

        static System.Diagnostics.Activity Span(System.Diagnostics.ActivitySource source, string name,
            System.Diagnostics.ActivityTraceId trace, DateTimeOffset start, int milliseconds)
        {
            System.Diagnostics.Activity.Current = null;
            var span = source.StartActivity(name, System.Diagnostics.ActivityKind.Internal,
                new System.Diagnostics.ActivityContext(trace, System.Diagnostics.ActivitySpanId.CreateRandom(), System.Diagnostics.ActivityTraceFlags.Recorded))!;
            span.SetStartTime(start.UtcDateTime);
            span.SetEndTime(start.UtcDateTime.AddMilliseconds(milliseconds));
            return span;
        }
    }

    /// <summary>
    /// The viewport sweep's fixture: the widest header and the fullest scenario toolbar a reader can be
    /// given (plans/TOOLBAR_AT_EVERY_WIDTH_PLAN.md §4). Seventeen participants with the length spread of a
    /// real suite (three of them databases), six tags, a 69-character branch and a 52-character repository
    /// in the CI box, a diagram carrying an assertion note and a step bar (4.0.0 removed the opt-in note font select),
    /// with flow tracking the whole-test flow views (the Sequence, Activity and Flame tabs), and on the
    /// run report the component diagram every default run report with dependencies embeds. Each is the
    /// measured worst case of its kind; the default fixture has none of them.
    /// </summary>
    public static string GenerateReportWithWideHeader(string tempDir, string outputDir, string fileName,
        bool specifications, bool internalFlowTracking)
    {
        string[] dependencies =
        [
            "Azure Event Hub", "Reporting Database (SQL Server)", "Redis Cache", "Kafka Broker", "Orders API",
            "Payment Gateway", "MongoDB Atlas", "Cosmos DB", "Blob Storage", "Service Bus", "Elasticsearch",
            "Postgres Database", "ClickHouse", "Inventory Service", "Notification Service (SMTP)",
            "gRPC Pricing Service", "Storage Queue"
        ];
        var source = new System.Text.StringBuilder("@startuml\nactor \"Caller\" as caller\n");
        for (var i = 0; i < dependencies.Length; i++)
            source.Append((i % 5 == 1 ? "database" : "participant") + $" \"{dependencies[i]}\" as p{i}\n");
        source.Append("""
            hnote across <<stepDelimiter>> #black:<color:white>When the request is made
            caller -> p0 : POST /api/orders
            note left
            {"item":"Widget","qty":2}
            end note
            p0 -> p1 : INSERT INTO Orders
            p1 --> p0 : OK
            hnote across <<assertionNote>> #d4edda
            ✓ status code should be created
            end note
            p0 --> caller : 201 Created
            @enduml

            """);

        static Scenario Scenario(string id, string name, bool happy, ExecutionResult result, int ms, string[] tags) => new()
        {
            Id = id, DisplayName = name, IsHappyPath = happy, Result = result, Duration = TimeSpan.FromMilliseconds(ms), Tags = tags,
            Steps =
            [
                new ScenarioStep { Keyword = "Given", Text = "the system is running", Status = ExecutionResult.Passed },
                new ScenarioStep { Keyword = "When", Text = "the request is made", Status = result == ExecutionResult.Failed ? ExecutionResult.Failed : ExecutionResult.Passed },
                new ScenarioStep { Keyword = "Then", Text = "the response is checked", Status = result == ExecutionResult.Failed ? ExecutionResult.Skipped : ExecutionResult.Passed }
            ]
        };
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Order Feature",
                Scenarios =
                [
                    Scenario("w1", "Create order successfully", true, ExecutionResult.Passed, 2000, ["Happy Path", "Smoke"]),
                    Scenario("w2", "Delete order fails gracefully", false, specifications ? ExecutionResult.Passed : ExecutionResult.Failed, 5000, ["Happy Path", "Regression"]),
                    Scenario("w3", "List orders returns paginated results", true, ExecutionResult.Passed, 1000, ["Azure"]),
                ]
            },
            new Feature
            {
                DisplayName = "Payment Feature",
                Scenarios =
                [
                    Scenario("w4", "Process payment", true, ExecutionResult.Passed, 500, ["Happy Path"]),
                    Scenario("w5", "Refund payment", false, ExecutionResult.Skipped, 100, []),
                    Scenario("w6", "Reconcile nightly settlement batch", false, ExecutionResult.Passed, 9000, ["Slow", "Nightly"]),
                ]
            }
        };
        var diagrams = new[] { new DiagramAsCode("w1", "", source.ToString()), new DiagramAsCode("w2", "", source.ToString()), new DiagramAsCode("w4", "", source.ToString()) };

        using var activitySource = new System.Diagnostics.ActivitySource("Kronikol.Tests.ViewportSweep.E2E");
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        var now = DateTime.UtcNow;
        var spans = new List<System.Diagnostics.Activity>();
        Dictionary<string, InternalFlowSegment>? segments = null;
        if (internalFlowTracking)
        {
            segments = [];
            foreach (var id in new[] { "w1", "w2", "w4" })
            {
                System.Diagnostics.Activity.Current = null;
                var root = activitySource.StartActivity("HTTP POST /api/orders", System.Diagnostics.ActivityKind.Server)!;
                root.SetStartTime(now);
                root.SetEndTime(now.AddMilliseconds(500));
                var rootCtx = new System.Diagnostics.ActivityContext(root.TraceId, root.SpanId, System.Diagnostics.ActivityTraceFlags.Recorded);
                var child = activitySource.StartActivity("SQL INSERT Orders", System.Diagnostics.ActivityKind.Internal, rootCtx)!;
                child.SetStartTime(now.AddMilliseconds(20));
                child.SetEndTime(now.AddMilliseconds(400));
                segments["iflow-test-" + id] = new(Guid.Empty, RequestResponseType.Request, id, now, now.AddMilliseconds(500), [root, child]);
                spans.Add(child);
                spans.Add(root);
            }
        }

        var ci = new CiMetadata(CiEnvironment.GitHubActions, "20260922.17",
            "feature/KRON-1234-reconcile-nightly-settlement-batches-across-regions", "0123456789abcdef0123456789abcdef01234567",
            "https://github.com/my-organisation/breakfast-provider-integration-tests/actions/runs/17",
            "my-organisation/breakfast-provider-integration-tests", "17");

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            now, now.AddMinutes(3),
            specifications ? Kronikol.Stylesheets.VioletThemeStyleSheet : null, Path.Combine(tempDir, fileName),
            specifications ? "Service Specifications" : "Test Run Report", includeTestRunData: !specifications,
            generateBlankOnFailedTests: specifications,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            internalFlowTracking: internalFlowTracking,
            wholeTestSegments: segments,
            wholeTestVisualization: WholeTestFlowVisualization.Both,
            ciMetadata: specifications ? null : ci,
            componentDiagramPlantUml: specifications ? null : ToggleDefaultsComponentDiagramSource,
            toggleDefaults: ReportToggleDefaultsResolver.Resolve(new ReportConfigurationOptions(), specifications));

        foreach (var span in spans)
            span.Dispose();

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Every kind of content a feature or scenario holds, each carrying a token with no break
    /// opportunity or more columns than a narrow window has room for, shaped like the published
    /// BreakfastProvider reports' (LightBDD renders a parameter by its ToString(), which names its type):
    /// step text at four depths of sub-steps and in a background step; inline, tabular, tree and record
    /// parameters; a doc string, a comment, a long-named attachment and a 640 px inline image; a combined
    /// table; a failure with a diff; a rule, a feature description and an endpoint; a parameterized
    /// group's grouped table, which has no flat view (and so, before 3.29.3, no scrolling wrapper), and
    /// its row detail panels; a flat-view group. The sweep measures that none of it runs past the feature or scenario holding it,
    /// whose content-visibility clips what overflows out of sight.
    /// </summary>
    public static string GenerateReportWithWideContent(string tempDir, string outputDir, string fileName)
    {
        const string typeName = "System.Collections.Generic.List`1[BreakfastProvider.Tests.Component.Shared.Models.AppleCinnamonMuffinsRecipeTestData]";
        const string identifier = "LifecycleTestCustomer_1632818846264990595";
        const string url = "https://example.test/breakfast-provider/api/v1/orders/3fa85f6457174562b3fc2c963f66afa6/items?include=toppings";

        static ScenarioStep Step(string keyword, string text, params ScenarioStep[] subSteps) => new()
        {
            Keyword = keyword, Text = text, Status = ExecutionResult.Passed, SubSteps = subSteps.Length > 0 ? subSteps : null
        };
        static TabularCell Cell(string value) => new(value, null, VerificationStatus.NotApplicable);
        static StepTextSegment TypeParam() =>
            StepTextSegment.Param("recipeData", new InlineParameterValue(typeName, null, VerificationStatus.NotApplicable));

        // 640 px wide: attachment images are capped at 320 px, more than a phone's scenario has room for.
        Directory.CreateDirectory(Path.Combine(tempDir, "attachments"));
        File.WriteAllText(Path.Combine(tempDir, "attachments", "screenshot.svg"),
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"640\" height=\"120\"><rect width=\"640\" height=\"120\" fill=\"#8ab4f8\"/></svg>");

        string[] columns = ["Key", "Recipe Name", "Flour", "Apples", "Cinnamon", "Pan Type", "Batch Id"];
        static TabularRow Row(string key) => new(TableRowType.Matching,
            [Cell(key), Cell("Spiced Deluxe"), Cell("Almond Flour"), Cell("Pink Lady"), Cell("Saigon"), Cell("SiliconeMuffinPan"), Cell(identifier)]);
        var table = new TabularParameterValue([.. columns.Select((c, i) => new TabularColumn(c, i == 0))], [Row("1"), Row("2")]);

        var contentKinds = new Scenario
        {
            Id = "wc1", DisplayName = "Every step content kind for " + identifier, IsHappyPath = true,
            Result = ExecutionResult.Failed, Duration = TimeSpan.FromSeconds(3),
            Description = "Checks the order at " + url + " from end to end.",
            Tags = ["Happy Path", identifier],
            ErrorMessage = $"Expected: \"{identifier}\"\nActual: \"{identifier}_Mismatch\"",
            ErrorStackTrace = "   at BreakfastProvider.Tests.Component.Orders.OrderLifecycleTests.Then_the_order_is_retrievable_for_" + identifier
                + "() in /home/runner/work/breakfast-provider/tests/Component/Orders/OrderLifecycleTests.cs:line 142",
            Attachments = [new FileAttachment("response_body_for_" + identifier + ".json", "attachments/response.json", "application/json")],
            BackgroundSteps = [Step("Given", "the customer " + identifier + " exists")],
            Steps =
            [
                Step("Given", "an order posted to " + url),
                new ScenarioStep
                {
                    Keyword = "And", Text = "a recipe", Status = ExecutionResult.Passed,
                    TextSegments = [StepTextSegment.Literal("a muffin recipe in "), TypeParam()]
                },
                new ScenarioStep
                {
                    Keyword = "And", Text = "the batches", Status = ExecutionResult.Passed,
                    TextSegments = [StepTextSegment.Literal("the batches "), StepTextSegment.TableRef("batches")],
                    Parameters = [new StepParameter { Name = "batches", Kind = StepParameterKind.Tabular, TabularValue = table }]
                },
                new ScenarioStep
                {
                    Keyword = "And", Text = "the ingredients", Status = ExecutionResult.Passed,
                    TextSegments = [StepTextSegment.Literal("the ingredients "), StepTextSegment.TableRef("ingredients")],
                    Parameters =
                    [
                        new StepParameter
                        {
                            Name = "ingredients", Kind = StepParameterKind.Tree,
                            TreeValue = new TreeParameterValue(new TreeNode("$", "$", "", null, VerificationStatus.NotApplicable,
                            [
                                new TreeNode("$.Recipe", "Recipe", typeName, null, VerificationStatus.Success, null),
                                new TreeNode("$.Customer", "Customer", identifier, null, VerificationStatus.Success, null)
                            ]))
                        }
                    ]
                },
                new ScenarioStep
                {
                    Keyword = "When", Text = "the order is sent", Status = ExecutionResult.Passed,
                    DocString = "{\"customerId\":\"" + identifier + "\",\"recipe\":\"" + typeName + "\",\"callback\":\"" + url + "\"}",
                    DocStringMediaType = "json",
                    Comments = ["retried for " + identifier],
                    Attachments =
                    [
                        new FileAttachment("request_body_for_" + identifier + ".json", "attachments/request.json", "application/json"),
                        new FileAttachment("screenshot.svg", "attachments/screenshot.svg", "image/svg+xml")
                    ]
                },
                Step("Then", "the audit is complete",
                    Step("And", "audit steps response should contain [ a => a.Details.Contains('" + identifier + "') ]",
                        Step("And", "=> _log provider entries should contain [ e => e.Message.Contains('TelemetryTest_8799047449885538831') ]",
                            Step("And", "retrieval steps response customer name should be '" + identifier + "'"))))
            ]
        };

        // Given and Then tables sharing a key column render as one combined table.
        var combined = new Scenario
        {
            Id = "wc2", DisplayName = "Batches round trip", IsHappyPath = false,
            Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
            Steps =
            [
                new ScenarioStep
                {
                    Keyword = "Given", Text = "the batches", Status = ExecutionResult.Passed,
                    TextSegments = [StepTextSegment.Literal("the batches "), StepTextSegment.TableRef("input")],
                    Parameters = [new StepParameter { Name = "input", Kind = StepParameterKind.Tabular, TabularValue = table }]
                },
                new ScenarioStep
                {
                    Keyword = "Then", Text = "the stored batches", Status = ExecutionResult.Passed,
                    TextSegments = [StepTextSegment.Literal("the stored batches "), StepTextSegment.TableRef("output")],
                    Parameters = [new StepParameter { Name = "output", Kind = StepParameterKind.Tabular, TabularValue = table }]
                }
            ]
        };

        // Nine parameters, one of them a record: the grouped table is wider than a scenario at 780 to 900 px.
        static Scenario Recipe(string id, string name, ExecutionResult result) => new()
        {
            Id = id, DisplayName = $"Different muffin recipes should produce the expected batch ({name})",
            Result = result, Duration = TimeSpan.FromMilliseconds(800),
            OutlineId = "DifferentMuffinRecipes",
            ExampleValues = new Dictionary<string, string>
            {
                ["Recipe Name"] = name, ["Flour"] = "Almond Flour", ["Apples"] = "Pink Lady", ["Cinnamon"] = "Saigon",
                ["Temperature"] = "190", ["Duration Minutes"] = "20", ["Pan Type"] = "SiliconeMuffinPan", ["Batch Id"] = identifier,
                ["Recipe"] = "MuffinRecipeTestData { Flour = Almond Flour, Apples = Pink Lady }"
            },
            Steps =
            [
                new ScenarioStep
                {
                    Keyword = "Given", Text = "a recipe", Status = ExecutionResult.Passed,
                    TextSegments = [StepTextSegment.Literal($"A {name} muffin recipe at 190 degrees for 20 minutes in "), TypeParam()]
                },
                Step("Then", "the batch should contain [ b => b.Id == '" + identifier + "' ]")
            ]
        };

        static Scenario Bake(string id, string name) => new()
        {
            Id = id, DisplayName = "Bake(recipe)", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
            OutlineId = "Bake",
            ExampleValues = new Dictionary<string, string> { ["Recipe"] = "{ Flour = Plain, Eggs = 2 }" },
            ExampleRawValues = new Dictionary<string, object?> { ["Recipe"] = new Dictionary<string, object?> { ["Flour"] = "Plain", ["Eggs"] = 2 } },
            ExampleFlatValues = new Dictionary<string, string> { ["RecipeName"] = name, ["Flour"] = "Plain", ["Eggs"] = "2", ["BatchId"] = identifier + "_" + typeName },
            Steps = [Step("Given", "a " + name + " recipe"), Step("Then", "the result is bread")]
        };

        var features = new[]
        {
            new Feature
            {
                DisplayName = "Order lifecycle for " + identifier,
                Description = "Covers the orders API at " + url + ".",
                Endpoint = "/api/v1/orders/{orderId}/items/" + identifier,
                Tags = [identifier],
                Scenarios = [contentKinds, combined]
            },
            new Feature
            {
                DisplayName = "Muffin recipes",
                Scenarios = [Recipe("wr1", "Spiced Deluxe", ExecutionResult.Passed), Recipe("wr2", "Classic", ExecutionResult.Failed), Recipe("wr3", "Wholemeal", ExecutionResult.Skipped)]
            },
            new Feature { DisplayName = "Baking", Scenarios = [Bake("wb1", "Classic"), Bake("wb2", "Rustic")] },
            new Feature
            {
                DisplayName = "Batch rules",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "wu1", DisplayName = "A batch keeps its customer", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Rule = "Every_batch_belongs_to_" + identifier,
                        Steps = [Step("Given", "a batch for " + identifier), Step("Then", "the batch keeps its customer")]
                    }
                ]
            }
        };
        var diagrams = new[] { new DiagramAsCode("wc1", "", PlantUmlSource), new DiagramAsCode("wc2", "", PlantUmlSource) };

        var ci = new CiMetadata(CiEnvironment.GitHubActions, "20260924.3", "main", "0123456789abcdef0123456789abcdef01234567",
            "https://github.com/my-organisation/breakfast-provider-integration-tests/actions/runs/3",
            "my-organisation/breakfast-provider-integration-tests", "3");
        var now = DateTime.UtcNow;
        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            now, now.AddMinutes(3),
            null, Path.Combine(tempDir, fileName), "Test Run Report", includeTestRunData: true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            ciMetadata: ci,
            groupParameterizedTests: true);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>The single-token scenario name <see cref="GenerateReportWithEverySection"/> gives its second
    /// failing scenario: a test method reported by its full name.</summary>
    public const string EverySectionTokenName =
        "BreakfastProvider.Tests.Component.Orders.OrderReconciliationTests.Reconciling_the_nightly_settlement_batches_settles_each_order_exactly_once";

    /// <summary>The participant <see cref="GenerateReportWithEverySection"/> names by a typed client, which
    /// becomes a dependency chip in the filtering box.</summary>
    public const string EverySectionTokenDependency = "BreakfastProvider.Api.Clients.NightlySettlementLedgerHttpClient";

    /// <summary>
    /// Every section a run report holds outside its features, each carrying the long tokens a real run
    /// gives it: failure clusters whose shared message names an exception type, a method and a URL, one of
    /// whose scenarios is a test method reported by its full name; the History section, whose stream is a
    /// Dependabot branch and whose lists hold that name; report diagnostics naming a type and a path;
    /// background calls to a long path; a dependency chip named after a typed client and a category named
    /// after a type; the long branch in the CI box; the timeline and the component diagram. The features
    /// hold ordinary content: this page is about what sits around them, which no feature clips, so what
    /// overflows it scrolls the whole page sideways.
    /// </summary>
    /// <param name="labsPageFileName">When given, the labs page drawn from the same history and diagnostics is written
    /// beside the report under this name (plans/HISTORY_AND_DIAGNOSTICS_MOVE_PLAN.md), linking to it.</param>
    public static string GenerateReportWithEverySection(string tempDir, string outputDir, string fileName, string? labsPageFileName = null)
    {
        const string suite = "BreakfastProvider.Tests.Component.LightBDD.xUnit3.OrderReconciliationAcrossRegions";
        const string error = "System.InvalidOperationException: Sequence contains no matching element in "
            + "BreakfastProvider.Api.Services.OrderReconciliation.NightlySettlementBatchReconciler.ReconcileAcrossRegionsAsync calling "
            + "https://breakfast-provider-integration-tests.example.com/api/v1/orders/reconciliation/nightly-settlement-batches?region=eu-west-1";
        static string Name(int i) => i == 2
            ? EverySectionTokenName
            : $"Reconciling the nightly settlement batches across every region settles order {i} exactly once";

        var features = new[]
        {
            new Feature
            {
                DisplayName = "Order reconciliation across regions",
                Scenarios = [.. Enumerable.Range(1, 4).Select(i => new Scenario
                {
                    Id = $"es{i}", DisplayName = Name(i), Result = i == 4 ? ExecutionResult.Passed : ExecutionResult.Failed,
                    Duration = TimeSpan.FromMilliseconds(200 * i), ErrorMessage = i == 4 ? null : error,
                    Tags = ["Regression", "BreakfastProvider.Tests.Categories.CrossRegionSettlement"],
                    Steps = [new ScenarioStep { Keyword = "Given", Text = "the ledger service is available", Status = ExecutionResult.Passed }]
                })]
            },
            new Feature
            {
                DisplayName = "Payments",
                Scenarios = [new Scenario { Id = "es5", DisplayName = "Pay by card", Result = ExecutionResult.Passed, Duration = TimeSpan.FromMilliseconds(90) }]
            }
        };
        var source = "@startuml\nactor \"Caller\" as caller\nparticipant \"Nightly Settlement Ledger Service\" as l\n"
            + $"participant \"{EverySectionTokenDependency}\" as l2\n"
            + "caller -> l : POST /api/v1/orders/reconciliation\ncaller -> l2 : GET /settlements\nl --> caller : 500\n@enduml\n";
        var diagrams = features.SelectMany(f => f.Scenarios).Select(s => new DiagramAsCode(s.Id, "", source)).ToArray();

        var ci = new CiMetadata(CiEnvironment.GitHubActions, "20260925.4",
            "dependabot/nuget/src/BreakfastProvider.Api/Microsoft.Extensions.Http.Resilience-9.10.0", "0123456789abcdef0123456789abcdef01234567",
            "https://github.com/my-organisation/breakfast-provider-integration-tests/actions/runs/4",
            "my-organisation/breakfast-provider-integration-tests", "4");

        // Six earlier runs on the same branch: the first three scenarios passed every time, so this run's
        // failures are new, and the fourth alternated, so it is flaky.
        var at = new DateTimeOffset(2026, 9, 25, 12, 0, 0, TimeSpan.Zero);
        var ledger = Path.Combine(tempDir, "ledger-" + Guid.NewGuid().ToString("N")[..8], "history.jsonl");
        var (roster, run, _) = Kronikol.History.HistoryRunBuilder.Build(features, [], suite, ci, at, new Kronikol.History.HistoryBuildOptions(), "e2e:99:1");
        for (var i = 0; i < 6; i++)
        {
            var results = i % 2 == 0 ? "PPPFP" : "PPPPP";
            var prior = run with
            {
                Id = $"e2e:{i + 1}:1", At = at.AddHours(i - 6), Commit = $"c{i + 1:D6}", Results = results,
                Attempts = new string('-', results.Length), Durations = [200, 400, 600, 800, 90],
                Errors = results.Select(r => r == 'F' ? "e1" : null).ToArray(),
                ErrorText = results.Contains('F') ? new Dictionary<string, string> { ["e1"] = error } : new Dictionary<string, string>()
            };
            var appended = Kronikol.History.HistoryLedgerWriter.Append(ledger, roster, prior, "3.29.4");
            if (appended.Outcome != Kronikol.History.HistoryAppendOutcome.Appended)
                throw new InvalidOperationException($"seeding the ledger failed: {appended.Message}");
        }
        var held = Kronikol.History.HistoryLedgerReader.Read(ledger, 50).Ledger ?? throw new InvalidOperationException("the seeded ledger did not read back");
        var history = Kronikol.History.HistoryAnalyzer.Analyse(held, roster, run, new Kronikol.History.HistoryAnalysisOptions { MinRuns = 3 });

        var diagnostics = new List<DiagnosticEntry>
        {
            new(DiagnosticKind.RenderFailure, "The PlantUML engine gave up on a diagram of 14,203 lines: BreakfastProvider.Api.Services.OrderReconciliation.NightlySettlementBatchReconciler", "es1"),
            new(DiagnosticKind.MalformedLine, "Skipped a capture line at C:/agents/_work/1/s/tests/BreakfastProvider.Tests.Component/bin/Release/net10.0/Reports/captures/interactions.ndjson:1234")
        };
        var calls = Enumerable.Range(0, 3).Select(_ => new RequestResponseLog(
            Name(1), "es1", HttpMethod.Post, null,
            new Uri("https://ledger.example.com/api/v1/orders/reconciliation/nightly-settlement-batches/2026-09-25/regions/eu-west-1/retry-after-timeout"),
            [], "Nightly Settlement Ledger Service (eu-west-1)", "Caller", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false)).ToList();
        var background = new BackgroundCalls(3, [new BackgroundCallGroup("es1", Name(1), 3, at)], calls);

        if (labsPageFileName is not null)
        {
            File.WriteAllText(Path.Combine(tempDir, labsPageFileName), LabsReportGenerator.Build(
                new LabsPage("Test Run Report", features, suite, history, diagnostics, fileName, "e2e:99:1", at)));
            File.Copy(Path.Combine(tempDir, labsPageFileName), Path.Combine(outputDir, labsPageFileName), true);
        }

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            at.UtcDateTime.AddMinutes(-3), at.UtcDateTime,
            null, Path.Combine(tempDir, fileName), "Test Run Report", includeTestRunData: true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            ciMetadata: ci,
            componentDiagramPlantUml: ToggleDefaultsComponentDiagramSource,
            diagnostics: diagnostics,
            background: background,
            suite: suite,
            history: history,
            showHistorySection: true,
            showReportDiagnostics: true);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    private const string ToggleDefaultsComponentDiagramSource = """
        @startuml
        rectangle "Caller" as caller
        rectangle "OrderService" as svc
        caller --> svc
        @enduml
        """;

    /// <summary>
    /// A report with both toolbar panels available — scenario durations (timeline) and an embedded
    /// component diagram — with configured toggle defaults, for the panel-visibility facts.
    /// </summary>
    public static string GenerateComponentTimelineToggleDefaultsReport(string tempDir, string outputDir, string fileName,
        Action<ReportConfigurationOptions> configure)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", WideDatabaseParticipantPlantUmlSource)
        };

        var options = new ReportConfigurationOptions();
        configure(options);

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            componentDiagramPlantUml: ToggleDefaultsComponentDiagramSource,
            toggleDefaults: ReportToggleDefaultsResolver.Resolve(options, specifications: false));

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Both report shapes (Specifications + TestRunReport) generated from ONE options record,
    /// mirroring the two real GenerateReports call sites — for the inheritance facts. Uses
    /// all-passing features so the Specifications shape (generateBlankOnFailedTests) has content.
    /// </summary>
    public static (string SpecificationsUri, string TestRunUri) GenerateBothReportsWithToggleDefaults(
        string tempDir, string outputDir, string baseName, Action<ReportConfigurationOptions> configure)
    {
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Inheritance Feature",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "t1", DisplayName = "Inherited scenario", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "a valid customer preference request", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "the preferences are saved", Status = ExecutionResult.Passed }
                        ]
                    }
                ]
            }
        };
        var diagrams = new[] { new DiagramAsCode("t1", "", WideDatabaseParticipantPlantUmlSource) };

        var options = new ReportConfigurationOptions();
        configure(options);

        var specPath = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            Kronikol.Stylesheets.VioletThemeStyleSheet, Path.Combine(tempDir, $"{baseName}_Specifications.html"),
            "Service Specifications", false,
            generateBlankOnFailedTests: true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ReportToggleDefaultsResolver.Resolve(options, specifications: true));

        var testRunPath = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, $"{baseName}_TestRunReport.html"), "Test Run Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ReportToggleDefaultsResolver.Resolve(options, specifications: false));

        File.Copy(specPath, Path.Combine(outputDir, $"{baseName}_Specifications.html"), true);
        File.Copy(testRunPath, Path.Combine(outputDir, $"{baseName}_TestRunReport.html"), true);
        return (new Uri(specPath).AbsoluteUri, new Uri(testRunPath).AbsoluteUri);
    }

    public static string GenerateReportWithWideDatabaseParticipant(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", WideDatabaseParticipantPlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    private const string CollectionsParticipantPlantUmlSource = """
        @startuml
        actor "Caller" as caller
        participant "OrderService" as svc
        collections "Redis" as redis #F39C12

        caller -> svc : POST /api/orders
        note left
        Content-Type: application/json
        {"item":"Widget","qty":2}
        end note
        svc -[#F39C12]> redis: GET cache:orders
        note left
        key=orders:widget
        end note
        redis -[#F39C12]-> svc: (nil)
        svc --> caller : 201 Created
        @enduml
        """;

    public static string GenerateReportWithCollectionsParticipant(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", CollectionsParticipantPlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    private const string MixedDatabaseCollectionsPlantUmlSource = """
        @startuml
        actor "Caller" as caller
        participant "OrderService" as svc
        database "CosmosDB" as cosmosdb #E74C3C
        collections "Redis" as redis #F39C12

        caller -> svc : POST /api/orders
        svc -[#F39C12]> redis: GET cache:orders
        redis -[#F39C12]-> svc: (nil)
        svc -[#E74C3C]> cosmosdb: CreateItemAsync
        cosmosdb -[#E74C3C]-> svc: 201 Created
        svc -[#F39C12]> redis: SET cache:orders
        redis -[#F39C12]-> svc: OK
        svc --> caller : 201 Created
        @enduml
        """;

    public static string GenerateReportWithMixedDatabaseCollections(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", MixedDatabaseCollectionsPlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Generates a report with a single diagram that exceeds the height threshold (12000px estimated)
    /// by having many arrow pairs, triggering client-side fragment splitting via splitDiagramSource.
    /// </summary>
    public static string GenerateReportWithFragmentedDiagram(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();

        // Generate many request-response pairs to exceed _maxDiagramHeight (12000px)
        // Each arrow ≈ 45px, so 300 arrows = 13500px > 12000px threshold
        var arrows = string.Join("\n", Enumerable.Range(1, 150).Select(i => $"""
            caller -> svc : GET /api/item/{i}
            svc --> caller : OK
            """));

        var source = $$"""
            @startuml
            !pragma teoz true
            skinparam wrapWidth 800
            autonumber 1
            actor "Caller" as caller
            entity "Service" as svc
            caller -> svc : POST /api/data
            note left
            <color:#686868>[traceparent=00-abc-123-00]

            {
              "action": "create",
              "item": "widget"
            }
            end note
            svc --> caller : OK
            note right
            {
              "status": "success",
              "id": "test-123"
            }
            end note
            {{arrows}}
            @enduml
            """;

        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", source)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// PlantUML source modelled on the user-reported bug: database participant with
    /// step delimiters, assertion notes, and a database response note (n=1) that gets
    /// stripped when databases are hidden — causing note-index mismatch.
    /// Original notes: 0=request (left), 1=db-response (right "n=1"), 2=api-response (right JSON).
    /// After hiding databases: 0=request, 1=api-response → index shift.
    /// </summary>
    private const string DatabaseStepNoteCollapseSource = """
        @startuml
        !pragma teoz true
        <style>
         .assertionNote {
             FontSize 11
             RoundCorner 5
         }
        </style>
        skinparam wrapWidth 800
        autonumber 1

        actor "Caller" as caller
        entity "Breakfast Provider" as breakfastProvider
        database "MongoDB" as mongoDB

        hnote across <<stepDelimiter>> #black:<color:white>GIVEN A valid chef note request

        hnote across <<stepDelimiter>> #black:<color:white>WHEN The note is submitted

        caller -[#438DD5]> breakfastProvider: POST /chef-notes
        note left
        {
          "recipeName": "Recipe-abc",
          "chefName": "Chef-xyz",
          "noteText": "Remember to fold the batter gently.",
          "category": "Technique",
          "requestPriority": "urgent"
        }
        end note
        breakfastProvider -[#E74C3C]> mongoDB: Insert chef_notes
        mongoDB -[#E74C3C]-> breakfastProvider: OK
        note right
        n=1
        end note
        breakfastProvider -[#438DD5]-> caller: Created
        note right
        {
          "noteId": "abc-123",
          "recipeName": "Recipe-abc",
          "chefName": "Chef-xyz",
          "noteText": "Remember to fold the batter gently.",
          "category": "Technique",
          "createdAt": "2026-05-17T16:00:50Z"
        }
        end note

        hnote across <<stepDelimiter>> #black:<color:white>THEN The response should contain the created note

        hnote across <<assertionNote>> #d4edda
        ✓ Status code should be Created
        end note

        hnote across <<assertionNote>> #d4edda
        ✓ Response recipe name should be correct
        end note

        @enduml
        """;

    /// <summary>
    /// A diagram long enough for the page to split it into fragments, where every step reads the database before it
    /// answers: hiding Databases removes a note per step, so a response note's index in the drawn source is about half
    /// its index in the original one. Each response ends with a field ("End of item N") past a collapsed note's
    /// 60-character preview.
    /// </summary>
    public static string GenerateReportWithDatabaseNotesAcrossFragments(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var steps = new System.Text.StringBuilder();
        for (var i = 1; i <= 100; i++)
            steps.Append($$"""

                caller -[#438DD5]> svc : GET /api/item/{{i}}
                svc -[#E74C3C]> db : Select item {{i}}
                db -[#E74C3C]-> svc : OK
                note right
                n={{i}}
                end note
                svc -[#438DD5]-> caller : OK
                note right
                {
                  "id": {{i}},
                  "name": "Item {{i}}",
                  "colour": "Colour {{i}}",
                  "size": "Size {{i}}",
                  "tail": "End of item {{i}}"
                }
                end note

                """);
        var source = """
            @startuml
            !pragma teoz true
            skinparam wrapWidth 800
            autonumber 1

            actor "Caller" as caller
            entity "Service" as svc
            database "Database" as db

            """ + steps + "\n@enduml\n";
        var diagrams = new[] { new DiagramAsCode("t1", "", source) };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    public static string GenerateReportWithDatabaseStepNoteCollapse(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", DatabaseStepNoteCollapseSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// PlantUML source using colored arrow syntax (-[#color]> and -[#color]->) with
    /// step delimiters and assertion notes, modelled on real-world ReqNRoll test output.
    /// Generates enough interactions to exceed _maxDiagramHeight (12000px) and trigger
    /// client-side fragment splitting via splitDiagramSource.
    /// </summary>
    private static string ColoredArrowPlantUmlSource
    {
        get
        {
            // Build 100 colored request-response pairs (200 arrows ≈ 9000px)
            // plus step delimiters and assertion notes to push past 12000px
            var interactions = new System.Text.StringBuilder();
            for (int i = 1; i <= 100; i++)
            {
                interactions.AppendLine(
                    $"\nhnote across <<stepDelimiter>> #black:<color:white>Step {i}\n" +
                    $"\ncaller -[#438DD5]> svc : [[#iflow-{i} GET: /api/item/{i}]]\n" +
                    $"note left\n<color:#686868>[traceparent=00-abc-{i.ToString("D3")}-00]\nend note\n" +
                    $"svc -[#438DD5]-> caller : OK\n" +
                    "note right\n" +
                    "{\n" +
                    $"  \"id\": {i},\n" +
                    $"  \"name\": \"Item {i}\"\n" +
                    "}\nend note\n" +
                    "\nhnote across <<assertionNote>> #d4edda\n" +
                    $"✓ Response status should be OK for item {i}\nend note\n");
            }

            return """
                @startuml
                !pragma teoz true
                <style>
                 .eventNote {
                     BackgroundColor #cfecf7
                     FontSize 11
                     RoundCorner 10
                 }
                </style>
                <style>
                 .assertionNote {
                     FontSize 11
                     RoundCorner 5
                 }
                </style>
                skinparam wrapWidth 800
                autonumber 1

                actor "Caller" as caller
                entity "Service" as svc
                database "Database" as db

                """ + interactions + "\n@enduml\n";
        }
    }

    public static string GenerateReportWithColoredArrows(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", ColoredArrowPlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    private static string LargeNotePlantUmlSource
    {
        get
        {
            // Build 50 colored request-response pairs with small notes (~7650px estimated height)
            // then one pair with a very large note (>15000 chars) that triggers chunkLargeNotes.
            // Combined, Part 0 of the chunked split exceeds 12000px and gets height-split.
            // This reproduces the bug where Part 0 (no @enduml) has its last 'end note'
            // excluded by parseDiagramStructure, leaving an unclosed note in the fragment.
            var interactions = new System.Text.StringBuilder();
            for (int i = 1; i <= 50; i++)
            {
                interactions.AppendLine(
                    $"caller -[#438DD5]> svc : [[#iflow-{i} GET: /api/item/{i}]]\n" +
                    "note left\n" +
                    $"<color:#686868>[traceparent=00-abc-{i:D3}-00]\n" +
                    "end note\n" +
                    "svc -[#438DD5]-> caller : OK\n" +
                    "note right\n" +
                    $"{{\"id\":{i},\"name\":\"Item {i}\"}}\n" +
                    "end note");
            }

            // Add an arrow pair with a very large note (>15000 chars)
            interactions.AppendLine("svc -[#E74C3C]> db : Query /data");
            interactions.AppendLine("note left\nSELECT * FROM items\nend note");
            interactions.AppendLine("db -[#E74C3C]-> svc : OK");
            interactions.AppendLine("note right");
            interactions.AppendLine("{");
            for (int j = 0; j < 500; j++)
            {
                interactions.AppendLine($"  \"item_{j:D4}\": \"value_{j:D4}_xxxxxxxxxxxx\",");
            }
            interactions.AppendLine("}");
            interactions.AppendLine("end note");

            // One more arrow after the large note
            interactions.AppendLine("svc -[#438DD5]-> caller : OK");

            return """
                @startuml
                !pragma teoz true
                <style>
                 .eventNote {
                     BackgroundColor #cfecf7
                     FontSize 11
                     RoundCorner 10
                 }
                </style>
                <style>
                 .assertionNote {
                     FontSize 11
                     RoundCorner 5
                 }
                </style>
                skinparam wrapWidth 800
                autonumber 1

                actor "Caller" as caller
                entity "Service" as svc
                database "Database" as db

                """ + interactions + "\n@enduml\n";
        }
    }

    public static string GenerateReportWithLargeNote(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", LargeNotePlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            // a long note drawn in full: its facts need it cut across diagrams
            toggleDefaults: InFull(ClassicStart));

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Generates a report with a continuation diagram that includes database and collections
    /// participant types. Reproduces a real-world scenario where the continuation diagram has
    /// actor + entity + collections (Redis) + database (BigQuery) participants, which can cause
    /// findNoteGroups to misidentify participant shapes (especially database cylinders) as notes.
    /// </summary>
    public static string GenerateReportWithDatabaseContinuationSplit(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();

        var continuedContent = string.Join("\n",
            Enumerable.Range(1, 80).Select(i =>
                $"    \"field_{i}\": {{\"type\": \"string\", \"description\": \"Field {i} description\"}},"
            ));

        // Diagram 1: request with a large response note ending in "..Continued On Next Diagram.."
        var source1 = $$"""
            @startuml
            !pragma teoz true
            skinparam wrapWidth 800
            autonumber 1
            actor "Caller" as caller
            entity "Data Insights API" as api
            collections "Redis" as redis
            database "BigQuery" as bq

            caller -[#438DD5]> api : POST /api/query
            note left
            <color:#686868>[traceparent=00-abc-def-00]
            end note
            api -[#E74C3C]> bq : Query /data
            note left
            SELECT * FROM dataset.table
            end note
            bq -[#E74C3C]-> api : OK
            note right
            <color:#686868>[X-Correlation-Id=test-456]

            {
              "configuration": {
                "jobType": "QUERY",
                "query": {
                  "query": "SELECT * FROM dataset.table WHERE date > '2026-01-01'",
                  "queryParameters": [
            {{continuedContent}}
              ..Continued On Next Diagram..
            end note
            @enduml
            """;

        // Diagram 2: continuation note with database + collections participants
        var source2 = $$"""
            @startuml
            !pragma teoz true
            skinparam wrapWidth 800
            autonumber 5
            actor "Caller" as caller
            entity "Data Insights API" as api
            collections "Redis" as redis
            database "BigQuery" as bq

            bq -[#E74C3C]-> api : OK
            note right
            ..Continued From Previous Diagram..
            {{continuedContent}}
                }
              }
            }
            end note
            api -[#438DD5]-> caller : OK
            note right
            {
              "configuration": {
                "jobType": "QUERY",
                "status": "DONE"
              }
            }
            end note
            @enduml
            """;

        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", source1),
            new DiagramAsCode("t1", "", source2)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Generates a single-container report where a large note (>15k chars) triggers
    /// client-side chunkLargeNotes splitting, with step delimiters and database/collections
    /// participants matching the real-world Data Insights API scenario.
    /// </summary>
    public static string GenerateReportWithChunkedDatabaseNote(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();

        var largeQuery = string.Concat(Enumerable.Repeat(
            "        SAFE_DIVIDE((t.total_cards - t.total_cards_lag), t.total_cards_lag) AS unique_customers_change,\n", 200));

        var queryParams = string.Join("\n",
            new[] { "LocationId", "reportDate", "comparisonPeriod", "cadence", "ChartWeeksCount" }
                .Select(name =>
                    "    {\n" +
                    $"      \"name\": \"{name}\",\n" +
                    "      \"parameterType\": {\n" +
                    "        \"type\": \"STRING\"\n" +
                    "      },\n" +
                    "      \"parameterValue\": {\n" +
                    "        \"value\": \"test-value\"\n" +
                    "      }\n" +
                    "    },"));

        var source = $$"""
            @startuml
            !pragma teoz true
            <style>
             .assertionNote {
                 FontSize 11
                 RoundCorner 5
             }
            </style>
            skinparam wrapWidth 800
            autonumber 1

            actor "Caller" as caller
            entity "Data Insights API" as dataInsightsAPI
            collections "Redis" as redis
            database "BigQuery" as bigQuery


            hnote across <<stepDelimiter>> #black:<color:white>Given I use a location id "756152205962546"


            hnote across <<stepDelimiter>> #black:<color:white>When I call the insights data endpoint

            caller -[#438DD5]> dataInsightsAPI: POST /api/data-products/insights
            note left
            <color:#686868>[traceparent=00-abc-def-00]

            {
              "context": {
                "reportDate": "2025-11-10"
              }
            }
            end note
            dataInsightsAPI -[#F39C12]> redis: Get cache
            redis -[#F39C12]-> dataInsightsAPI: OK
            dataInsightsAPI -[#E74C3C]> bigQuery: Query /data
            note left
            {
              "configuration": {
                "query": {
                  "parameterMode": "named",
                  "query": "SELECT
            {{largeQuery}}
                  FROM `data.transactions` t;",
                  "queryParameters": [
            {{queryParams}}
                  ],
                  "useLegacySql": false
                }
              },
              "jobReference": {
                "jobId": "job_33daedff",
                "projectId": "data-prod"
              }
            }
            end note
            bigQuery -[#E74C3C]-> dataInsightsAPI: OK
            note right
            <color:#686868>[Date=Fri, 05 Jun 2026 15:23:43 GMT]

            {
              "status": {
                "state": "DONE"
              }
            }
            end note
            dataInsightsAPI -[#438DD5]-> caller: OK
            note right
            {
              "metrics": {},
              "charts": {}
            }
            end note

            hnote across <<stepDelimiter>> #black:<color:white>Then the response should be successful

            @enduml
            """;

        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", source)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            // a long note drawn in full: its facts need it cut across diagrams
            toggleDefaults: InFull(ClassicStart));

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Generates a report with a note large enough to span 3+ client-side fragments,
    /// plus additional notes after it. This exercises the noteIndexOffset continuation
    /// overcounting bug: when fragment 1 has a continuation, its note count inflates
    /// the offset for fragment 2, causing out-of-bounds access.
    /// </summary>
    public static string GenerateReportWithThreeFragmentContinuation(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();

        // A very large query that forces the note to span 3+ fragments
        var hugeQuery = string.Concat(Enumerable.Repeat(
            "        SAFE_DIVIDE((t.total_cards - t.total_cards_lag), t.total_cards_lag) AS metric_change,\n", 500));

        var source = $$"""
            @startuml
            !pragma teoz true
            skinparam wrapWidth 800
            autonumber 1

            actor "Caller" as caller
            entity "API" as api
            database "BigQuery" as bq

            caller -[#438DD5]> api: POST /api/data
            note left
            {
              "context": { "reportDate": "2025-11-10" }
            }
            end note
            api -[#E74C3C]> bq: Query /data
            note left
            {
              "configuration": {
                "query": {
                  "query": "SELECT
            {{hugeQuery}}
                  FROM `data.transactions` t;"
                }
              }
            }
            end note
            bq -[#E74C3C]-> api: OK
            note right
            {
              "status": { "state": "DONE" },
              "rows": [
                { "f": [{ "v": "42" }] }
              ]
            }
            end note
            api -[#438DD5]-> caller: OK
            note right
            {
              "metrics": { "total": 42 },
              "charts": { "count": 1 }
            }
            end note

            @enduml
            """;

        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", source)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            // a long note drawn in full: its facts need it cut across diagrams
            toggleDefaults: InFull(ClassicStart));

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// A diagram whose first note carries a JSON payload exactly as the .NET
    /// generation pipeline emits it (gray header line, wire-verbatim \n
    /// escapes — 3.0.62 removed the backslash doubling — and an int64 beyond
    /// 2^53) and whose second note is plain text — the gold vector for the
    /// JSON ⇄ YAML note format toggle. Includes a step delimiter so the steps
    /// filter can be toggled against it.
    /// </summary>
    private const string JsonYamlNotePlantUmlSource = """
        @startuml
        actor "Caller" as caller
        participant "OrderService" as svc

        hnote across <<stepDelimiter>> #black:<color:white>Given an order request
        caller -> svc : POST /api/orders
        note left
        <color:#686868>[content-type=application/json]</color>

        {
          "id": 9007199254740993,
          "query": "SELECT o.id,\n       o.total\nFROM orders o"
        }
        end note
        svc --> caller : 200 OK
        note left
        plain text response body
        not json at all
        end note
        @enduml
        """;

    /// <param name="teoz">Writes the source with the teoz pragma every sequence diagram Kronikol writes opens with, so
    /// the page draws it with the report's look (its notes as cards); the source as written has none.</param>
    public static string GenerateReportWithJsonYamlNotes(string tempDir, string outputDir, string fileName,
        NotePayloadFormat notePayloadFormat = NotePayloadFormat.Json, bool teoz = false)
    {
        var (features, _) = CreateTestData();
        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", teoz ? JsonYamlNotePlantUmlSource.Replace("@startuml\n", "@startuml\n!pragma teoz true\n") : JsonYamlNotePlantUmlSource)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart with { NotePayloadFormat = notePayloadFormat });

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// One diagram whose response note is a database result capped at
    /// <c>MaxResponseRows</c> — a complete JSON array with a
    /// <c>... (N more rows not shown)</c> footnote after it. Built through the
    /// REAL formatter (<see cref="Kronikol.PlantUml.PlantUmlCreator"/>) rather
    /// than hand-written PlantUML, so the fixture carries the exact bytes a
    /// capped ClickHouse/SQL response produces.
    /// </summary>
    public static string GenerateReportWithCappedRowsNote(string tempDir, string outputDir, string fileName,
        NotePayloadFormat notePayloadFormat = NotePayloadFormat.Json)
    {
        var (features, _) = CreateTestData();
        var traceId = Guid.NewGuid();
        var pairId = Guid.NewGuid();
        RequestResponseLog[] logs =
        [
            new("Capped rows", "capped", "SELECT", "SELECT location_id, unique_customers FROM insights",
                new Uri("clickhouse://insights/customer_insights"), [],
                "ClickHouse", "DataInsights", RequestResponseType.Request, traceId, pairId,
                TrackingIgnore: false, DependencyCategory: Kronikol.Constants.DependencyCategories.SQL),
            new("Capped rows", "capped", "SELECT",
                """[{"location_id":"216149122232148","unique_customers":53},"""
                + """{"location_id":"216149122232149","unique_customers":41}]"""
                + "\n... (90 more rows not shown)",
                new Uri("clickhouse://insights/customer_insights"), [],
                "ClickHouse", "DataInsights", RequestResponseType.Response, traceId, pairId,
                TrackingIgnore: false, DependencyCategory: Kronikol.Constants.DependencyCategories.SQL),
        ];

        var source = Kronikol.PlantUml.PlantUmlCreator
            .GetPlantUmlImageTagsPerTestId(logs).Single().PlantUmls.First().PlainText;

        var path = ReportGenerator.GenerateHtmlReport(
            [new DiagramAsCode("t1", "", source)], features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart with { NotePayloadFormat = notePayloadFormat });

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// A run report through the whole pipeline, at the default span granularity, whose one scenario consumes a Kafka
    /// message under <c>KafkaTracker.TrackConsume</c>'s scope, in the entries and spans the scope records
    /// (plans/KAFKA_INTERCEPTION_AND_TRACE_PLAN.md 4.5, T42): the consume's request at the scope's start and its response
    /// 150 ms later, both carrying the ids of an <c>orders process</c> span from a source named <c>Kronikol.Kafka</c>,
    /// a child of the producer's <c>orders publish</c> span, which ended 300 ms before the consume; the handler's
    /// <c>handle order</c> and <c>SELECT orders</c> descend from the scope's span. The test project does not reference
    /// the Kafka package, so the entries are written in its shape.
    /// </summary>
    public static (string Uri, string ReportsDir) GenerateRunReportWithKafkaConsumeScope(string tempDir, string outputDir, string fileName)
    {
        var reportsDir = Path.Combine(tempDir, "kafka-scope-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reportsDir);
        const string name = "Consume an order";
        var testId = "kafka-scope-" + Guid.NewGuid().ToString("N");
        var handlerName = "Kronikol.Tests.KafkaScope.E2E." + Guid.NewGuid().ToString("N");
        using var kafka = new System.Diagnostics.ActivitySource("Kronikol.Kafka");
        using var handler = new System.Diagnostics.ActivitySource(handlerName);
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = s => s == kafka || s == handler,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        var spans = new List<System.Diagnostics.Activity>();
        var trace = System.Diagnostics.ActivityTraceId.CreateRandom();
        var at = DateTimeOffset.UtcNow.AddSeconds(-30);

        System.Diagnostics.Activity Span(System.Diagnostics.ActivitySource source, string spanName, System.Diagnostics.ActivitySpanId parent,
            DateTimeOffset start, int ms, System.Diagnostics.ActivityKind kind = System.Diagnostics.ActivityKind.Internal)
        {
            System.Diagnostics.Activity.Current = null;
            var span = source.StartActivity(spanName, kind,
                new System.Diagnostics.ActivityContext(trace, parent, System.Diagnostics.ActivityTraceFlags.Recorded))!;
            span.SetStartTime(start.UtcDateTime);
            span.SetEndTime(start.UtcDateTime.AddMilliseconds(ms));
            spans.Add(span);
            return span;
        }

        lock (WholePipeline)
        {
            DefaultDiagramsFetcher.Reset();
            var publish = Span(handler, "orders publish", System.Diagnostics.ActivitySpanId.CreateRandom(), at.AddMilliseconds(-300), 20,
                System.Diagnostics.ActivityKind.Producer);
            var process = Span(kafka, "orders process", publish.SpanId, at, 150, System.Diagnostics.ActivityKind.Consumer);
            var handle = Span(handler, "handle order", process.SpanId, at.AddMilliseconds(5), 120);
            Span(handler, "SELECT orders", handle.SpanId, at.AddMilliseconds(20), 30);

            var id = Guid.NewGuid();
            var kronikolTrace = Guid.NewGuid();
            RequestResponseLogger.Log(new RequestResponseLog(name, testId, "Consume ← orders", """{"Status":"Placed"}""",
                new Uri("kafka:///orders"), [("kafka-key", "order-1")], "Orders", "Kafka", RequestResponseType.Request, kronikolTrace, id,
                TrackingIgnore: false, MetaType: RequestResponseMetaType.Event, DependencyCategory: Kronikol.Constants.DependencyCategories.MessageQueue)
                { Timestamp = at, ActivityTraceId = trace.ToString(), ActivitySpanId = process.SpanId.ToString() });
            RequestResponseLogger.Log(new RequestResponseLog(name, testId, "Consume ← orders", null,
                new Uri("kafka:///orders"), [], "Orders", "Kafka", RequestResponseType.Response, kronikolTrace, id,
                TrackingIgnore: false, MetaType: RequestResponseMetaType.Event, DependencyCategory: Kronikol.Constants.DependencyCategories.MessageQueue)
                { Timestamp = at.AddMilliseconds(150), ActivityTraceId = trace.ToString(), ActivitySpanId = process.SpanId.ToString() });
            foreach (var span in spans)
                Kronikol.InternalFlow.InternalFlowSpanStore.Add(span);

            ReportGenerator.CreateStandardReportsWithDiagrams(
                [new Feature { DisplayName = name, Scenarios = [new Scenario { Id = testId, DisplayName = name, Result = ExecutionResult.Passed }] }],
                at.UtcDateTime.AddSeconds(-1), DateTime.UtcNow,
                new ReportConfigurationOptions
                {
                    ReportsFolderPath = reportsDir,
                    PlantUmlRendering = PlantUmlRendering.BrowserJs,
                    InternalFlowTracking = true,
                    GenerateComponentDiagram = false,
                    GenerateSpecificationsReport = false,
                    GenerateSpecificationsData = false,
                });
            DefaultDiagramsFetcher.Reset();
        }
        foreach (var span in spans) span.Dispose();

        var html = Path.Combine(reportsDir, "TestRunReport.html");
        File.Copy(html, Path.Combine(outputDir, fileName), true);
        return (new Uri(html).AbsoluteUri, reportsDir);
    }

    /// <summary>
    /// One diagram whose request note is a Kafka produce, built through the real formatter: the message's value, a JSON
    /// object, is the body, its key the entry's <c>kafka-key</c> header, and its own <c>source</c> header follows
    /// (plans/KAFKA_INTERCEPTION_AND_TRACE_PLAN.md 4.4, #167).
    /// </summary>
    public static string GenerateReportWithKafkaNote(string tempDir, string outputDir, string fileName,
        bool headersShown, NotePayloadFormat notePayloadFormat)
    {
        var (features, _) = CreateTestData();
        var traceId = Guid.NewGuid();
        var pairId = Guid.NewGuid();
        RequestResponseLog[] logs =
        [
            new("Kafka produce", "kafka", "Produce → orders", """{"Status":"Placed","Lines":[{"Sku":"A1","Qty":2}]}""",
                new Uri("kafka:///orders"), [("kafka-key", "order-1"), ("source", "checkout")],
                "Kafka", "Caller", RequestResponseType.Request, traceId, pairId,
                TrackingIgnore: false, MetaType: RequestResponseMetaType.Event,
                DependencyCategory: Kronikol.Constants.DependencyCategories.MessageQueue),
            new("Kafka produce", "kafka", "Produce → orders", null,
                new Uri("kafka:///orders"), [],
                "Kafka", "Caller", RequestResponseType.Response, traceId, pairId,
                TrackingIgnore: false, MetaType: RequestResponseMetaType.Event,
                DependencyCategory: Kronikol.Constants.DependencyCategories.MessageQueue),
        ];

        var source = Kronikol.PlantUml.PlantUmlCreator
            .GetPlantUmlImageTagsPerTestId(logs).Single().PlantUmls.First().PlainText;

        var path = ReportGenerator.GenerateHtmlReport(
            [new DiagramAsCode("t1", "", source)], features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            // the note is longer than 5.0.0's 10-line truncation, and its facts read it whole
            toggleDefaults: ResolvedToggleDefaults.BuiltIn with
            {
                HeadersShown = headersShown, NotePayloadFormat = notePayloadFormat, TruncateLines = TruncateLineCount.Lines40
            });

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// One diagram whose response note is JSON holding two runs of 150 emoji with no space in them, one starting on an
    /// even and one on an odd code unit, built through the real formatter. Its writer escapes each emoji as
    /// <c>\uXXXX\uXXXX</c>; the YAML view decodes them, so it is the view that draws, and breaks, a run of them.
    /// </summary>
    public static string GenerateReportWithEmojiRunNote(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var traceId = Guid.NewGuid();
        var pairId = Guid.NewGuid();
        var emoji = string.Concat(Enumerable.Repeat("\U0001F600", 150));
        RequestResponseLog[] logs =
        [
            new("Emoji run", "emoji", HttpMethod.Get, null, new Uri("http://orders.internal/orders/1"), [],
                "OrderService", "WebApp", RequestResponseType.Request, traceId, pairId, TrackingIgnore: false),
            new("Emoji run", "emoji", HttpMethod.Get, "{\"even\":\"" + emoji + "\",\"odd\":\"x" + emoji + "\"}",
                new Uri("http://orders.internal/orders/1"), [], "OrderService", "WebApp", RequestResponseType.Response,
                traceId, pairId, TrackingIgnore: false),
        ];

        var source = Kronikol.PlantUml.PlantUmlCreator
            .GetPlantUmlImageTagsPerTestId(logs).Single().PlantUmls.First().PlainText;

        var path = ReportGenerator.GenerateHtmlReport(
            [new DiagramAsCode("t1", "", source)], features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart with { NotePayloadFormat = NotePayloadFormat.Yaml });

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// One diagram whose request note is a multi-line ClickHouse query — the shape that used to be
    /// sliced every 80 characters mid-identifier by the form-url-encoded formatter. Built through
    /// the REAL formatter, so the fixture carries the exact bytes a tracked SQL call produces.
    /// </summary>
    public static string GenerateReportWithMultiLineSqlNote(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var traceId = Guid.NewGuid();
        var pairId = Guid.NewGuid();
        RequestResponseLog[] logs =
        [
            new("Multi-line SQL", "sql", "SELECT", MultiLineClickHouseQuery,
                new Uri("clickhouse://insights/location_performance_weekly"), [],
                "ClickHouse", "DataInsights", RequestResponseType.Request, traceId, pairId,
                TrackingIgnore: false, DependencyCategory: Kronikol.Constants.DependencyCategories.SQL),
            new("Multi-line SQL", "sql", "SELECT", """[{"report_date":"2026-09-07"}]""",
                new Uri("clickhouse://insights/location_performance_weekly"), [],
                "ClickHouse", "DataInsights", RequestResponseType.Response, traceId, pairId,
                TrackingIgnore: false, DependencyCategory: Kronikol.Constants.DependencyCategories.SQL),
        ];

        var source = Kronikol.PlantUml.PlantUmlCreator
            .GetPlantUmlImageTagsPerTestId(logs).Single().PlantUmls.First().PlainText;

        var path = ReportGenerator.GenerateHtmlReport(
            [new DiagramAsCode("t1", "", source)], features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            // the note is longer than 5.0.0's 10-line truncation, and its facts read it whole
            toggleDefaults: ResolvedToggleDefaults.BuiltIn with { TruncateLines = TruncateLineCount.Lines40 });

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Real-shaped analytics SQL: indented, with lines well over 80 characters, a bitwise
    /// <c>&amp;</c> (which the form-encoded divider used to swallow) and identifiers long enough
    /// that a blind chunk lands inside one.
    /// </summary>
    internal const string MultiLineClickHouseQuery = """
                                                     WITH base_with_comp AS (
                                                             SELECT
                                                               t.*,
                                                               CASE
                                                                 WHEN {comparisonPeriodOnPeriod:String} = 'WoW' THEN subtractDays(t.transaction_period, 7)
                                                                 WHEN {comparisonPeriodOnPeriod:String} = 'MoM' THEN subtractMonths(t.transaction_period, 1)
                                                               END AS comparison_date
                                                             FROM `sme`.`location_performance_weekly` t
                                                             WHERE t.location_id = {LocationId:String}
                                                               AND bitAnd(t.flags, 4) & 4 = 4
                                                           )
                                                           SELECT t.transaction_period AS report_date
                                                           FROM base_with_comp t
                                                           ORDER BY report_date
                                                     """;

    /// <summary>
    /// Two adjacent scenarios, each with one diagram holding a distinguishable
    /// YAML-eligible JSON note (alphaField / betaField) — for the bulk-format
    /// dropdown tests that need scenario isolation and report-wide sync.
    /// </summary>
    public static string GenerateReportWithJsonNotesInTwoScenarios(string tempDir, string outputDir, string fileName)
    {
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Format Feature",
                Scenarios =
                [
                    new Scenario
                    {
                        Id = "f1", DisplayName = "Alpha scenario", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "alpha precondition", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "alpha result", Status = ExecutionResult.Passed }
                        ]
                    },
                    new Scenario
                    {
                        Id = "f2", DisplayName = "Beta scenario", IsHappyPath = true,
                        Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
                        Steps =
                        [
                            new ScenarioStep { Keyword = "Given", Text = "beta precondition", Status = ExecutionResult.Passed },
                            new ScenarioStep { Keyword = "Then", Text = "beta result", Status = ExecutionResult.Passed }
                        ]
                    }
                ]
            }
        };

        var diagrams = new[]
        {
            new DiagramAsCode("f1", "", JsonNotePlantUmlSource("alphaField")),
            new DiagramAsCode("f2", "", JsonNotePlantUmlSource("betaField"))
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    private static string JsonNotePlantUmlSource(string fieldName) => $$"""
        @startuml
        actor "Caller" as caller
        participant "OrderService" as svc

        caller -> svc : POST /api/orders
        note left
        <color:#686868>[content-type=application/json]</color>

        {
          "{{fieldName}}": "SELECT o.id,\nFROM orders o"
        }
        end note
        svc --> caller : 200 OK
        @enduml
        """;

    /// <summary>
    /// A YAML-eligible JSON note whose YAML view produces creole escapes in
    /// the render splice (the URL's <c>//</c> becomes <c>~/~/</c>) AND unfolds
    /// past the 40-line truncation limit (45-column SQL) — the bug-exposing
    /// fixture for the copy-text paths on YAML notes. The shipped gold vector
    /// produces zero escapes, which is why the leak went unnoticed.
    /// </summary>
    /// <summary>
    /// The token a reader most wants out of a report and least wants broken: a JWT long enough that
    /// <see cref="PlantUmlCreator.WrapUnbreakableRuns"/> cuts it. The note body is built by the REAL
    /// wrapper, so the join markers in the fixture are the ones the generator writes.
    /// </summary>
    public const string CopyFidelityJwt = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9."
        + "eyJzdWIiOiIxMjM0NTY3ODkwIiwibmFtZSI6IkFkYSBMb3ZlbGFjZSIsImlhdCI6MTUxNjIzOTAyMiwicm9sZXMiOlsiYWRtaW4iXX0"
        + ".SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c";

    public static string GenerateReportWithWrappedTokenNote(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();

        var body = PlantUmlCreator.WrapUnbreakableRuns(
            "{\n  \"access_token\": \"" + CopyFidelityJwt + "\",\n  \"expires_in\": 3600\n}");

        var source = "@startuml\n"
            + "actor \"Caller\" as caller\n"
            + "participant \"AuthService\" as svc\n\n"
            + "caller -> svc : POST /api/token\n"
            + "note left\n"
            + "<color:#686868>[content-type=application/json]\n\n"
            + body + "\n"
            + "end note\n"
            + "svc --> caller : 200 OK\n"
            + "@enduml";

        var diagrams = new[] { new DiagramAsCode("t1", "", source) };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return "file://" + path.Replace("\\", "/");
    }

    /// <summary>The captured body of <see cref="GenerateReportWithLoaderMarkupPayloads"/>'s first scenario.</summary>
    public const string LoaderMarkupErrorBody = """{"error":"expected Vec<&str>, found String"}""";

    /// <summary>
    /// Captured text quoting the engine's loader markup (DIAGRAM_COLOURS_PLAN S4), every diagram built by
    /// the REAL emitter: t1, the first scenario and so the first diagram the page renders, is a 400
    /// whose body quotes Rust's <c>Vec&lt;&amp;str&gt;</c> (OpenIconic syntax); t2 posts a body carrying
    /// <c>&lt;:rocket:&gt;</c> (emoji syntax) and opens with a LightBDD table-parameter step bar
    /// (<c>&lt;$inputs&gt;</c>, the sprite syntax); t3 is a plain call.
    /// </summary>
    public static string GenerateReportWithLoaderMarkupPayloads(string tempDir, string outputDir, string fileName,
        NotePayloadFormat notePayloadFormat = NotePayloadFormat.Json)
    {
        var (features, _) = CreateTestData();

        static string Pair(string testId, string method, string path, string? requestBody, System.Net.HttpStatusCode status, string? responseBody)
        {
            var traceId = Guid.NewGuid();
            var pairId = Guid.NewGuid();
            (string, string?)[] json = [("Content-Type", "application/json")];
            RequestResponseLog[] logs =
            [
                new(testId, testId, method, requestBody, new Uri("http://localhost/api" + path), requestBody is null ? [] : json,
                    "ParserService", "Caller", RequestResponseType.Request, traceId, pairId, TrackingIgnore: false),
                new(testId, testId, method, responseBody, new Uri("http://localhost/api" + path), responseBody is null ? [] : json,
                    "ParserService", "Caller", RequestResponseType.Response, traceId, pairId, TrackingIgnore: false, StatusCode: status),
            ];
            return PlantUmlCreator.GetPlantUmlImageTagsPerTestId(logs).Single().PlantUmls.First().PlainText;
        }

        var t2 = Pair("t2", "POST", "/launch", """{"launch":"<:rocket:>"}""", System.Net.HttpStatusCode.OK, """{"ok":true}""");
        var lightBddBar = Kronikol.Ingestion.InteractionRecord.StepDelimiterPlantUml(
            "Given", "I have data [inputs: \"<$inputs>\"]", table: [["name"], ["Vec"]]);
        t2 = t2.Replace("@enduml", Kronikol.PlantUml.StepBarPlantUml.BodyStyle + "\n@enduml");
        t2 = System.Text.RegularExpressions.Regex.Replace(t2, @"\n(caller -)", "\n" + lightBddBar.Replace("$", "$$") + "\n$1", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5));

        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", Pair("t1", "POST", "/parse", """{"input":"Vec"}""", System.Net.HttpStatusCode.BadRequest, LoaderMarkupErrorBody)),
            new DiagramAsCode("t2", "", t2),
            new DiagramAsCode("t3", "", Pair("t3", "GET", "/orders", null, System.Net.HttpStatusCode.OK, """{"orders":[]}""")),
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            notePayloadFormat: notePayloadFormat);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// A captured body holding, one per line, everything PlantUML's preprocessor or creole would act on
    /// (3.30.1): a comment, a block comment, directives, builtin calls, the note terminator, the diagram
    /// markers, an embedded-diagram opener, literal tildes, a heading, a table, a separator, guillemets, a
    /// character reference and a trailing backslash.
    /// </summary>
    public static readonly string[] CapturedTextHazardLines =
    [
        "'a', 'b'",
        "/' not a comment",
        "!define FOO BAR",
        "FOO stays",
        "%date() stays",
        "@enduml",
        "@startuml",
        "end note",
        "{{",
        "~/.bashrc and \"~\" and ~~wave~~",
        "= not a heading",
        "| not | a table |",
        "..not a separator..",
        "a << b >> c",
        "&#39; stays",
        "trailing backslash \\",
        "next line",
    ];

    /// <summary>A JSON body whose strings hold the same hazards, for the YAML view: one multi-line, the rest inline.</summary>
    public const string CapturedTextHazardJson =
        """{"script":"SELECT\n  'a',\n!important\n%upper(x)\nend note\n= heading","path":"~/.bashrc","entity":"&#39;","shift":"a << b >> c"}""";

    /// <summary>
    /// Captured text PlantUML would act on, every diagram built by the REAL emitter (3.30.1): t1 a GET whose
    /// text/plain 400 carries <see cref="CapturedTextHazardLines"/> (its only note), t2 a POST whose JSON bodies
    /// carry <see cref="CapturedTextHazardJson"/>, t3 a plain call.
    /// </summary>
    public static string GenerateReportWithCapturedTextHazards(string tempDir, string outputDir, string fileName,
        NotePayloadFormat notePayloadFormat = NotePayloadFormat.Json)
    {
        var (features, _) = CreateTestData();

        static string Pair(string testId, string method, string path, string? requestBody, string contentType, System.Net.HttpStatusCode status, string? responseBody)
        {
            var traceId = Guid.NewGuid();
            var pairId = Guid.NewGuid();
            (string, string?)[] headers = [("Content-Type", contentType)];
            RequestResponseLog[] logs =
            [
                new(testId, testId, method, requestBody, new Uri("http://localhost/api" + path), requestBody is null ? [] : headers,
                    "ParserService", "Caller", RequestResponseType.Request, traceId, pairId, TrackingIgnore: false),
                new(testId, testId, method, responseBody, new Uri("http://localhost/api" + path), responseBody is null ? [] : headers,
                    "ParserService", "Caller", RequestResponseType.Response, traceId, pairId, TrackingIgnore: false, StatusCode: status),
            ];
            return PlantUmlCreator.GetPlantUmlImageTagsPerTestId(logs).Single().PlantUmls.First().PlainText;
        }

        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", Pair("t1", "GET", "/hazards", null, "text/plain", System.Net.HttpStatusCode.BadRequest, string.Join("\n", CapturedTextHazardLines))),
            new DiagramAsCode("t2", "", Pair("t2", "POST", "/scripts", CapturedTextHazardJson, "application/json", System.Net.HttpStatusCode.OK, CapturedTextHazardJson)),
            new DiagramAsCode("t3", "", Pair("t3", "GET", "/orders", null, "application/json", System.Net.HttpStatusCode.OK, """{"orders":[]}""")),
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            notePayloadFormat: notePayloadFormat,
            // the notes are longer than 5.0.0's 10-line truncation, and the facts read every line
            toggleDefaults: ResolvedToggleDefaults.BuiltIn with { TruncateLines = TruncateLineCount.Lines40, NotePayloadFormat = notePayloadFormat });

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// A note too long for one diagram, split by the browser (3.30.1): a JSON array whose objects each quote a
    /// PlantUML source, so every part after the first carries <c>@startuml</c> and <c>@enduml</c> inside its
    /// lines. The splitter asked whether a part already had its header by searching the part for the text.
    /// </summary>
    public static string GenerateReportWithPlantUmlQuotingLongNote(string tempDir, string outputDir, string fileName,
        NotePayloadFormat notePayloadFormat = NotePayloadFormat.Json)
    {
        var (features, _) = CreateTestData();
        var body = "[" + string.Join(",", Enumerable.Range(0, 320).Select(i =>
            $$"""{"id":{{i}},"source":"@startuml\nAlice -> Bob: step {{i}}\n@enduml"}""")) + "]";
        var traceId = Guid.NewGuid();
        var pairId = Guid.NewGuid();
        (string, string?)[] json = [("Content-Type", "application/json")];
        RequestResponseLog[] logs =
        [
            new("t1", "t1", "GET", null, new Uri("http://localhost/api/diagrams"), [], "DiagramService", "Caller",
                RequestResponseType.Request, traceId, pairId, TrackingIgnore: false),
            new("t1", "t1", "GET", body, new Uri("http://localhost/api/diagrams"), json, "DiagramService", "Caller",
                RequestResponseType.Response, traceId, pairId, TrackingIgnore: false, StatusCode: System.Net.HttpStatusCode.OK),
        ];
        var plantUml = PlantUmlCreator.GetPlantUmlImageTagsPerTestId(logs, clientSideSplitting: true).Single().PlantUmls.First().PlainText;
        // A long note starts truncated to 40 lines, which the splitter never sees whole: start it expanded.
        var options = new ReportConfigurationOptions();
        options.TestRunReportToggleDefaults.Details = ReportDetailsState.Expanded;
        // Headers shown, as in 3.x; the note format is the fact's to choose (JSON unless it says).
        options.TestRunReportToggleDefaults.HeadersShown = true;
        options.NotePayloadFormat = notePayloadFormat;
        // drawn in full, as the splitter needs it (5.4.0 caps an expanded payload at 40 lines)
        options.PayloadScrollLines = 0;

        var path = ReportGenerator.GenerateHtmlReport(
            [new DiagramAsCode("t1", "", plantUml)], features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ReportToggleDefaultsResolver.Resolve(options, specifications: false));

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// Header lines on both note fills, every diagram built by the REAL emitter (DIAGRAM_COLOURS_PLAN S1):
    /// a DELETE whose path is long enough to be cut from its label, so its note carries the headers and the
    /// <c>[Full path]</c> block; a response with headers; and an event, whose note has the event fill.
    /// </summary>
    public static string GenerateReportWithHeaderInkNotes(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();

        RequestResponseLog Log(RequestResponseType type, string method, string uri, (string, string?)[] headers, string? body,
            RequestResponseMetaType metaType = RequestResponseMetaType.Default, System.Net.HttpStatusCode? status = null) =>
            new("t1", "t1", method, body, new Uri(uri), headers, "OrderService", "Caller", type, Guid.NewGuid(), Guid.NewGuid(),
                TrackingIgnore: false, StatusCode: status, MetaType: metaType);

        var longPath = "http://localhost/api/orders/" + new string('k', 5000);
        var source = PlantUmlCreator.GetPlantUmlImageTagsPerTestId(
            [
                Log(RequestResponseType.Request, "DELETE", longPath, [("Authorization", "Bearer token123")], null),
                Log(RequestResponseType.Response, "DELETE", longPath, [("Content-Type", "application/json")], """{"deleted":true}""",
                    status: System.Net.HttpStatusCode.OK),
                Log(RequestResponseType.Request, "PUBLISH", "http://localhost/events/order-deleted", [("X-Event-Type", "OrderDeleted")],
                    """{"id":"k1"}""", RequestResponseMetaType.Event),
            ]).Single().PlantUmls.First().PlainText;

        var path = ReportGenerator.GenerateHtmlReport(
            [new DiagramAsCode("t1", "", source)], features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>Held by every fixture that runs the whole pipeline, which memoises its diagrams process-wide.</summary>
    internal static readonly object WholePipeline = new();

    /// <summary>
    /// #162 through the whole pipeline (<see cref="ReportGenerator.CreateStandardReportsWithDiagrams"/>) with the default
    /// options: one scenario whose service writes to 66 ClickHouse tables, so the run report's component panel and
    /// ComponentDiagram.html each hold one edge listing 66 operations, a label 4.14.4 wrote at 1,944 characters. The
    /// component diagram is held to the scenario's two participants by a ParticipantFilter, since the process's call
    /// log holds every fixture's calls: the two are named after <paramref name="fileName"/>, so no other call joins the
    /// edge. Returns the run report's address, ComponentDiagram.html's, and the two names.
    /// </summary>
    public static (string Report, string ComponentDiagram, string Caller, string Service) GenerateRunReportWithLongComponentEdge(
        string tempDir, string outputDir, string fileName)
    {
        var reportsDir = Path.Combine(tempDir, "long-edge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reportsDir);
        var testId = "long-edge-" + Guid.NewGuid().ToString("N");
        // One word each: the component diagram's wrapWidth breaks a name at its spaces.
        var caller = "Archiver" + fileName;
        var service = "Warehouse" + fileName;
        var at = DateTimeOffset.UtcNow.AddSeconds(-30);

        lock (WholePipeline)
        {
            DefaultDiagramsFetcher.Reset();
            for (var i = 1; i <= 66; i++)
            {
                var id = Guid.NewGuid();
                var statement = $"INSERT INTO orders_archive_{i:000}";
                var uri = new Uri("clickhouse://warehouse/default");
                RequestResponseLogger.Log(new RequestResponseLog("Archive orders", testId, statement, statement + " VALUES (1)", uri, [],
                    service, caller, RequestResponseType.Request, Guid.NewGuid(), id, false, null, RequestResponseMetaType.Default, "ClickHouse")
                    { Timestamp = at.AddMilliseconds(i * 10) });
                RequestResponseLogger.Log(new RequestResponseLog("Archive orders", testId, statement, "1 row", uri, [],
                    service, caller, RequestResponseType.Response, Guid.NewGuid(), id, false, "OK", RequestResponseMetaType.Default, "ClickHouse")
                    { Timestamp = at.AddMilliseconds(i * 10 + 5) });
            }

            ReportGenerator.CreateStandardReportsWithDiagrams(
                [new Feature { DisplayName = "Archive", Scenarios = [new Scenario { Id = testId, DisplayName = "Archive orders", Result = ExecutionResult.Passed }] }],
                at.UtcDateTime.AddSeconds(-1), DateTime.UtcNow,
                new ReportConfigurationOptions
                {
                    ReportsFolderPath = reportsDir,
                    ComponentDiagramOptions = new Kronikol.ComponentDiagram.ComponentDiagramOptions { ParticipantFilter = name => name == caller || name == service },
                    GenerateSpecificationsReport = false,
                    GenerateSpecificationsData = false,
                });
            DefaultDiagramsFetcher.Reset();
        }

        var report = Path.Combine(reportsDir, "TestRunReport.html");
        var component = Path.Combine(reportsDir, "ComponentDiagram.html");
        File.Copy(report, Path.Combine(outputDir, fileName + ".html"), true);
        File.Copy(component, Path.Combine(outputDir, fileName + ".ComponentDiagram.html"), true);
        return (new Uri(report).AbsoluteUri, new Uri(component).AbsoluteUri, caller, service);
    }

    /// <summary>
    /// One process of the run <paramref name="runId"/>, written into <paramref name="reportsDir"/> as a mergeable report by the whole pipeline: each scenario
    /// makes one call, to <c>/&lt;its name&gt;</c>, with spans of its own beneath it. A second process in the same folder is a retry of the first (#231).
    /// </summary>
    public static void GenerateProcessWithAFlowEach(string reportsDir, string runId, DateTimeOffset at, params (string Name, ExecutionResult Result)[] scenarios)
    {
        var sourceName = "Kronikol.Tests.FlowEach.E2E." + Guid.NewGuid().ToString("N");
        using var source = new System.Diagnostics.ActivitySource(sourceName);
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = s => s.Name == sourceName,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) => System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        var spans = new List<System.Diagnostics.Activity>();

        lock (WholePipeline)
        {
            DefaultDiagramsFetcher.Reset();
            // What this process remembers of the folder is another process's.
            RunRotation.ForgetForTests(reportsDir);
            var ran = scenarios.Select((scenario, n) =>
            {
                var (testId, id, start) = ("flow-each-" + Guid.NewGuid().ToString("N"), Guid.NewGuid(), at.AddMilliseconds(n * 200));
                var trace = System.Diagnostics.ActivityTraceId.CreateRandom();
                RequestResponseLog Side(RequestResponseType type, string? content, DateTimeOffset when, System.Net.HttpStatusCode? status) =>
                    new(scenario.Name, testId, HttpMethod.Get, content, new Uri("http://orders/" + scenario.Name), [], "Orders", "Caller", type, Guid.NewGuid(), id, false, status)
                        { Timestamp = when, ActivityTraceId = trace.ToString() };
                RequestResponseLogger.Log(Side(RequestResponseType.Request, null, start, null));
                RequestResponseLogger.Log(Side(RequestResponseType.Response, "{}", start.AddMilliseconds(100), System.Net.HttpStatusCode.OK));
                foreach (var (name, after, ms) in new[] { ("GET /" + scenario.Name, 1, 60), ("SELECT " + scenario.Name, 10, 20) })
                {
                    System.Diagnostics.Activity.Current = null;
                    var span = source.StartActivity(name, System.Diagnostics.ActivityKind.Internal,
                        new System.Diagnostics.ActivityContext(trace, System.Diagnostics.ActivitySpanId.CreateRandom(), System.Diagnostics.ActivityTraceFlags.Recorded))!;
                    span.SetStartTime(start.UtcDateTime.AddMilliseconds(after));
                    span.SetEndTime(start.UtcDateTime.AddMilliseconds(after + ms));
                    spans.Add(span);
                }
                return new Scenario { Id = testId, DisplayName = scenario.Name, Result = scenario.Result, ErrorMessage = scenario.Result == ExecutionResult.Failed ? "boom" : null };
            }).ToArray();
            foreach (var span in spans)
                Kronikol.InternalFlow.InternalFlowSpanStore.Add(span);

            ReportGenerator.CreateStandardReportsWithDiagrams([new Feature { DisplayName = "Flows", Scenarios = ran }], at.UtcDateTime.AddSeconds(-1), at.UtcDateTime.AddSeconds(5),
                new ReportConfigurationOptions
                {
                    ReportsFolderPath = reportsDir, HistoryRunId = runId, GenerateMergeableData = true, CapitaliseTitles = false, PlantUmlRendering = PlantUmlRendering.BrowserJs,
                    InternalFlowTracking = true, InternalFlowSpanGranularity = InternalFlowSpanGranularity.Full,
                    GenerateComponentDiagram = false, GenerateSpecificationsReport = false, GenerateSpecificationsData = false
                });
            DefaultDiagramsFetcher.Reset();
        }
        foreach (var span in spans) span.Dispose();
    }

    /// <summary>
    /// A run report written by the whole pipeline (<see cref="ReportGenerator.CreateStandardReportsWithDiagrams"/>) with
    /// internal-flow tracking on and its defaults (HideLink, ShowLinkOnHover): one scenario whose calls to
    /// <c>/with-flow-N</c> have spans of their own trace, so they get a segment, and whose calls to <c>/without-flow-N</c>
    /// have none, so they do not. Logged under an id no other test uses; the spans go to the process's span store.
    /// <paramref name="name"/> names the feature and the scenario; <paramref name="mergeableData"/> also writes the mergeable
    /// data file, <c>TestRunReport.json</c>, beside the report. <paramref name="paths"/>, when given, are the paths the calls
    /// with spans make in place of <c>/with-flow-N</c>, so that arrows can share a label; each call's query span is still
    /// <c>SELECT orders N</c>. <paramref name="browserFragmentMaxHeight"/>, when given, is the height past which the page
    /// draws the diagram in fragments.
    /// </summary>
    public static (string Uri, string ReportsDir) GenerateRunReportWithFlowArrows(string tempDir, string outputDir, string fileName,
        int withFlow, int withoutFlow, string name = "Flow arrows", bool mergeableData = false, string[]? paths = null,
        int? browserFragmentMaxHeight = null, bool twoSources = false)
    {
        var reportsDir = Path.Combine(tempDir, "flow-arrows-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reportsDir);
        var testId = "flow-arrows-" + Guid.NewGuid().ToString("N");
        var sourceName = "Kronikol.Tests.FlowArrows.E2E." + Guid.NewGuid().ToString("N");
        using var source = new System.Diagnostics.ActivitySource(sourceName);
        // twoSources: the database span comes from a source of its own, so a flow draws two swimlanes and the line
        // between them
        using var database = new System.Diagnostics.ActivitySource(sourceName + ".Db");
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = s => s.Name == sourceName || s.Name == database.Name,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        var spans = new List<System.Diagnostics.Activity>();
        var at = DateTimeOffset.UtcNow.AddSeconds(-30);

        void Span(string name, System.Diagnostics.ActivityTraceId trace, DateTimeOffset start, int ms,
            System.Diagnostics.ActivitySource? from = null)
        {
            System.Diagnostics.Activity.Current = null;
            var span = (from ?? source).StartActivity(name, System.Diagnostics.ActivityKind.Internal,
                new System.Diagnostics.ActivityContext(trace, System.Diagnostics.ActivitySpanId.CreateRandom(), System.Diagnostics.ActivityTraceFlags.Recorded))!;
            span.SetStartTime(start.UtcDateTime);
            span.SetEndTime(start.UtcDateTime.AddMilliseconds(ms));
            spans.Add(span);
        }

        lock (WholePipeline)
        {
            DefaultDiagramsFetcher.Reset();
            for (var i = 0; i < withFlow + withoutFlow; i++)
            {
                var flow = i < withFlow;
                var path = flow ? paths?[i] ?? $"/with-flow-{i}" : $"/without-flow-{i - withFlow}";
                var id = Guid.NewGuid();
                var trace = System.Diagnostics.ActivityTraceId.CreateRandom();
                var start = at.AddMilliseconds(i * 200);
                RequestResponseLogger.Log(new RequestResponseLog(name, testId, HttpMethod.Get, null, new Uri("http://orders" + path), [],
                    "Orders", "Caller", RequestResponseType.Request, Guid.NewGuid(), id, false) { Timestamp = start, ActivityTraceId = trace.ToString() });
                RequestResponseLogger.Log(new RequestResponseLog(name, testId, HttpMethod.Get, "{}", new Uri("http://orders" + path), [],
                    "Orders", "Caller", RequestResponseType.Response, Guid.NewGuid(), id, false, System.Net.HttpStatusCode.OK)
                    { Timestamp = start.AddMilliseconds(100), ActivityTraceId = trace.ToString() });
                if (flow)
                {
                    Span("GET " + path, trace, start.AddMilliseconds(1), 60);
                    Span("SELECT orders " + i, trace, start.AddMilliseconds(10), 20, twoSources ? database : null);
                }
            }
            foreach (var span in spans)
                Kronikol.InternalFlow.InternalFlowSpanStore.Add(span);

            ReportGenerator.CreateStandardReportsWithDiagrams(
                [new Feature { DisplayName = name, Scenarios = [new Scenario { Id = testId, DisplayName = name, Result = ExecutionResult.Passed }] }],
                at.UtcDateTime.AddSeconds(-1), DateTime.UtcNow,
                new ReportConfigurationOptions
                {
                    ReportsFolderPath = reportsDir,
                    PlantUmlRendering = PlantUmlRendering.BrowserJs,
                    InternalFlowTracking = true,
                    InternalFlowSpanGranularity = InternalFlowSpanGranularity.Full,
                    GenerateComponentDiagram = false,
                    GenerateSpecificationsReport = false,
                    GenerateSpecificationsData = false,
                    GenerateMergeableData = mergeableData,
                    BrowserFragmentMaxHeight = browserFragmentMaxHeight ?? new ReportConfigurationOptions().BrowserFragmentMaxHeight,
                });
            DefaultDiagramsFetcher.Reset();
        }
        foreach (var span in spans) span.Dispose();

        var html = Path.Combine(reportsDir, "TestRunReport.html");
        File.Copy(html, Path.Combine(outputDir, fileName), true);
        return (new Uri(html).AbsoluteUri, reportsDir);
    }

    /// <summary>
    /// A run report written by the whole pipeline with internal-flow tracking on and its defaults, in the shape of
    /// BreakfastProvider's health check: the test calls <c>GET /health</c> on the API, and the API calls
    /// <c>GET /health</c> on three services at once under its request span, every arrow reading "GET: /health". Each of
    /// the API's calls is logged under the API's request span and its response names the span its transport started for
    /// it, as TestTrackingMessageHandler logs a call over a socket; under that span are the service's own
    /// spans, <c>service-N GET /health</c>.
    /// </summary>
    public static string GenerateRunReportWithHealthCheck(string tempDir, string outputDir, string fileName)
    {
        var reportsDir = Path.Combine(tempDir, "health-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reportsDir);
        var testId = "health-check-" + Guid.NewGuid().ToString("N");
        var sourceName = "Kronikol.Tests.HealthCheck.E2E." + Guid.NewGuid().ToString("N");
        using var source = new System.Diagnostics.ActivitySource(sourceName);
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = s => s.Name == sourceName,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        var spans = new List<System.Diagnostics.Activity>();
        var at = DateTimeOffset.UtcNow.AddSeconds(-30);
        var trace = System.Diagnostics.ActivityTraceId.CreateRandom();

        System.Diagnostics.Activity Span(string name, System.Diagnostics.ActivitySpanId parent, int startMs, int ms)
        {
            System.Diagnostics.Activity.Current = null;
            var span = source.StartActivity(name, System.Diagnostics.ActivityKind.Internal,
                new System.Diagnostics.ActivityContext(trace, parent, System.Diagnostics.ActivityTraceFlags.Recorded))!;
            span.SetStartTime(at.UtcDateTime.AddMilliseconds(startMs));
            span.SetEndTime(at.UtcDateTime.AddMilliseconds(startMs + ms));
            spans.Add(span);
            return span;
        }

        void Call(string service, string caller, int fromMs, int toMs, string requestSpan, string responseSpan)
        {
            var id = Guid.NewGuid();
            var uri = new Uri($"http://{service.ToLowerInvariant()}/health");
            RequestResponseLogger.Log(new RequestResponseLog("Health check", testId, HttpMethod.Get, null, uri, [],
                service, caller, RequestResponseType.Request, Guid.NewGuid(), id, false)
                { Timestamp = at.AddMilliseconds(fromMs), ActivityTraceId = trace.ToString(), ActivitySpanId = requestSpan });
            RequestResponseLogger.Log(new RequestResponseLog("Health check", testId, HttpMethod.Get, "{}", uri, [],
                service, caller, RequestResponseType.Response, Guid.NewGuid(), id, false, System.Net.HttpStatusCode.OK)
                { Timestamp = at.AddMilliseconds(toMs), ActivityTraceId = trace.ToString(), ActivitySpanId = responseSpan });
        }

        lock (WholePipeline)
        {
            DefaultDiagramsFetcher.Reset();
            var testSpan = System.Diagnostics.ActivitySpanId.CreateRandom();
            var server = Span("api GET /health", testSpan, 1, 38);
            Call("Api", "Caller", 0, 40, testSpan.ToString(), testSpan.ToString());
            for (var i = 0; i < 3; i++)
            {
                var client = Span("GET", server.SpanId, 11, 8);
                Span($"service-{i} GET /health", client.SpanId, 14, 3);
                Call($"Service{i}", "Api", 10, 20, server.SpanId.ToString(), client.SpanId.ToString());
            }
            foreach (var span in spans)
                Kronikol.InternalFlow.InternalFlowSpanStore.Add(span);

            ReportGenerator.CreateStandardReportsWithDiagrams(
                [new Feature { DisplayName = "Health check", Scenarios = [new Scenario { Id = testId, DisplayName = "Health check", Result = ExecutionResult.Passed }] }],
                at.UtcDateTime.AddSeconds(-1), DateTime.UtcNow,
                new ReportConfigurationOptions
                {
                    ReportsFolderPath = reportsDir,
                    PlantUmlRendering = PlantUmlRendering.BrowserJs,
                    InternalFlowTracking = true,
                    InternalFlowSpanGranularity = InternalFlowSpanGranularity.Full,
                    GenerateComponentDiagram = false,
                    GenerateSpecificationsReport = false,
                    GenerateSpecificationsData = false,
                });
            DefaultDiagramsFetcher.Reset();
        }
        foreach (var span in spans) span.Dispose();

        var html = Path.Combine(reportsDir, "TestRunReport.html");
        File.Copy(html, Path.Combine(outputDir, fileName), true);
        return new Uri(html).AbsoluteUri;
    }

    /// <summary>
    /// A run report the whole pipeline wrote from real calls (#219, plans/WHAT_ANSWERS_PLAN.md fact 18): a host makes three
    /// calls at once under its request span, each through the real tracking handler and a forwarder that holds the rest of
    /// the chain behind an invoker, to a server on a loopback socket that does each call's work under the span its
    /// <c>traceparent</c> names. Each call's popup holds its transport's span and its own service's work.
    /// </summary>
    public static string GenerateRunReportWithHealthCheckThroughForwarder(string tempDir, string outputDir, string fileName)
    {
        var reportsDir = Path.Combine(tempDir, "health-check-forwarded-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reportsDir);
        var testId = "health-check-forwarded-" + Guid.NewGuid().ToString("N");
        var sourceName = "Kronikol.Tests.HealthCheckForwarded.E2E." + Guid.NewGuid().ToString("N");
        using var source = new System.Diagnostics.ActivitySource(sourceName);
        var spans = new System.Collections.Concurrent.ConcurrentQueue<System.Diagnostics.Activity>();
        using var listener = new System.Diagnostics.ActivityListener
        {
            // The host's and the services' spans, and the transport's: System.Net.Http's source starts the span of each call.
            ShouldListenTo = s => s.Name == sourceName || s.Name == "System.Net.Http",
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Enqueue,
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);

        var free = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        free.Start();
        var port = ((System.Net.IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        var server = new System.Net.HttpListener();
        server.Prefixes.Add($"http://localhost:{port}/");
        server.Start();
        using var stop = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                System.Net.HttpListenerContext context;
                try { context = await server.GetContextAsync(); }
                catch (Exception) when (stop.IsCancellationRequested || !server.IsListening) { return; }
                _ = Task.Run(() =>
                {
                    var sent = context.Request.Headers["traceparent"];
                    var parent = sent is not null && System.Diagnostics.ActivityContext.TryParse(sent, null, out var carried) ? carried : default;
                    System.Diagnostics.Activity.Current = null;
                    using (source.StartActivity($"{context.Request.Url!.AbsolutePath.Split('/')[1]} GET /health", System.Diagnostics.ActivityKind.Server, parent))
                        Thread.Sleep(5);
                    context.Response.StatusCode = 200;
                    context.Response.Close();
                });
            }
        });

        try
        {
            lock (WholePipeline)
            {
                DefaultDiagramsFetcher.Reset();
                var started = DateTime.UtcNow.AddSeconds(-1);
                string trace;
                System.Diagnostics.Activity.Current = null;
                using (var host = source.StartActivity("api GET /health")!)
                {
                    trace = host.TraceId.ToString();
                    async Task Call(int i)
                    {
                        var handler = new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions
                        {
                            CallerName = "Api",
                            FixedNameForReceivingService = $"Service{i}",
                            CurrentTestInfoFetcher = () => ("Health check", testId),
                        }) { InnerHandler = new Onward(new SocketsHttpHandler()) };
                        using var invoker = new HttpMessageInvoker(handler);
                        using var response = await invoker.SendAsync(
                            new HttpRequestMessage(HttpMethod.Get, $"http://localhost:{port}/service-{i}/health"), CancellationToken.None);
                    }
                    Task.WhenAll(Enumerable.Range(0, 3).Select(Call)).GetAwaiter().GetResult();
                }
                // Kronikol's own listener, which the handler started, keeps the spans of every source it hears; the rest of the
                // trace (System.Net.Http's, which it leaves alone) goes in here, each span once.
                var kept = Kronikol.InternalFlow.InternalFlowSpanStore.GetSpans().ToHashSet();
                foreach (var span in spans.Where(s => s.TraceId.ToString() == trace && !kept.Contains(s)))
                    Kronikol.InternalFlow.InternalFlowSpanStore.Add(span);

                ReportGenerator.CreateStandardReportsWithDiagrams(
                    [new Feature { DisplayName = "Health check", Scenarios = [new Scenario { Id = testId, DisplayName = "Health check", Result = ExecutionResult.Passed }] }],
                    started, DateTime.UtcNow,
                    new ReportConfigurationOptions
                    {
                        ReportsFolderPath = reportsDir,
                        PlantUmlRendering = PlantUmlRendering.BrowserJs,
                        InternalFlowTracking = true,
                        InternalFlowSpanGranularity = InternalFlowSpanGranularity.Full,
                        GenerateComponentDiagram = false,
                        GenerateSpecificationsReport = false,
                        GenerateSpecificationsData = false,
                    });
                DefaultDiagramsFetcher.Reset();
            }
        }
        finally
        {
            stop.Cancel();
            // No Stop() before Close: on Linux that binds the port again.
            server.Close();
        }

        var html = Path.Combine(reportsDir, "TestRunReport.html");
        File.Copy(html, Path.Combine(outputDir, fileName), true);
        return new Uri(html).AbsoluteUri;
    }

    /// <summary>The issue's first forwarder (#219): the rest of the chain behind an invoker it holds.</summary>
    private sealed class Onward(HttpMessageHandler next) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _next = new(next, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            _next.SendAsync(request, cancellationToken);
    }

    /// <summary>
    /// A run report written by the whole pipeline with internal-flow tracking on and its defaults: one scenario whose
    /// call to <c>/shared-outer</c> (300 ms) holds its call to <c>/shared-inner</c> (from 50 to 150 ms), neither
    /// recording a trace id, and two queries inside both. The two popups show the same flow, which the segment map
    /// stores once (#86, <c>plans/V4_PLAN.md</c> R5). Its call to <c>/shared-later</c> (from 400 to 700 ms) runs the
    /// same queries, the second starting 40 ms after the first rather than 20: the same activity diagram, which the map
    /// stores once too, and a flame chart of its own (4.0.1); its call to <c>/shared-later-inner</c> (from 450 to
    /// 600 ms) shows the later call's flow, so its segment names a segment that names the diagram. Placed like the
    /// contested reports, where no other fixture's calls could claim its spans.
    /// </summary>
    public static (string Uri, string ReportsDir, Guid Outer, Guid Inner, Guid Later, Guid LaterInner) GenerateRunReportWithSharedFlow(string tempDir, string outputDir, string fileName)
    {
        var reportsDir = Path.Combine(tempDir, "shared-flow-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reportsDir);
        var testId = "shared-flow-" + Guid.NewGuid().ToString("N");
        var sourceName = "Kronikol.Tests.SharedFlow.E2E." + Guid.NewGuid().ToString("N");
        using var source = new System.Diagnostics.ActivitySource(sourceName);
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = s => s.Name == sourceName,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        var spans = new List<System.Diagnostics.Activity>();
        var at = DateTimeOffset.UtcNow.AddHours(-2).AddSeconds(10 * Interlocked.Increment(ref _contestedReports));

        Guid Call(string path, int fromMs, int toMs)
        {
            var id = Guid.NewGuid();
            RequestResponseLogger.Log(new RequestResponseLog("Shared flow", testId, HttpMethod.Get, null, new Uri("http://orders" + path), [],
                "Orders", "Caller", RequestResponseType.Request, Guid.NewGuid(), id, false) { Timestamp = at.AddMilliseconds(fromMs) });
            RequestResponseLogger.Log(new RequestResponseLog("Shared flow", testId, HttpMethod.Get, "{}", new Uri("http://orders" + path), [],
                "Orders", "Caller", RequestResponseType.Response, Guid.NewGuid(), id, false, System.Net.HttpStatusCode.OK)
                { Timestamp = at.AddMilliseconds(toMs) });
            return id;
        }

        void Span(string name, int startMs)
        {
            System.Diagnostics.Activity.Current = null;
            var span = source.StartActivity(name, System.Diagnostics.ActivityKind.Internal,
                new System.Diagnostics.ActivityContext(System.Diagnostics.ActivityTraceId.CreateRandom(),
                    System.Diagnostics.ActivitySpanId.CreateRandom(), System.Diagnostics.ActivityTraceFlags.Recorded))!;
            span.SetStartTime(at.UtcDateTime.AddMilliseconds(startMs));
            span.SetEndTime(at.UtcDateTime.AddMilliseconds(startMs + 10));
            spans.Add(span);
        }

        Guid outer, inner, later, laterInner;
        lock (WholePipeline)
        {
            DefaultDiagramsFetcher.Reset();
            outer = Call("/shared-outer", 0, 300);
            inner = Call("/shared-inner", 50, 150);
            later = Call("/shared-later", 400, 700);
            laterInner = Call("/shared-later-inner", 450, 600);
            Span("SELECT orders", 60);
            Span("SELECT lines", 80);
            Span("SELECT orders", 460);
            Span("SELECT lines", 500);
            foreach (var span in spans)
                Kronikol.InternalFlow.InternalFlowSpanStore.Add(span);

            ReportGenerator.CreateStandardReportsWithDiagrams(
                [new Feature { DisplayName = "Shared flow", Scenarios = [new Scenario { Id = testId, DisplayName = "Shared flow", Result = ExecutionResult.Passed }] }],
                at.UtcDateTime.AddSeconds(-1), at.UtcDateTime.AddSeconds(1),
                new ReportConfigurationOptions
                {
                    ReportsFolderPath = reportsDir,
                    PlantUmlRendering = PlantUmlRendering.BrowserJs,
                    InternalFlowTracking = true,
                    InternalFlowSpanGranularity = InternalFlowSpanGranularity.Full,
                    GenerateComponentDiagram = false,
                    GenerateSpecificationsReport = false,
                    GenerateSpecificationsData = false,
                });
            DefaultDiagramsFetcher.Reset();
        }
        foreach (var span in spans) span.Dispose();

        var html = Path.Combine(reportsDir, "TestRunReport.html");
        File.Copy(html, Path.Combine(outputDir, fileName), true);
        return (new Uri(html).AbsoluteUri, reportsDir, outer, inner, later, laterInner);
    }

    /// <summary>Each contested report sits 10 s after the last, so no two claim each other's spans.</summary>
    private static int _contestedReports;

    /// <summary>
    /// A run report written by the whole pipeline with internal-flow tracking on and its defaults (<c>HideLink</c>, the
    /// flame chart behind a toggle): two scenarios whose calls record no trace id and ran at the same time (#87,
    /// <c>plans/SPAN_ATTRIBUTION_PLAN.md</c> §4.6). Scenario A calls <c>/contested-a</c> for 300 ms and scenario B
    /// calls <c>/contested-b</c> for its first 100; one query starts in A's time alone and two in both. So A's popup
    /// shows one span and leaves two out, and B's shows none and says why. Placed two hours back, where no other
    /// fixture's calls could claim its spans.
    /// </summary>
    public static (string Uri, string ReportsDir) GenerateRunReportWithContestedSpans(string tempDir, string outputDir, string fileName)
    {
        var reportsDir = Path.Combine(tempDir, "contested-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reportsDir);
        var testA = "contested-a-" + Guid.NewGuid().ToString("N");
        var testB = "contested-b-" + Guid.NewGuid().ToString("N");
        var sourceName = "Kronikol.Tests.Contested.E2E." + Guid.NewGuid().ToString("N");
        using var source = new System.Diagnostics.ActivitySource(sourceName);
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = s => s.Name == sourceName,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        var spans = new List<System.Diagnostics.Activity>();
        var at = DateTimeOffset.UtcNow.AddHours(-2).AddSeconds(10 * Interlocked.Increment(ref _contestedReports));

        void Call(string testId, string path, int milliseconds)
        {
            var id = Guid.NewGuid();
            RequestResponseLogger.Log(new RequestResponseLog(testId, testId, HttpMethod.Get, null, new Uri("http://orders" + path), [],
                "Orders", "Caller", RequestResponseType.Request, Guid.NewGuid(), id, false) { Timestamp = at });
            RequestResponseLogger.Log(new RequestResponseLog(testId, testId, HttpMethod.Get, "{}", new Uri("http://orders" + path), [],
                "Orders", "Caller", RequestResponseType.Response, Guid.NewGuid(), id, false, System.Net.HttpStatusCode.OK)
                { Timestamp = at.AddMilliseconds(milliseconds) });
        }

        void Span(string name, int startMs)
        {
            // A trace of its own, which no call records: the spans a call with no trace id may take.
            System.Diagnostics.Activity.Current = null;
            var span = source.StartActivity(name, System.Diagnostics.ActivityKind.Internal,
                new System.Diagnostics.ActivityContext(System.Diagnostics.ActivityTraceId.CreateRandom(),
                    System.Diagnostics.ActivitySpanId.CreateRandom(), System.Diagnostics.ActivityTraceFlags.Recorded))!;
            span.SetStartTime(at.UtcDateTime.AddMilliseconds(startMs));
            span.SetEndTime(at.UtcDateTime.AddMilliseconds(startMs + 10));
            spans.Add(span);
        }

        lock (WholePipeline)
        {
            DefaultDiagramsFetcher.Reset();
            Call(testA, "/contested-a", 300);
            Call(testB, "/contested-b", 100);
            Span("SELECT a-only", 200);
            Span("SELECT either 1", 20);
            Span("SELECT either 2", 40);
            foreach (var span in spans)
                Kronikol.InternalFlow.InternalFlowSpanStore.Add(span);

            ReportGenerator.CreateStandardReportsWithDiagrams(
                [new Feature
                {
                    DisplayName = "Contested spans",
                    Scenarios =
                    [
                        new Scenario { Id = testA, DisplayName = "Scenario A", Result = ExecutionResult.Passed },
                        new Scenario { Id = testB, DisplayName = "Scenario B", Result = ExecutionResult.Passed },
                    ]
                }],
                at.UtcDateTime.AddSeconds(-1), at.UtcDateTime.AddSeconds(1),
                new ReportConfigurationOptions
                {
                    ReportsFolderPath = reportsDir,
                    PlantUmlRendering = PlantUmlRendering.BrowserJs,
                    InternalFlowTracking = true,
                    InternalFlowSpanGranularity = InternalFlowSpanGranularity.Full,
                    GenerateComponentDiagram = false,
                    GenerateSpecificationsReport = false,
                    GenerateSpecificationsData = false,
                });
            DefaultDiagramsFetcher.Reset();
        }
        foreach (var span in spans) span.Dispose();

        var html = Path.Combine(reportsDir, "TestRunReport.html");
        File.Copy(html, Path.Combine(outputDir, fileName), true);
        return (new Uri(html).AbsoluteUri, reportsDir);
    }

    /// <summary>
    /// A run report written by the whole pipeline (<see cref="ReportGenerator.CreateStandardReportsWithDiagrams"/>)
    /// with <c>PlantUmlTheme = "cerulean"</c> under <c>BrowserJs</c>, the default (DIAGRAM_COLOURS_PLAN S3b): two
    /// scenarios with a call each, logged under ids no other test uses. Returns the HTML's URI and the directory
    /// holding the data file.
    /// </summary>
    public static (string Uri, string ReportsDir) GenerateThemedRunReport(string tempDir, string outputDir, string fileName)
    {
        var reportsDir = Path.Combine(tempDir, "themed-run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reportsDir);
        var pay = "themed-pay-" + Guid.NewGuid().ToString("N");
        var refund = "themed-refund-" + Guid.NewGuid().ToString("N");
        // The whole pipeline memoises its diagrams process-wide (DefaultDiagramsFetcher): one such fixture at a time,
        // each from a fresh cache, or one report is drawn from the other's logs.
        lock (WholePipeline)
        {
        DefaultDiagramsFetcher.Reset();
        RequestResponseLogger.LogPair("Pay", pay, HttpMethod.Post, new Uri("http://payments/charge"), "payments", "Test");
        RequestResponseLogger.LogPair("Refund", refund, HttpMethod.Post, new Uri("http://payments/refund"), "payments", "Test");

        ReportGenerator.CreateStandardReportsWithDiagrams(
            [
                new Feature
                {
                    DisplayName = "Checkout",
                    Scenarios =
                    [
                        new Scenario { Id = pay, DisplayName = "Pay", Result = ExecutionResult.Passed },
                        new Scenario { Id = refund, DisplayName = "Refund", Result = ExecutionResult.Passed },
                    ]
                }
            ],
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow,
            new ReportConfigurationOptions
            {
                ReportsFolderPath = reportsDir,
                PlantUmlTheme = "cerulean",
                PlantUmlRendering = PlantUmlRendering.BrowserJs,
                InternalFlowTracking = false,
                GenerateComponentDiagram = false,
                GenerateSpecificationsReport = false,
                GenerateSpecificationsData = false,
            });
        DefaultDiagramsFetcher.Reset();
        }

        var html = Path.Combine(reportsDir, "TestRunReport.html");
        File.Copy(html, Path.Combine(outputDir, fileName), true);
        return (new Uri(html).AbsoluteUri, reportsDir);
    }

    /// <summary>
    /// A <c>PlantUmlRendering.NodeJs</c> report, rendered through the real Node renderer the way the
    /// fetcher does (one batch; inline SVG, or a <c>data:</c> image when <paramref name="inlineSvg"/> is
    /// false, as with internal-flow tracking off): t1 posts an XML body and gets an XML body back; t3 is a
    /// GET whose query string carries <c>&amp;</c> and whose JSON body says <c>fish &amp; chips</c>.
    /// </summary>
    public static string GenerateNodeJsReport(string tempDir, string outputDir, string fileName, bool inlineSvg)
    {
        var (features, _) = CreateTestData();

        static RequestResponseLog[] Pair(string testId, string method, string uri, string? requestBody, string responseBody)
        {
            var traceId = Guid.NewGuid();
            var pairId = Guid.NewGuid();
            return
            [
                new(testId, testId, method, requestBody, new Uri(uri), [], "Orders", "Caller",
                    RequestResponseType.Request, traceId, pairId, TrackingIgnore: false),
                new(testId, testId, method, responseBody, new Uri(uri), [], "Orders", "Caller",
                    RequestResponseType.Response, traceId, pairId, TrackingIgnore: false, StatusCode: System.Net.HttpStatusCode.OK),
            ];
        }

        var sources = PlantUmlCreator.GetPlantUmlImageTagsPerTestId(
            [
                .. Pair("t1", "POST", "http://localhost/api/orders", "<order><id>A1</id></order>", "<result>true</result>"),
                .. Pair("t3", "GET", "http://localhost/api/items?page=1&size=10", null, """{"dish":"fish & chips"}"""),
            ])
            .SelectMany(t => t.PlantUmls.Select(p => (t.TestId, p.PlainText)))
            .ToList();
        var rendered = NodeJsPlantUmlRenderer.RenderMany(sources.Select(s => s.PlainText).ToList());
        var diagrams = sources.Select((s, i) =>
        {
            var svg = rendered[i].Svg ?? throw new InvalidOperationException(rendered[i].Error);
            var imgSrc = inlineSvg ? svg : $"data:image/svg+xml;base64,{Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(svg))}";
            return new DiagramAsCode(s.TestId, imgSrc, s.PlainText);
        }).ToArray();

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.NodeJs,
            inlineSvgRendering: inlineSvg);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    public static string GenerateReportWithEscapingYamlNote(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();

        var sqlColumns = string.Join(@"\n", Enumerable.Range(1, 45).Select(i => $"  col_{i},"));
        var source = $$"""
            @startuml
            actor "Caller" as caller
            participant "OrderService" as svc

            caller -> svc : POST /api/orders
            note left
            <color:#686868>[content-type=application/json]

            {
              "url": "https:~/~/example.com/orders",
              "query": "SELECT\n{{sqlColumns}}\n  o.total\nFROM orders o"
            }
            end note
            svc --> caller : 200 OK
            @enduml
            """;

        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", source)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// A JSON note whose string value uses CRLF (\r\n) line breaks, carried
    /// verbatim in the note source — the shape every Windows-captured payload
    /// has. The YAML view must still unfold it into a block scalar.
    /// </summary>
    public static string GenerateReportWithCrlfJsonNote(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();

        const string source = """
            @startuml
            actor "Caller" as caller
            participant "OrderService" as svc

            caller -> svc : POST /api/orders
            note left
            <color:#686868>[content-type=application/json]</color>

            {
              "query": "SELECT o.id,\r\n       o.total\r\nFROM orders o",
              "id": 42
            }
            end note
            svc --> caller : 200 OK
            @enduml
            """;

        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", source)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// The user-reported BigQuery job shape (3.0.79): a JSON note whose query
    /// string was authored as "\n" + a C# raw string — a bare-LF body with a
    /// trailing space on the SELECT line and the raw string's closing
    /// indentation as an all-space tail. Either offender alone used to force
    /// the one-line quoted fallback in YAML view; both must now be stripped
    /// from the display so the block scalar unfolds.
    /// </summary>
    public static string GenerateReportWithBigQueryTrailingWhitespaceNote(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();

        const string source = """
            @startuml
            actor "Caller" as caller
            participant "BigQuery" as bq

            caller -> bq : POST /jobs/query
            note left
            <color:#686868>[content-type=application/json]</color>

            {
              "query": "\n            -- daily revenue per location\n            SELECT \n                daily.location_id,\n                SUM(daily.total) AS revenue\n            FROM daily\n            GROUP BY daily.location_id\n            ",
              "useLegacySql": false
            }
            end note
            bq --> caller : 200 OK
            @enduml
            """;

        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", source)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// A JSON note that is short in JSON view (one string value holding a
    /// 45-line SQL query as \n escapes) but unfolds past the 40-line truncation
    /// limit in YAML view — exercises "truncation and isLongNote operate on the
    /// active format's line count".
    /// </summary>
    public static string GenerateReportWithLongSqlJsonNote(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();

        var sqlColumns = string.Join(@"\n", Enumerable.Range(1, 45).Select(i => $"  col_{i},"));
        var source = $$"""
            @startuml
            actor "Caller" as caller
            participant "Db" as db

            caller -> db : query
            note left
            {
              "query": "SELECT\n{{sqlColumns}}\n  1\nFROM t"
            }
            end note
            db --> caller : OK
            @enduml
            """;

        var diagrams = new[]
        {
            new DiagramAsCode("t1", "", source)
        };

        var path = ReportGenerator.GenerateHtmlReport(
            diagrams, features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ClassicStart);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }
    /// <summary>
    /// Two notes with the same long unbroken-by-spaces-free text, one of them carrying the width
    /// class the per-note control stamps. This is the ENGINE CONTRACT fixture: if a future engine
    /// bump stops honouring `.className { MaximumWidth }` on a stereotyped note, the whole feature
    /// stops working silently, and this is the fact that says so. It also pins that the class
    /// composes with a note that already carries one — Kronikol's own &lt;&lt;eventNote&gt;&gt;.
    /// </summary>
    public static string GenerateReportWithNoteWidthClassDiagram(string tempDir, string outputDir, string fileName)
    {
        var (features, _) = CreateTestData();
        var line = string.Join(" ", Enumerable.Range(0, 26).Select(i => $"token{i:D2}"));
        var source = $$"""
            @startuml
            !pragma teoz true
            <style>
             .eventNote {
                 BackgroundColor #cfecf7
                 FontSize 11
                 RoundCorner 10
             }
            </style>
            <style>
             .kronNoteWide {
                 MaximumWidth 2400
             }
            </style>
            skinparam wrapWidth 800
            autonumber 1

            actor "Caller" as caller
            entity "Service" as svc

            caller -> svc : narrow
            note<<eventNote>> left
            {{line}}
            end note
            caller -> svc : wide
            note<<eventNote>><<kronNoteWide>> left
            {{line}}
            end note
            @enduml
            """;

        var path = ReportGenerator.GenerateHtmlReport(
            [new DiagramAsCode("t1", "", source)], features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }
    /// <summary>
    /// Analytics SQL of the shape this whole feature exists for: lines long enough that the note
    /// wraps at the diagram's wrap width (so the full-width control has something to do), and
    /// <c>AS</c> clauses padded into a column (so the monospace control has something to fix — a
    /// proportional font destroys that alignment however wide the note is).
    /// </summary>
    internal const string WideClickHouseQuery = """
        SELECT
          t.transaction_period                                    AS period,
          t.location_identifier                                   AS location_key,
          sum(t.net_sales_amount_in_reporting_currency)           AS net_sales,
          avg(t.basket_size_in_reporting_currency)                AS basket_size,
          count(DISTINCT t.customer_reference_identifier)         AS customers
        FROM `sme`.`location_performance_weekly` t WHERE t.location_id = {LocationId:String} AND t.transaction_period >= subtractMonths(today(), 12) AND t.channel IN ('retail', 'online', 'wholesale')
        GROUP BY t.transaction_period, t.location_identifier ORDER BY t.transaction_period DESC, t.location_identifier ASC LIMIT 500
        """;

    /// <summary>
    /// A report whose one request note carries <see cref="WideClickHouseQuery"/>;
    /// <paramref name="noteWidth"/> is the configured start state.
    /// </summary>
    public static string GenerateReportWithWideSqlNote(string tempDir, string outputDir, string fileName,
        NoteWidthMode noteWidth = NoteWidthMode.Default)
    {
        var (features, _) = CreateTestData();
        var traceId = Guid.NewGuid();
        var pairId = Guid.NewGuid();
        RequestResponseLog[] logs =
        [
            new("Wide SQL", "sql", "SELECT", WideClickHouseQuery,
                new Uri("clickhouse://insights/location_performance_weekly"), [],
                "ClickHouse", "DataInsights", RequestResponseType.Request, traceId, pairId,
                TrackingIgnore: false, DependencyCategory: Kronikol.Constants.DependencyCategories.SQL),
            new("Wide SQL", "sql", "SELECT", """[{"period":"2026-09-07"}]""",
                new Uri("clickhouse://insights/location_performance_weekly"), [],
                "ClickHouse", "DataInsights", RequestResponseType.Response, traceId, pairId,
                TrackingIgnore: false, DependencyCategory: Kronikol.Constants.DependencyCategories.SQL),
        ];

        var source = Kronikol.PlantUml.PlantUmlCreator
            .GetPlantUmlImageTagsPerTestId(logs).Single().PlantUmls.First().PlainText;

        var path = ReportGenerator.GenerateHtmlReport(
            [new DiagramAsCode("t1", "", source)], features,
            DateTime.UtcNow, DateTime.UtcNow,
            null, Path.Combine(tempDir, fileName), "Test Report", true,
            diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ResolvedToggleDefaults.BuiltIn with
            {
                NoteWidth = noteWidth
            });

        File.Copy(path, Path.Combine(outputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }
}
