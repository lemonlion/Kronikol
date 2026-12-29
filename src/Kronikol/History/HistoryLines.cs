using System.Text;
using System.Text.Unicode;

namespace Kronikol.History;

/// <summary>
/// A ledger's lines as bytes, one at a time and with where each stands. A writer looks at every line and parses few, so it
/// never holds a string of the file, which is twice the file's size (plans/HISTORY_SIZE_PLAN.md 2.6).
/// </summary>
/// <remarks>
/// A reader reads the file as text, so what is handed on here is the bytes of that text: its lines end where
/// <see cref="StreamReader.ReadLine"/> ends one, the mark in front of it is no part of it, and a byte that is no UTF-8 is the
/// character a decoder puts in its place. What a line says is then the same to a writer as to a reader, and none is damaged
/// to the one and not to the other.
/// </remarks>
internal static class HistoryLines
{
    /// <summary>One line: where it stands in the stream, its line break left out, and the bytes of its text, which are read over once this returns.</summary>
    public delegate void OnLine(long at, int length, ReadOnlySpan<byte> line);

    /// <summary>
    /// The ledger in <paramref name="file"/> as UTF-8: the file itself, or its text where its mark says it is in another
    /// encoding, as Windows PowerShell saves what a command prints. Every offset is then one of what this returns.
    /// </summary>
    public static Stream InUtf8(Stream file)
    {
        file.Seek(0, SeekOrigin.Begin);
        Span<byte> mark = stackalloc byte[4];
        mark = mark[..file.ReadAtLeast(mark, mark.Length, throwOnEndOfStream: false)];
        file.Seek(0, SeekOrigin.Begin);
        // UTF-16 in either order, the little-endian one's being the start of UTF-32's, and UTF-32 the other way round.
        if (!mark.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) && !mark.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]) && !mark.SequenceEqual((ReadOnlySpan<byte>)[0, 0, 0xFE, 0xFF]))
            return file;
        using var reader = new StreamReader(file, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return new MemoryStream(Encoding.UTF8.GetBytes(reader.ReadToEnd()));
    }

    /// <summary>Hands every line that is not empty to <paramref name="on"/>, from the start of <paramref name="stream"/>; true when the last one was ended.</summary>
    public static bool ForEach(Stream stream, OnLine on)
    {
        stream.Seek(0, SeekOrigin.Begin);
        // One byte more than a small file has, so its end is seen without making room for more.
        var buffer = new byte[(int)Math.Clamp(stream.Length + 1, 1024, 256 * 1024)];
        int start = 0, end = 0;
        long at = 0;
        while (true)
        {
            var lineBreak = buffer.AsSpan(start, end - start).IndexOfAny((byte)'\n', (byte)'\r');
            if (lineBreak >= 0)
            {
                Hand(at, buffer.AsSpan(start, lineBreak));
                start += lineBreak + 1;
                at += lineBreak + 1;
                continue;
            }
            if (start > 0)
            {
                buffer.AsSpan(start, end - start).CopyTo(buffer);
                end -= start;
                start = 0;
            }
            if (end == buffer.Length)
                Array.Resize(ref buffer, buffer.Length * 2);
            var read = stream.Read(buffer, end, buffer.Length - end);
            if (read > 0)
            {
                end += read;
                continue;
            }
            Hand(at, buffer.AsSpan(0, end));
            return end == 0;
        }

        void Hand(long from, ReadOnlySpan<byte> line)
        {
            if (from == 0 && line.StartsWith(Encoding.UTF8.Preamble))
            {
                from += Encoding.UTF8.Preamble.Length;
                line = line[Encoding.UTF8.Preamble.Length..];
            }
            if (line.Length > 0)
                on(from, line.Length, TextOf(line));
        }
    }

    /// <summary>One line read again, from where <see cref="ForEach"/> said it stands: the bytes of its text.</summary>
    public static byte[] At(Stream stream, long at, int length)
    {
        var line = Bytes(stream, at, length);
        var text = TextOf(line);
        return text == line ? line : text.ToArray();
    }

    /// <summary>A part of the file as it is. The stream stands afterwards where it stood, so a line can be read again while <see cref="ForEach"/> hands them on.</summary>
    public static byte[] Bytes(Stream stream, long at, int length)
    {
        var bytes = new byte[length];
        var stood = stream.Position;
        stream.Seek(at, SeekOrigin.Begin);
        stream.ReadExactly(bytes);
        stream.Seek(stood, SeekOrigin.Begin);
        return bytes;
    }

    private static ReadOnlySpan<byte> TextOf(ReadOnlySpan<byte> line) => Utf8.IsValid(line) ? line : Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(line));
}
