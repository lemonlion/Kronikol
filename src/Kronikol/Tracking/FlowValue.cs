namespace Kronikol.Tracking;

/// <summary>
/// A value of Kronikol's own that follows a flow of execution, as an <see cref="AsyncLocal{T}"/> does, and is listed, so that
/// work done on a flow that did not inherit its caller's can be given every one of them (<see cref="CallersFlow"/>), one added
/// later with the rest.
/// </summary>
/// <remarks>
/// For what says whose work a flow does. What belongs to writing a report, or to Kronikol's own tests, stays an
/// <see cref="AsyncLocal{T}"/>: <c>CallersFlowTests</c> names each of those with its reason.
/// </remarks>
internal sealed class FlowValue<T> : FlowValue
{
    private readonly AsyncLocal<T> _slot = new();

    public T Value
    {
        get => _slot.Value!;
        set => _slot.Value = value;
    }

    private protected override object? Read() => _slot.Value;

    private protected override void Give(object? value)
    {
        // Each change copies the flow's context, so only what differs is set.
        if (!EqualityComparer<T>.Default.Equals(_slot.Value, (T)value!))
            _slot.Value = (T)value!;
    }
}

/// <summary>Every <see cref="FlowValue{T}"/>, whatever it holds.</summary>
internal abstract class FlowValue
{
    private static readonly Lock Listing = new();
    private static FlowValue[] _all = [];

    // Listed when the class that declares it is first touched, which is before any flow can have set it.
    private protected FlowValue()
    {
        lock (Listing)
            _all = [.. _all, this];
    }

    private protected abstract object? Read();

    private protected abstract void Give(object? value);

    /// <summary>Gives the current flow every value a flow of <paramref name="context"/> has.</summary>
    public static void GiveAllOf(ExecutionContext context)
    {
        var all = Volatile.Read(ref _all);
        var values = new object?[all.Length];
        ExecutionContext.Run(context, _ =>
        {
            for (var i = 0; i < all.Length; i++)
                values[i] = all[i].Read();
        }, null);

        for (var i = 0; i < all.Length; i++)
            all[i].Give(values[i]);
    }
}
