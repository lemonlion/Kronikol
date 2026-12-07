using System.Text;

namespace Kronikol.Reports.Merge;

/// <summary>
/// Text in, UTF-8 out, a block at a time: the two ways the merge's reader turns what it was given into the UTF-8 its walker
/// reads, without ever holding the whole text (plans/LARGE_SHARDS_MERGE_PLAN.md 5.3).
/// </summary>
internal static class Utf8TextStreams
{
    private const int CharBlock = 32 * 1024;

    /// <summary>
    /// Text encoded to UTF-8. A lone surrogate is refused as <see cref="System.Text.Json.JsonDocument.Parse(string, System.Text.Json.JsonDocumentOptions)"/>
    /// refuses it, with its <see cref="ArgumentException"/> and message, and a leading U+FEFF is kept, so the walker refuses it
    /// as that parse did.
    /// </summary>
    public static Stream Encode(TextReader text) => new EncodingStream(text);

    /// <summary>
    /// Decoded report bytes as <see cref="StreamReader"/> read them until 5.35.0: each sequence that is not UTF-8 replaced with
    /// U+FFFD, one for each maximal bad part, and a leading byte order mark dropped. The walker then sees the text that string
    /// held, so a shard a third party wrote reads as it did: it is the same reader, with the same encoding (whose preamble is
    /// what makes it skip the mark), a block at a time instead of <see cref="StreamReader.ReadToEnd"/>.
    /// </summary>
    /// <param name="utf8">The decoded bytes.</param>
    /// <param name="file">The file they are decoded from, which a decoder leaves open for its owner: closed with the stream.</param>
    public static Stream Sanitize(Stream utf8, Stream file) => new EncodingStream(new StreamReader(utf8, Encoding.UTF8,
        detectEncodingFromByteOrderMarks: false, bufferSize: CharBlock), file);

    /// <summary>A file that starts with a UTF-16 or UTF-32 mark, decoded by its mark as <see cref="File.ReadAllText(string)"/> decoded it.</summary>
    public static Stream FromMarkedText(Stream file) => new EncodingStream(new StreamReader(file, Encoding.UTF8,
        detectEncodingFromByteOrderMarks: true, bufferSize: CharBlock));

    private sealed class EncodingStream(TextReader text, IDisposable? owned = null) : Stream
    {
        private readonly Encoder _encoder = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetEncoder();
        private readonly char[] _chars = new char[CharBlock];
        private readonly byte[] _bytes = new byte[CharBlock * 3 + 4];
        private int _charStart;
        private int _charEnd;
        private int _byteStart;
        private int _byteEnd;
        private bool _textDone;
        private bool _flushed;

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            while (_byteStart == _byteEnd)
            {
                if (_flushed)
                    return 0;
                Encode();
            }

            var n = Math.Min(buffer.Length, _byteEnd - _byteStart);
            _bytes.AsSpan(_byteStart, n).CopyTo(buffer);
            _byteStart += n;
            return n;
        }

        private void Encode()
        {
            if (_charStart == _charEnd && !_textDone)
            {
                _charStart = 0;
                _charEnd = text.Read(_chars, 0, _chars.Length);
                if (_charEnd == 0)
                    _textDone = true;
            }

            try
            {
                _encoder.Convert(_chars, _charStart, _charEnd - _charStart, _bytes, 0, _bytes.Length, flush: _textDone,
                    out var charsUsed, out var bytesUsed, out var completed);
                _charStart += charsUsed;
                _byteStart = 0;
                _byteEnd = bytesUsed;
                if (_textDone && completed && _charStart == _charEnd)
                    _flushed = true;
            }
            catch (EncoderFallbackException e)
            {
                // What JsonDocument.Parse(string) throws for the same text, so a caller of Parse sees what it always saw.
                throw new ArgumentException("Cannot transcode invalid UTF-16 string to UTF-8 JSON text.", e);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                text.Dispose();
                owned?.Dispose();
            }
            base.Dispose(disposing);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
