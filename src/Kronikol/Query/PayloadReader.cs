using System.Text;
using System.Text.RegularExpressions;
using Kronikol.PlantUml;
using System.Text.Json;

namespace Kronikol.Query;

/// <summary>
/// The report is not the file that was scanned any more: a run finished and replaced it while the query
/// was reading it. Offsets from the index mean nothing in the new file, so the read stops here rather
/// than answer with whatever bytes sit at them.
/// </summary>
internal sealed class ReportChangedException(string path)
    : IOException($"{path} changed while it was being read; run the command again")
{
}

/// <summary>
/// Fetches the parts of the file the index deliberately left behind — bodies, header blocks, diagrams —
/// by seeking to the byte range recorded for them. Nothing here is called unless a command was explicitly
/// asked for a payload.
/// </summary>
internal static partial class PayloadReader
{
    public static string? Read(ReportIndex index, Slice slice)
    {
        if (!slice.Exists)
            return null;

        using var stream = Open(index);
        return Read(stream, slice);
    }

    /// <summary>
    /// The same read over an already-open handle — the bulk path. <see cref="BodyCache"/> holds one
    /// handle for a whole command; opening per body was measured at up to ~0.75 s per bulk command on a
    /// 130 MB report (plans/QUERY_PERF_PLAN.md §1.2). Single-shot call sites keep the path-opening overload.
    /// </summary>
    public static string? Read(Stream stream, Slice slice)
    {
        if (!slice.Exists)
            return null;

        stream.Seek(slice.Offset, SeekOrigin.Begin);
        var raw = new byte[slice.Length];
        stream.ReadExactly(raw);

        if (raw.Length > 0 && raw[0] == (byte)'{')
            return Unwrap(raw);

        try
        {
            return JsonSerializer.Deserialize<string>(raw);
        }
        catch (JsonException)
        {
            return Encoding.UTF8.GetString(raw);
        }
    }

