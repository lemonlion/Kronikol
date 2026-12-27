using Kronikol.Query;
using Kronikol.Tool;

namespace Kronikol.Tests.Tool;

/// <summary>
/// A report that is JSON and holds a value no reader can give, half a surrogate pair or a number where a text belongs, is
/// refused with its reason, as a file that is not JSON is. Every command stopped with an unhandled exception (until 5.35.5).
/// </summary>
public class UnreadableValueTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("kronikol-unreadable").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("""{"type":"Response","content":"HALF"}""", "half of a pair in a body")]
    [InlineData("""{"type":"Response","serviceName":"HALF"}""", "half of a pair in a name")]
    [InlineData("""{"type":"Response","serviceName":5}""", "a number for a name")]
    public void A_report_with_a_value_that_cannot_be_read_is_refused_by_every_command(string call, string what)
    {
        var report = Path.Combine(_directory, "TestRunReport.json");
        File.WriteAllText(report, """{"formatVersion":1,"features":[{"name":"F","scenarios":[{"id":"t0","name":"One","result":"Passed","httpInteractions":[CALL]}]}]}"""
            .Replace("CALL", call).Replace("HALF", @"\ud83d"));

        foreach (var (command, run) in new (string, Func<TextWriter, TextWriter, int>)[]
                 {
                     ("query summary", (output, error) => QueryCommand.Run(["summary", report], output, error)),
                     ("card", (output, error) => CardCommand.Run([report], output, error)),
                     ("ctrf", (output, error) => CtrfCommand.Run([report], output, error))
                 })
        {
            var (output, error) = (new StringWriter(), new StringWriter());
            Assert.True(run(output, error) == 1, $"{command} on {what}: {error}");
            Assert.Equal("", output.ToString());
            Assert.Contains("TestRunReport.json is not valid JSON: ", error.ToString());
        }
    }
}
