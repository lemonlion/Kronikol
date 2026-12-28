using System.Text;

namespace Kronikol.Reports;

/// <summary>
/// This process's own stdout, past whatever a test framework put in <see cref="Console.Out"/>'s place: NUnit, MSTest and
/// TUnit each redirect it and keep what a passing run writes there.
///
/// <para><b>One write for each text.</b> <see cref="Console.Out"/> passes text on in pieces of 256 characters, and the
/// projects of a solution are tested side by side on one stdout. Of 7,890 commands four programs printed at once through
/// <see cref="Console.Out"/>, 6,612 were whole; written as one write each, all 16,000 were
/// (plans/CI_DELIVERY_PLAN.md 2.4). A path cut in two names no file, and the Azure Pipelines agent fails a step over that.</para>
/// </summary>
internal static class RunEndStdout
{
    /// <summary>Writes <paramref name="text"/> and a line break. Throws what the stream throws.</summary>
    internal static void Write(string text) => WriteOnce(text + Environment.NewLine);

    /// <summary>Writes a CI command on a line of its own. Throws what the stream throws.</summary>
    internal static void WriteCommand(string command) => WriteOnce(OnALineOfItsOwn(command, Console.OutputEncoding));

    /// <summary>
    /// <paramref name="command"/> between two line breaks. The one before it is for GitHub's runner, which reads a command only
    /// at the start of a line, where a framework's progress may have left one open. A character <paramref name="encoding"/>
    /// has no bytes for would come out as <c>?</c>, which no Windows name may hold, so it becomes <c>_</c>.
    /// </summary>
    internal static string OnALineOfItsOwn(string command, Encoding encoding) =>
        Environment.NewLine + Encodable(command, encoding) + Environment.NewLine;

    /// <summary><paramref name="text"/> with a <c>_</c> for every character <paramref name="encoding"/> has no bytes for.</summary>
    internal static string Encodable(string text, Encoding encoding)
    {
        if (encoding.GetString(encoding.GetBytes(text)) == text)
            return text;

        var carried = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var character = char.IsHighSurrogate(text[i]) && i + 1 < text.Length ? text.Substring(i++, 2) : text.Substring(i, 1);
            carried.Append(encoding.GetString(encoding.GetBytes(character)) == character ? character : "_");
        }
        return carried.ToString();
    }

    private static void WriteOnce(string text) => WriteOnce(text, Console.OpenStandardOutput);

    /// <summary>One write of <paramref name="text"/> to what <paramref name="open"/> gives.</summary>
    internal static void WriteOnce(string text, Func<Stream> open)
    {
        // What was printed before stays before. A framework's own writer may be closed by now, and this goes past it.
        try { Console.Out.Flush(); }
        catch (Exception) { /* its lines, not these */ }

        var bytes = Console.OutputEncoding.GetBytes(text);
        using (var stdout = open())
        {
            stdout.Write(bytes, 0, bytes.Length);
            stdout.Flush();
        }
    }
}
