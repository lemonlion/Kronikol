using System.Globalization;
using System.Text;
using Google.Cloud.Spanner.V1;
using Google.Protobuf.WellKnownTypes;
using Kronikol.Sql;

namespace Kronikol.Extensions.Spanner;

/// <summary>
/// Reads the rows of a streamed answer, message by message as each arrives, and keeps what a note may show of them: how many there were, and the
/// first <paramref name="maxRows"/> as a note has them (#203, plans/SPANNER_REQUEST_VALUES_PLAN.md 5.6).
/// </summary>
/// <remarks>
/// A value too large for one message comes in pieces (<c>chunked_value</c>), which are joined here, when they arrive and on a copy. The client
/// joins them as well, within the first message's own object, which is the one handed on here: joined later from the messages kept, the tail of the
/// value would be in it twice, and joined in place the application would read it twice. A stream that broke off is read on by another call, which
/// begins wherever the first one got to, within a row or a value (<paramref name="resumed"/>): its values are counted and not laid out.
/// </remarks>
internal class SpannerRowCollector(int maxRows, bool resumed = false)
{
    private readonly int _maxRows = Math.Max(0, maxRows);
    private readonly List<string> _kept = [];
    private readonly List<string> _row = [];
    private IReadOnlyList<string>? _columns;
    private int _column;
    private Pieces? _split;
    private ResultSetStats? _stats;
    private bool _any;
    private long _rows, _values;

    internal virtual void Add(PartialResultSet message)
    {
        _any = true;
        _stats = message.Stats ?? _stats;
        if (message.Metadata?.RowType is { } type)
            _columns = [.. type.Fields.Select(field => field.Name)];

        // A message says how many columns a row has before it brings one; without that each value is a row.
        var width = Math.Max(1, _columns?.Count ?? 1);
        for (var i = 0; i < message.Values.Count; i++)
        {
            var (value, shown, goesOn) = (message.Values[i], !resumed && _rows < _maxRows, i == message.Values.Count - 1 && message.ChunkedValue);
            // Past the rows that are shown nothing of it is kept.
            if (shown && _split is not null)
                _split.Add(value);
            else if (shown && goesOn)
                _split = new Pieces(value);
            // Counted with its last piece.
            if (goesOn)
                continue;

            _values++;
            if (shown)
                _row.Add(_split?.ToString() ?? SpannerValueText.Of(value));
            _split = null;
            if (++_column < width)
                continue;
            (_column, _rows) = (0, _rows + 1);
            if (shown)
                _kept.Add(SpannerValueText.Row(_row, _columns ?? []));
            _row.Clear();
        }
    }

    /// <summary>The note at a level of detail; null for a stream that brought no message of rows, one of another kind's or one left before its first.</summary>
    internal string? Format(SpannerResponseDetail detail)
    {
        if (!_any)
            return null;
        if (resumed && (_values > 0 || _stats is null))
            return $"{_values.ToString(CultureInfo.InvariantCulture)} value{(_values == 1 ? "" : "s")}, read on from where a stream broke off";
        if (_rows == 0 && _columns is not { Count: > 0 })
            return SpannerResponseFormatter.Changed(_stats);

        var head = SpannerResponseFormatter.Head(_rows, _columns, detail != SpannerResponseDetail.RowCountOnly);
        if (detail != SpannerResponseDetail.FullRows || _maxRows == 0)
            return head;
        var note = new StringBuilder(head);
        foreach (var row in _kept)
            note.Append('\n').Append(row);
        if (_rows > _maxRows)
            note.Append($"\n... ({_rows - _maxRows} more)");
        return note.ToString();
    }

    /// <summary>The pieces of one value, joined as they come: a text as far as a note is made of it, with how long it is, and anything else on a copy.</summary>
    private sealed class Pieces
    {
        private readonly Value? _value;
        private readonly StringBuilder? _text;
        private long _length;

        public Pieces(Value first)
        {
            if (first.KindCase != Value.KindOneofCase.StringValue)
            {
                _value = first.Clone();
                return;
            }
            _text = new StringBuilder();
            Add(first);
        }

        public void Add(Value next)
        {
            if (_value is not null)
                Join(_value, next);
            else if (next.KindCase == Value.KindOneofCase.StringValue)
            {
                _length += next.StringValue.Length;
                _text!.Append(next.StringValue.AsSpan(0, Math.Min(next.StringValue.Length, SqlRowFormatter.RedactedLength - _text.Length)));
            }
        }

        public override string ToString() => _value is not null ? SpannerValueText.Of(_value) : SpannerValueText.OfText(_text!.ToString(), _length);
    }

    /// <summary>
    /// Joins two pieces of one value as the protocol has it (<c>PartialResultSet.values</c>): text joins text, a list goes on with the next, the last
    /// element of the one and the first of the other being one where each can come in pieces, and an object goes on field by field.
    /// </summary>
    private static void Join(Value first, Value next)
    {
        if (first.KindCase != next.KindCase)
            return;
        switch (first.KindCase)
        {
            case Value.KindOneofCase.StringValue:
                first.StringValue += next.StringValue;
                break;
            case Value.KindOneofCase.ListValue:
                var (items, more) = (first.ListValue.Values, next.ListValue.Values);
                var joined = items.Count > 0 && more.Count > 0 && items[^1].KindCase == more[0].KindCase
                             && items[^1].KindCase is Value.KindOneofCase.StringValue or Value.KindOneofCase.ListValue or Value.KindOneofCase.StructValue;
                if (joined)
                    Join(items[^1], more[0]);
                items.AddRange(more.Skip(joined ? 1 : 0).Select(item => item.Clone()));
                break;
            case Value.KindOneofCase.StructValue:
                foreach (var (name, value) in next.StructValue.Fields)
                    if (first.StructValue.Fields.TryGetValue(name, out var held))
                        Join(held, value);
                    else
                        first.StructValue.Fields[name] = value.Clone();
                break;
        }
    }
}
