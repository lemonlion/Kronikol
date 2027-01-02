namespace Kronikol.History;

/// <summary>
/// One call as the history templater takes it in, before any rule: what every kept rule makes a call line from
/// (<see cref="InteractionShape.Calls(IReadOnlyList{HistoryRawCall}, HistoryShapeRules?, int, StatementHeads?)"/>). The
/// fragment of a run that read no ledger and has patterns of the consumer's carries the run's, so <c>history record</c>,
/// which has the ledger, fingerprints the run under the patterns its suite's lines were made under, as a run that reads its
/// ledger does from its logs (plans/CALL_OPERATION_AND_ORIGIN_PLAN.md 4.8, Q18). The ledger never holds one.
/// </summary>
/// <param name="Caller">Who made the call.</param>
/// <param name="Service">What was called.</param>
/// <param name="Method">The verb.</param>
/// <param name="Path">The path the operation key templates, untemplated (<see cref="CallOperation.PathOf"/>, with the query).</param>
/// <param name="Operation">A GraphQL request's operation, or <c>batch</c>; null for any other call.</param>
/// <param name="Head">A statement-shaped call's statement, its first line as the key templates it; null for any other call.</param>
/// <param name="Status">The response's status code or text, or null when no response was captured.</param>
internal sealed record HistoryRawCall(string Caller, string Service, string Method, string Path, string? Operation, string? Head, string? Status)
{
    /// <summary>The statement as rule 13 reads it, a marker for each value in it (<see cref="StatementReading"/>), when that differs from <see cref="Head"/>.</summary>
    public string? Head13 { get; init; }

    /// <summary>The label rule 13 reads, without what some trackers put behind the operation (<see cref="StatementReading.Label"/>), when that differs from <see cref="Method"/>.</summary>
    public string? Method13 { get; init; }

    /// <summary>Whether <see cref="Head"/> can hold what the test sent, where <see cref="Head13"/> has a marker.</summary>
    public bool Tells12 { get; init; }

    /// <summary>The same of the first line rules 6 and 7 read (<see cref="Head7"/>).</summary>
    public bool Tells7 { get; init; }

    /// <summary>Whether it is a user action, which rule 13 reads as no call and the older ones keyed by its label.</summary>
    public bool UserAction { get; init; }

    /// <summary>The callee as rule 6 named it, when that differs: a host named by its address was <c>localhost:{port}</c>.</summary>
    public string? Service6 { get; init; }

    /// <summary>The verb as rules 6 and 7 read it, when that differs (<see cref="Tracking.RequestResponseLog.RecordedBefore8"/>).</summary>
    public string? Method7 { get; init; }

    /// <summary>The escaped path and query rules 6 and 7 template, when that differs from <see cref="Path"/>.</summary>
    public string? Path7 { get; init; }

    /// <summary>The statement's first line as rules 6 and 7 read it, when that differs from <see cref="Head"/>.</summary>
    public string? Head7 { get; init; }

    /// <summary>Whether rules 6 and 7 read no call here: its tracker did not record it before 8.</summary>
    public bool Absent7 { get; init; }

    /// <summary>The verb as rule 8 read it, when that differs (<see cref="Tracking.RequestResponseLog.RecordedBefore9"/>).</summary>
    public string? Method8 { get; init; }

    /// <summary>The untemplated path and query rule 8 keys, when that differs from <see cref="Path"/>.</summary>
    public string? Path8 { get; init; }

    /// <summary>Whether rule 8 reads no call here: its tracker did not record it before 9.</summary>
    public bool Absent8 { get; init; }

    /// <summary>Whether rules 6 to 8 read no response here: its tracker recorded none before 9, as for a send that threw.</summary>
    public bool Unanswered8 { get; init; }

    /// <summary>The verb as rule 9 read it, when that differs (<see cref="Tracking.RequestResponseLog.RecordedBefore10"/>).</summary>
    public string? Method9 { get; init; }

