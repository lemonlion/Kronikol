using System.Buffers;
using System.Globalization;
using System.Text.Json;

namespace Kronikol.Reports.Merge;

/// <summary>
/// A window over a forward-only UTF-8 JSON stream that a <see cref="Utf8JsonReader"/> walks: refilled as the reader uses it
/// up, and doubled only when one token, or one value asked for whole, does not fit, as <c>ReportScanner</c>'s window is
/// (plans/LARGE_SHARDS_MERGE_PLAN.md 5.1). A reader handed to it by <c>ref</c> may be replaced by one over the refilled
/// window, so a copy of the reader taken before a call is stale after it.
/// </summary>
/// <remarks>
/// The window starts at 128 KB and grows by doubling, worked out in <see cref="long"/> and capped at
/// <see cref="Array.MaxLength"/>, so a value larger than any array can be is refused by <see cref="Item"/>'s name rather
/// than by an <see cref="OverflowException"/> or a negative rent.
/// </remarks>
internal sealed class JsonWindow : IDisposable
{
    /// <summary>Where the window starts, as <c>ReportScanner</c>'s does.</summary>
    internal const int InitialSize = 128 * 1024;

    /// <summary>A lower cap than <see cref="Array.MaxLength"/>, for the facts that refuse an item too large to read.</summary>
    internal static readonly AsyncLocal<int?> CapForTests = new();

    private readonly Stream _stream;
    private readonly int _cap;
    private byte[] _buffer;
    private int _size;
    private int _filled;
    private bool _eof;

    public JsonWindow(Stream stream)
    {
        _stream = stream;
        _cap = CapForTests.Value ?? Array.MaxLength;
        _size = Math.Min(InitialSize, _cap);
        _buffer = ArrayPool<byte>.Shared.Rent(_size);
        HighWater = _size;
        Fill();
    }

    /// <summary>The largest the window has been, in bytes.</summary>
    public long HighWater { get; private set; }

    /// <summary>What is being read, named in the refusal of a value larger than the window may grow.</summary>
    public string Item { get; set; } = "the report";

    public Utf8JsonReader Start(JsonReaderOptions options) => new(_buffer.AsSpan(0, _filled), _eof, new JsonReaderState(options));

    /// <summary>The next token, refilling the window as often as it takes; false at the end of the stream.</summary>
    public bool Read(ref Utf8JsonReader reader)
    {
        while (!reader.Read())
        {
            if (_eof)
                return false;
            Refill(ref reader);
        }
        return true;
    }

    /// <summary>The next token, which must be there: the stream ending first is a report cut off.</summary>
    public void ReadToken(ref Utf8JsonReader reader)
    {
        if (!Read(ref reader))
            throw new JsonException("The report ends inside a value.");
    }

    /// <summary>The type of the next token, without moving the reader; <see cref="JsonTokenType.None"/> at the end of the stream.</summary>
    public JsonTokenType Peek(ref Utf8JsonReader reader)
    {
        while (true)
        {
            var copy = reader;
            if (copy.Read())
                return copy.TokenType;
            if (_eof)
                return JsonTokenType.None;
            Refill(ref reader);
        }
    }

    /// <summary>
    /// Makes sure the value after the reader's token is whole in the window, then moves the reader onto its first token, for
    /// <see cref="JsonDocument.ParseValue"/> or <see cref="JsonElement.ParseValue"/>.
    /// </summary>
    public void ReadWholeValue(ref Utf8JsonReader reader)
    {
        while (true)
        {
            var copy = reader;
            if (copy.Read() && copy.TrySkip())
                break;
            if (_eof)
                throw new JsonException("The report ends inside a value.");
            Refill(ref reader);
        }
        reader.Read();
    }

    /// <summary>
    /// Steps over the value after the reader's token one token at a time, so a value of many tokens costs time and not memory;
    /// only one token of it is ever held whole.
    /// </summary>
    public void SkipValue(ref Utf8JsonReader reader)
    {
        ReadToken(ref reader);
        if (reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray))
            return;

        var depth = 1;
        while (depth > 0)
        {
            ReadToken(ref reader);
            if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                depth++;
            else if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray)
                depth--;
        }
    }

    private void Refill(ref Utf8JsonReader reader)
    {
        var consumed = (int)reader.BytesConsumed;
        var state = reader.CurrentState;
        if (consumed > 0)
        {
            Buffer.BlockCopy(_buffer, consumed, _buffer, 0, _filled - consumed);
            _filled -= consumed;
        }
        else if (_filled == _size)
        {
            Grow();
        }

        Fill();
        reader = new Utf8JsonReader(_buffer.AsSpan(0, _filled), _eof, state);
    }

    private void Grow()
    {
        if (_size >= _cap)
            throw new FormatException(
                string.Create(CultureInfo.InvariantCulture, $"{Item} is more than {_cap:N0} bytes of JSON, more than one item can be read at once."));

        var size = (int)Math.Min((long)_size * 2, _cap);
        var bigger = ArrayPool<byte>.Shared.Rent(size);
        _buffer.AsSpan(0, _filled).CopyTo(bigger);
        ArrayPool<byte>.Shared.Return(_buffer);
        _buffer = bigger;
        _size = size;
        HighWater = Math.Max(HighWater, size);
    }

    private void Fill()
    {
        while (!_eof && _filled < _size)
        {
            var read = _stream.Read(_buffer, _filled, _size - _filled);
            if (read == 0)
                _eof = true;
            else
                _filled += read;
        }
    }

    public void Dispose() => ArrayPool<byte>.Shared.Return(_buffer);
}
