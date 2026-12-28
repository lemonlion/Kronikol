using System.Text.Json;
using Kronikol.Compression;

namespace Kronikol.Reports.Merge;

/// <summary>What a file a sweep found holds, as far as a merge has to know (#154).</summary>
internal enum SweptContent
{
    /// <summary>A report, whole or damaged, or a file that may be one and cannot be read to tell.</summary>
    Report,

    /// <summary>JSON of another kind.</summary>
    SomethingElse,

    /// <summary>No JSON, from its first value on: empty, a page, a log. What it was meant to be is not known.</summary>
    NoJson,
}

public static partial class MergeableReportReader
{
    /// <summary>
    /// A settings file may hold comments, and any file may be nested deeper than a report is: both are JSON all the same, which
    /// is told from a file that was damaged.
    /// </summary>
    private static readonly JsonReaderOptions SweepOptions = new() { MaxDepth = int.MaxValue, CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>
    /// What the file a sweep found at <paramref name="path"/> holds, by what is in it and never by its name.
    /// </summary>
    /// <remarks>
    /// <para>A report's root names <c>mergeableFormatVersion</c>, which every shard Kronikol wrote has among its first three keys,
    /// so one that was cut short is still known and fails the merge rather than drop out of it. Or its root has <c>features</c>
    /// beside a version or <c>componentRelationships</c>: a report without the mergeable data, a shard made by hand or by another
    /// tool or by one that sorts keys, and whatever else <see cref="Gates"/> has ever let in, so that a sweep leaves out no file
    /// the reader has something to say about. <c>features</c> alone will not do, as the specifications file has them, nor a
    /// version alone, as a run's manifest states one.</para>
    /// <para>It answers a report from its first keys. A file that is none is read to the end of its first value, or to its first
    /// syntax error, a token at a time. A file that cannot be opened throws: what it holds is not known.</para>
    /// </remarks>
    internal static SweptContent WhatItHolds(string path)
    {
        try
        {
            using var stream = OpenJson(path, out _);
            return WhatTheJsonHolds(stream);
        }
        catch (ReportDecodeException)
        {
            return OfAFileThatDoesNotDecode(path);
        }
    }

    private static SweptContent WhatTheJsonHolds(Stream json)
    {
        try
        {
            using var window = new JsonWindow(json);
            var reader = window.Start(SweepOptions);
            if (!window.Read(ref reader))
                return SweptContent.NoJson;
            // A report is an object, so a list is none however it goes on. A text or a number has to be all there is: an error
            // page may begin with one, as "404 Not Found" does.
            if (reader.TokenType == JsonTokenType.StartArray)
                return SweptContent.SomethingElse;
            if (reader.TokenType != JsonTokenType.StartObject)
                return window.Read(ref reader) ? SweptContent.NoJson : SweptContent.SomethingElse;

            bool version = false, features = false, relationships = false;
            while (true)
            {
                window.ReadToken(ref reader);
                if (reader.TokenType == JsonTokenType.EndObject)
                    return SweptContent.SomethingElse;

                if (reader.ValueTextEquals("mergeableFormatVersion"u8))
                    return SweptContent.Report;

                version |= reader.ValueTextEquals("formatVersion"u8) || reader.ValueTextEquals("kronikolVersion"u8);
                features |= reader.ValueTextEquals("features"u8);
                relationships |= reader.ValueTextEquals("componentRelationships"u8);
                if (features && (version || relationships))
                    return SweptContent.Report;

                window.SkipValue(ref reader);
            }
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            return SweptContent.NoJson;
        }
    }

    /// <summary>What a file holds that is compressed and damaged, or begins as no report does: with a list, a comment, a page.</summary>
    private static SweptContent OfAFileThatDoesNotDecode(string path)
    {
        using var file = File.OpenRead(path);
        Span<byte> head = stackalloc byte[4];
        head = head[..file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)];
        // Compressed, and damaged or from a newer Kronikol: only the reader can say which.
        if (ReportFileFormat.IsCompressed(head))
            return SweptContent.Report;

        file.Position = 0;
        using var text = Utf8TextStreams.Sanitize(file, file);
        return WhatTheJsonHolds(text);
    }

    /// <summary>
    /// Opens the JSON the file at <paramref name="path"/> holds, decoded, and says what form the file is in: the one way in for
    /// <see cref="ReadFile"/> and <see cref="WhatItHolds"/>, so neither knows a file the other does not.
    /// </summary>
    private static Stream OpenJson(string path, out ReportForm form)
    {
        var file = File.OpenRead(path);
        try
        {
            // A UTF-16 or UTF-32 file, which File.ReadAllText read before 4.30.0, still reads as text decoded by its mark.
            Span<byte> head = stackalloc byte[2];
            if (file.ReadAtLeast(head, 2, throwOnEndOfStream: false) == 2 && (head[0], head[1]) is (0xFF, 0xFE) or (0xFE, 0xFF))
            {
                file.Position = 0;
                form = ReportForm.Json;
                return Utf8TextStreams.FromMarkedText(file);
            }
            file.Position = 0;

            var content = ReportFileFormat.Open(file);
            form = content.Form;
            return Utf8TextStreams.Sanitize(content.Stream, file);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }
}
