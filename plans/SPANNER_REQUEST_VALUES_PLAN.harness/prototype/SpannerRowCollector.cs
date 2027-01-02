using System.Globalization;
using Google.Cloud.Spanner.V1;
using Google.Protobuf.WellKnownTypes;

namespace Kronikol.Extensions.Spanner;

/// <summary>
/// The rows of a streamed answer, read message by message as each arrives. A value too large for one message is split
/// (<c>chunked_value</c>), and the client joins the pieces inside the first message's own object, so the pieces are joined
/// here on a copy: joined later from the messages kept, the client's join would be in them already and the tail would be
/// written twice; joined in place, the application would read it twice. Only the rows a note may show are kept.
/// PROTOTYPE of plans/SPANNER_REQUEST_VALUES_PLAN.md R2.
/// </summary>
internal sealed class SpannerRowCollector(int maxRows)
{
    private readonly int _maxRows = Math.Max(0, maxRows);
    private readonly List<ListValue> _kept = [];
    private IReadOnlyList<string> _columns = [];
    private ListValue _row = new();
    private int _column;
    private Value? _split;
    private ResultSetStats? _stats;
    private bool _any;

    /// <summary>The rows complete so far.</summary>
    internal long Rows { get; private set; }

    internal void Add(PartialResultSet message)
    {
        _any = true;
        if (message.Metadata?.RowType is { } type)
            _columns = type.Fields.Select(field => field.Name).ToArray();
        _stats = message.Stats ?? _stats;
        if (_columns.Count == 0)
            return;

        for (var i = 0; i < message.Values.Count; i++)
        {
            var shown = Rows < _maxRows;
            var value = message.Values[i];
            if (_split is not null && shown)
                Join(_split, value);
            var continued = i == message.Values.Count - 1 && message.ChunkedValue;
            if (continued)
            {
                _split ??= shown ? value.Clone() : new Value();
                continue;
            }

            if (shown)
                _row.Values.Add(_split ?? value);
            _split = null;
            if (++_column < _columns.Count)
                continue;
            _column = 0;
            Rows++;
            if (shown)
            {
                _kept.Add(_row);
                _row = new ListValue();
            }
        }
    }

    internal string? Format(SpannerResponseDetail detail)
    {
        // A stream of another kind (BatchWrite's), or one left before its first message, has no note, as today.
        if (!_any)
            return null;
        // A DML statement answers no columns, and its count in the stats of its last message; it read "0 rows".
        if (_columns.Count == 0)
            return _stats?.RowCountCase switch
            {
                ResultSetStats.RowCountOneofCase.RowCountExact => $"{_stats.RowCountExact.ToString(CultureInfo.InvariantCulture)} rows affected",
                ResultSetStats.RowCountOneofCase.RowCountLowerBound => $"at least {_stats.RowCountLowerBound.ToString(CultureInfo.InvariantCulture)} rows affected",
                _ => "0 rows"
            };

        var label = Rows == 1 ? "1 row" : $"{Rows.ToString(CultureInfo.InvariantCulture)} rows";
        if (detail == SpannerResponseDetail.RowCountOnly)
            return label;
        var names = _columns.Count <= 20 ? string.Join(", ", _columns) : $"{string.Join(", ", _columns.Take(20))} ... (+{_columns.Count - 20} more)";
        var head = $"{label} [{names}]";
        if (detail == SpannerResponseDetail.RowCountAndColumns || _maxRows == 0)
            return head;
        var note = head + string.Concat(_kept.Select(row => "\n" + SpannerValueText.Row(row, _columns)));
        return Rows > _maxRows ? note + $"\n... ({Rows - _maxRows} more)" : note;
    }

    // The protocol's rules (PartialResultSet.values): text joins text, a list joins a list and its last element the other's
    // first where both can be split, an object joins an object field by field.
    internal static void Join(Value first, Value next)
    {
        switch (first.KindCase)
        {
            case Value.KindOneofCase.StringValue when next.KindCase == Value.KindOneofCase.StringValue:
                first.StringValue += next.StringValue;
                break;
            case Value.KindOneofCase.ListValue when next.KindCase == Value.KindOneofCase.ListValue:
                var items = next.ListValue.Values;
                var from = 0;
                if (first.ListValue.Values.Count > 0 && items.Count > 0
                    && first.ListValue.Values[^1].KindCase is Value.KindOneofCase.StringValue or Value.KindOneofCase.ListValue or Value.KindOneofCase.StructValue)
                    Join(first.ListValue.Values[^1], items[from++]);
                for (; from < items.Count; from++)
                    first.ListValue.Values.Add(items[from].Clone());
                break;
            case Value.KindOneofCase.StructValue when next.KindCase == Value.KindOneofCase.StructValue:
                foreach (var (name, value) in next.StructValue.Fields)
                    if (first.StructValue.Fields.TryGetValue(name, out var field)) Join(field, value);
                    else first.StructValue.Fields[name] = value.Clone();
                break;
        }
    }
}
