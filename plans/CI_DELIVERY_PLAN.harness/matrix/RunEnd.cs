using System; using System.IO;
// What a library writes when the run ends, on each stream, through Console and past it; and, when a host-side
// deliverer named a folder, the same line left there for it. TAG names the project.
public static class RunEnd
{
    public static void Say(string where)
    {
        Console.WriteLine($"##vso[task.debug]{where} console-out");
        Console.Error.WriteLine($"##vso[task.debug]{where} console-err");
        Raw(Console.OpenStandardOutput(), $"##vso[task.debug]{where} raw-out");
        Raw(Console.OpenStandardError(), $"##vso[task.debug]{where} raw-err");
        if (Environment.GetEnvironmentVariable("KRONIKOL_RUN_END") is { Length: > 0 } folder && Directory.Exists(folder))
            File.WriteAllLines(Path.Combine(folder, $"{where}.{Environment.ProcessId}"), [$"##vso[task.debug]{where} delivered", $"::notice title=Kronikol::{where} delivered"]);
        var marker = Environment.GetEnvironmentVariable("PROBE_MARKER");
        if (!string.IsNullOrEmpty(marker)) File.AppendAllText(marker, where + " pid " + Environment.ProcessId + Environment.NewLine);
    }
    static void Raw(Stream s, string line) { var b = new System.Text.UTF8Encoding(false).GetBytes(line + Environment.NewLine); s.Write(b, 0, b.Length); s.Flush(); }
    public static bool Fail => Environment.GetEnvironmentVariable("PROBE_FAIL") == "1";
}
