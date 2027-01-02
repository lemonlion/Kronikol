namespace Kronikol.Tests;

/// <summary>Stands in for the core test project's reader of a report file, which these facts open as plain text.</summary>
internal static class ReportHtml { public static string Read(string path) => File.ReadAllText(path); }
