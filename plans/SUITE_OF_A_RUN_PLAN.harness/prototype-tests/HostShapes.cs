using System.Text.Json;
using Kronikol.Reports;

namespace Kronikol.Tests.Harness;

/// <summary>The suite the prototype and 5.35.2 each find for every host shape captured in results/host-facts.json.</summary>
public class HostShapes(ITestOutputHelper output)
{
    private sealed record Shape(string Host, string TestAssembly, string? EntryAssembly, string[] BesideTheTests, string[] HostsList);

    [Fact]
    public void Every_captured_host()
    {
        var file = Path.Combine(Path.GetDirectoryName(Here())!, "..", "results", "host-facts.json");
        var shapes = JsonSerializer.Deserialize<Shape[]>(File.ReadAllText(file), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var (right, rightBefore, noneBefore, wrongBefore, moved) = (0, 0, 0, 0, new List<string>());
        foreach (var shape in shapes)
        {
            var list = string.Join(';', shape.HostsList.Select(name => Path.Combine(AppContext.BaseDirectory, name + ".deps.json")));
            var bundled = shape.Host.StartsWith("single file", StringComparison.Ordinal);
            var now = RunSuite.Find(shape.BesideTheTests, list, shape.EntryAssembly, bundled);
            var before = RunSuite.FindAsOf5352(shape.BesideTheTests, shape.EntryAssembly);
            if (now == shape.TestAssembly) right++;
            else output.WriteLine($"NOT FOUND: {shape.Host} {shape.TestAssembly}: {now ?? "(none)"}");
            if (before == shape.TestAssembly) rightBefore++;
            else if (before is null) noneBefore++;
            else { wrongBefore++; output.WriteLine($"5.35.2 named another: {shape.Host} {shape.TestAssembly}: {before}"); }
            if (before is not null && before != now) moved.Add($"{shape.Host} {shape.TestAssembly}: {before} -> {now}");
        }

        output.WriteLine($"{shapes.Length} host shapes. The prototype names the test project in {right}. 5.35.2 names it in {rightBefore}, names none in {noneBefore} and another in {wrongBefore}.");
        output.WriteLine("A name 5.35.2 had that the prototype changes: " + (moved.Count == 0 ? "none" : string.Join("; ", moved)));
        Assert.Equal(shapes.Length, right);
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}