    /// <summary>
    /// The text of a compressed payload (#85, <see cref="Kronikol.Reports.ReportPayloads"/>): the slice is the whole
    /// <c>{"$h", "$n", "$z"}</c> object, and <c>$z</c> is the base64 of the gzip of the text. An object that is not
    /// one comes back as it stands in the file.
    /// </summary>
    private static string Unwrap(byte[] raw)
    {
        try
        {
            var reader = new Utf8JsonReader(raw);
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1 && reader.ValueTextEquals("$z"))
                {
                    reader.Read();
                    if (reader.TokenType == JsonTokenType.String)
                        return Kronikol.Reports.ReportPayloads.Inflate(reader.GetString()!);
                    break;
                }
            }
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidDataException)
        {
        }

        return Encoding.UTF8.GetString(raw);
    }

    /// <summary>
    /// Every payload open comes through here so <see cref="ReportIndex.PayloadOpens"/> counts them all. A compressed
    /// report's payloads are read from the snapshot its scan decoded: one consistent copy, so the file being replaced
    /// after the scan changes nothing (plans/REPORT_FORMAT_PLAN.md 4.4). A JSON report's are read from the file, which
    /// must still be the one scanned.
    /// </summary>
    public static Stream Open(ReportIndex index)
    {
        index.PayloadOpens++;
        if (index.Snapshot is { } snapshot)
            return snapshot.OpenRead();

        FileStream stream;
        try
        {
            stream = ReportScanner.OpenShared(index.Path);
        }
        catch (FileNotFoundException)
        {
            // Moved away by the run that replaced it, and the new one not written yet.
            throw new ReportChangedException(index.Path);
        }

        try
        {
            ReportScanner.ThrowIfChanged(stream, index);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
        return stream;
    }

    /// <summary>The header block of one interaction, as key/value pairs.</summary>
    public static List<(string Key, string? Value)> Headers(ReportIndex index, InteractionEntry interaction)
    {
        var found = new List<(string, string?)>();
        if (interaction.HeaderCount == 0 || !interaction.Headers.Exists)
            return found;

        // The recorded slice is the first key inside the array; step back to the array itself and read it.
        using var stream = Open(index);
        var start = FindArrayStart(stream, interaction.Headers.Offset);
        if (start < 0)
            return found;

        stream.Seek(start, SeekOrigin.Begin);
        // Bounded by the end of the JSON the offsets index: the decoded copy for a compressed file, which runs past the
        // file's size on disk, or the file itself (F17).
        var length = (int)Math.Min((index.Snapshot?.Length ?? index.FileLength) - start, 1 << 20);
        var raw = new byte[length];
        var got = stream.Read(raw, 0, length);

        var reader = new Utf8JsonReader(raw.AsSpan(0, got), isFinalBlock: false, state: default);
        string? key = null;
        var depth = 0;
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartArray or JsonTokenType.StartObject:
                    depth++;
                    break;
                case JsonTokenType.EndObject:
                    depth--;
                    break;
                case JsonTokenType.EndArray:
                    if (--depth == 0)
                        return found;
                    break;
                case JsonTokenType.PropertyName:
                    key = reader.GetString();
                    break;
                default:
                    if (key == "key")
                        found.Add((reader.GetString() ?? "", null));
                    else if (key == "value" && found.Count > 0)
                        found[^1] = (found[^1].Item1, reader.TokenType == JsonTokenType.Null ? null : reader.GetString());
                    break;
            }
        }

        return found;
    }

    private static long FindArrayStart(Stream stream, long fromKeyToken)
    {
        // Walk back over `{"key":` and the `[` that opens the header array. A short bounded scan: the
        // preamble is a handful of bytes and a malformed file simply yields no headers.
        var window = (int)Math.Min(fromKeyToken, 64);
        stream.Seek(fromKeyToken - window, SeekOrigin.Begin);
        var raw = new byte[window];
        stream.ReadExactly(raw);

        for (var i = raw.Length - 1; i >= 0; i--)
            if (raw[i] == (byte)'[')
                return fromKeyToken - window + i;

        return -1;
    }

    /// <summary>A line range of a payload, one-based and inclusive, the way an editor addresses lines.</summary>
    public static string Lines(string body, int from, int to)
    {
        var lines = body.ReplaceLineEndings("\n").Split('\n');
        from = Math.Max(1, from);
        to = Math.Min(lines.Length, to);
        if (from > lines.Length)
            return "";

        var builder = new StringBuilder();
        for (var i = from; i <= to; i++)
            builder.Append(i).Append('\t').Append(lines[i - 1]).Append('\n');
        return builder.ToString();
    }

    /// <summary>
    /// How the tool prints JSON it read from a report (a body, a value under <c>--path</c>): indented, and with the
    /// relaxed encoder, so a quote inside a string prints as <c>\"</c> and <c>&lt;</c>, <c>&amp;</c> or <c>ë</c> as
    /// themselves. The default encoder printed each as a six-byte escape, text the capture never held, which a search
    /// of the output for the captured text then missed. Characters outside the Basic Multilingual Plane (emoji) are
    /// still escaped: every encoder the runtime offers escapes them.
    /// </summary>
    internal static readonly JsonSerializerOptions PrettyJson = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// Pretty-prints a JSON body, leaving anything else as it was. Report bodies are usually captured
    /// minified, and a line range is only addressable once there are lines. A capped body keeps the capture's
    /// footnote on its own line after the document (#168 F8).
    /// </summary>
    public static string Pretty(string body)
    {
        using var document = BodyCache.ParseJson(body);
        if (document is null)
            return body;
        // The serializer writes the platform's line ending; the answer is written with \n, and so is the footnote.
        var pretty = JsonText.Write(document.RootElement, PrettyJson).ReplaceLineEndings("\n");
        return Tracking.CaptureFootnote.Split(body) is { } capped ? pretty + "\n" + capped.Footnote : pretty;
    }

    /// <summary>
    /// Splits a PlantUML diagram into its note blocks. The escape hatch behind <c>query note</c>: a note is
    /// a rendering of a payload rather than a copy of it, so when what the user saw in the HTML cannot be
    /// found in the captured content, this is where it is.
    /// </summary>
    public static List<(int Index, string Text)> Notes(string diagram) =>
        NoteBlocks(diagram, wanted: null, out _).ConvertAll(note => (note.Index, note.Text));

    /// <summary>Whether a note is wanted, by the line that opens it.</summary>
    internal delegate bool NoteFilter(ReadOnlySpan<char> opener);

    /// <summary>
    /// The same blocks, each with the PlantUML comment on the line under it, which nothing draws (an assertion's source line,
    /// #206), or null where there is none. With <paramref name="wanted"/>, only the notes it takes, still numbered among all of
    /// them: a diagram's payload notes are most of a report, and reading one back costs a decode. <c>Steps</c> is how many step bars are drawn
    /// before a note, and <paramref name="bars"/> how many there are.
    /// </summary>
    internal static List<(int Index, string Text, string? Comment, int Steps)> NoteBlocks(string diagram, NoteFilter? wanted, out int bars)
    {
        bars = 0;
        var notes = new List<(int Index, string Text, string? Comment, int Steps)>();
        var current = new StringBuilder();
        var index = 0;
        var inNote = false;
        var keep = false;
        // The line before this one closed the last note of the list, so a comment here is that note's.
        var justClosed = false;

        foreach (var line in diagram.AsSpan().EnumerateLines())
        {
            if (inNote)
            {
                // Only a whole line closes the note, as in the engine: a captured "end notes follow" is text.
                if (NoteTerminator().IsMatch(line))
                {
                    // The note as it is drawn: 3.30.1 writes what PlantUML would act on as code points, and a line
                    // the width bound cut is joined again, so a search finds what the reader saw.
                    if (keep)
                        notes.Add((index, NoteSourceText.Decode(current.ToString().TrimEnd()), null, bars));
                    justClosed = keep;
                    index++;
                    inNote = false;
                }
                else if (keep)
                {
                    current.Append(line).Append('\n');
                }
                continue;
            }

            if (justClosed && line.StartsWith("'"))
                notes[^1] = notes[^1] with { Comment = line.ToString() };
            justClosed = false;

            var trimmed = line.TrimStart();
            if (!IsNoteOpener(trimmed))
                continue;
            if (trimmed.StartsWith(StepBarPlantUml.LegacyPrefix) || trimmed.StartsWith(StepBarPlantUml.RichPrefix))
                bars++;

            keep = wanted is null || wanted(trimmed);

            // A colon anywhere on the directive line marks PlantUML's one-line form (the rule the
            // browser render script and the search normalizer use): its text follows a spaced
            // " : ", while a step-delimiter bar's unspaced colon (#black:<color:white>…, or the
            // styled body form's ">>: ") is a bar, not a payload note — it must neither be
            // extracted nor flip the reader into note mode and swallow the notes after it.
            // A directive line without any colon is a block note running to `end note`.
            if (trimmed.Contains(':'))
            {
                var colon = trimmed.IndexOf(" : ", StringComparison.Ordinal);
                if (colon >= 0)
                {
                    if (keep)
                        notes.Add((index, NoteSourceText.Decode(trimmed[(colon + 3)..].Trim().ToString()), null, bars));
                    index++;
                }
                continue;
            }

            inNote = true;
            current.Clear();
        }

        return notes;
    }

    /// <summary>A line the engine reads as the end of a block note, in every spelling it accepts.</summary>
    [GeneratedRegex(@"^\s*end\s*[rh]?note\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex NoteTerminator();

    /// <summary>
    /// A note directive line: <c>note</c>/<c>hnote</c>/<c>rnote</c> followed by a space or an inline
    /// stereotype — the event notes Kronikol emits open with <c>note&lt;&lt;eventNote&gt;&gt; right</c>,
    /// no space after <c>note</c>, which a bare <c>StartsWith("note ")</c> misses.
    /// </summary>
    private static bool IsNoteOpener(ReadOnlySpan<char> trimmed)
    {
        var i = 0;
        if (i < trimmed.Length && (trimmed[i] == 'h' || trimmed[i] == 'r'))
            i++;
        if (!trimmed[i..].StartsWith("note", StringComparison.Ordinal))
            return false;
        i += 4;
        return i < trimmed.Length && (trimmed[i] == ' ' || trimmed[i] == '<');
    }
}