    /// <summary>The untemplated path and query rule 9 keys, when that differs from <see cref="Path"/>.</summary>
    public string? Path9 { get; init; }

    /// <summary>Whether rule 9 reads no call here: its tracker did not record it before 10.</summary>
    public bool Absent9 { get; init; }

    /// <summary>Whether rule 9 reads no response here: its tracker recorded none before 10, as for a send that threw.</summary>
    public bool Unanswered9 { get; init; }

    /// <summary>The verb as rule 10 read it, when that differs (<see cref="Tracking.RequestResponseLog.RecordedBefore11"/>).</summary>
    public string? Method10 { get; init; }

    /// <summary>The untemplated path and query rule 10 keys, when that differs from <see cref="Path"/>.</summary>
    public string? Path10 { get; init; }

    /// <summary>Whether rule 10 reads no call here: its tracker did not record it before 11.</summary>
    public bool Absent10 { get; init; }

    /// <summary>Whether rule 10 reads no response here: its tracker recorded none before 11, as for a send that threw.</summary>
    public bool Unanswered10 { get; init; }

    /// <summary>Whether rule 11 reads no call here: it was not recorded under this test before 12 (<see cref="Tracking.RequestResponseLog.RecordedBefore12"/>).</summary>
    public bool Absent11 { get; init; }

    /// <summary>Whether rule 11 reads no response here: its tracker recorded none before 12, or one with no status, as for a call that threw.</summary>
    public bool Unanswered11 { get; init; }

    /// <summary>
    /// The response's status as rules 6 to 11 read it, when that differs from <see cref="Status"/>: its tracker answered the call
    /// with another before 12, a failure read as a success or a status the tracker made up.
    /// </summary>
    public string? Status11 { get; init; }

    /// <summary>
    /// The whole call as rules 6 to 13 read it, when its tracker recorded it otherwise before 14 (<see cref="Tracking.RequestResponseLog.RecordedBefore14"/>):
    /// with another label or address, with no statement, or with no status. Those rules make their line from it and not from this call.
    /// </summary>
    public HistoryRawCall? Before14 { get; init; }

    /// <summary>Whether rules 6 to 13 read no call here: its tracker did not record it before 14.</summary>
    public bool Absent13 { get; init; }
}

/// <summary>
/// A run's raw calls (<see cref="HistoryRawCall"/>): each distinct one once, and each roster position's calls, in the
/// order they were made, as indices into them.
/// </summary>
/// <param name="Calls">The distinct calls.</param>
/// <param name="Order">Each position's calls, in request order.</param>
internal sealed record HistoryRawCalls(IReadOnlyList<HistoryRawCall> Calls, IReadOnlyList<IReadOnlyList<int>> Order)
{
    /// <summary>The calls of the scenario at <paramref name="position"/>, in the order it made them.</summary>
    public IReadOnlyList<HistoryRawCall> At(int position) =>
        position >= 0 && position < Order.Count ? Order[position].Select(i => Calls[i]).ToArray() : [];

    /// <summary>Each position's calls (one list per position), each distinct call held once.</summary>
    public static HistoryRawCalls Create(IReadOnlyList<IReadOnlyList<HistoryRawCall>> positions)
    {
        ArgumentNullException.ThrowIfNull(positions);
        var calls = new List<HistoryRawCall>();
        var index = new Dictionary<HistoryRawCall, int>();
        var order = new IReadOnlyList<int>[positions.Count];
        for (var p = 0; p < positions.Count; p++)
        {
            var at = new int[positions[p].Count];
            for (var i = 0; i < at.Length; i++)
            {
                var call = positions[p][i];
                if (!index.TryGetValue(call, out var found))
                {
                    found = calls.Count;
                    index[call] = found;
                    calls.Add(call);
                }
                at[i] = found;
            }
            order[p] = at;
        }
        return new HistoryRawCalls(calls, order);
    }
}
