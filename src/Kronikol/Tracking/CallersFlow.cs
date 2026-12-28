using Microsoft.AspNetCore.Http;

namespace Kronikol.Tracking;

/// <summary>
/// The flow some work was asked for in, taken there and given to the flow that does the work. A library may run what it is handed
/// on a work item of its own, without its caller's execution context, by which Kronikol knows whose call it sees (#214).
/// </summary>
/// <remarks>
/// <para>What is given is Kronikol's own: every <see cref="FlowValue{T}"/>, and what the request the caller was serving says in
/// its tracking headers. The application's code finds there what it finds in production, no <c>HttpContext</c>, no
/// <c>Activity</c> and no ambient value of its own, so code that wrongly reads one fails in a test too.</para>
/// <para>Work that did run on its caller's flow is given it too: it has the values, and gains the request for the part of it
/// that can come after the request.</para>
/// <para>The work has two parts. What the caller waits for (<see cref="Do{T}"/>), the code it handed over and what the library
/// reads for it, is recorded as it would be on the caller's own flow, whatever it starts and however long that lives. The rest is
/// the library's own, such as what a cache writes once it has answered.</para>
/// </remarks>
internal sealed class CallersFlow
{
    private static readonly AsyncLocal<Place?> Given = new();

    private readonly ExecutionContext? _context;
    private readonly Place? _outer;

    // Where a suite's lookups are asked; null where the work is, which inherited what they read.
    private ExecutionContext? _lookups;

    // Whose the work was when it began.
    private Naming _named;

    private CallersFlow(IHttpContextAccessor? accessor)
    {
        // Null when the caller has stopped its context from flowing: it has nothing to give then.
        _context = ExecutionContext.Capture();
        _outer = Given.Value;
        Request = ServedRequest.Of(accessor);
    }

    /// <summary>The flow this one was given; null in a flow that has only its own.</summary>
    public static CallersFlow? Current => Given.Value?.Flow;

    /// <summary>The request the caller was serving, read while it was; see <see cref="RequestSeenBy"/> for who sees it.</summary>
    public ServedRequest? Request { get; }

    /// <summary>Takes the current flow, for work it is about to ask for.</summary>
    public static CallersFlow Capture(IHttpContextAccessor? accessor) => new(accessor);

    /// <summary>
    /// Gives this to the current flow, where the work begins. The caller must not be an async method of its own: what one sets
    /// in its flow is undone when it returns.
    /// </summary>
    public void Resume()
    {
        if (_context is null || ReferenceEquals(Current, this))
            return;

        var inherited = ReferenceEquals(ExecutionContext.Capture(), _context);
        if (!inherited)
            FlowValue.GiveAllOf(_context);
        // A caller that was itself given a flow cannot answer a lookup either: the first one can.
        _lookups = _outer?.Flow._lookups ?? (inherited ? null : _context);
        _named = Naming.Now;
        Given.Value = new Place(this, InTheCallersPart: false);
    }

    /// <summary>
    /// Runs what the caller waits for, in the flow that was given the caller's. It returns once that has started, and the rest of
    /// the work is the library's own again.
    /// </summary>
    public static T Do<T>(Func<T> work)
    {
        if (Given.Value is not { } place)
            return work();

        Given.Value = place with { InTheCallersPart = true };
        try
        {
            return work();
        }
        finally
        {
            Given.Value = place;
        }
    }

    /// <summary>Gives the caller its own flow back, where the work ran on that after all.</summary>
    public void Leave()
    {
        if (ReferenceEquals(Current, this))
            Given.Value = _outer;
    }

    /// <summary>
    /// What a lookup the suite gave Kronikol answers: the running test, its id, the type of its step. A test framework knows them
    /// by the context it runs the test in, so work that did not inherit that context has the lookup asked in its caller's.
    /// </summary>
    public static T Ask<T>(Func<T> lookup)
    {
        if (Given.Value is not { Flow._lookups: { } context } place)
            return lookup();

        var answer = default(T)!;
        ExecutionContext.Run(context, _ =>
        {
            // A lookup may read the request first (TestInfoResolver.CreateHttpFallbackFetcher), and has to know whose work asks.
            Given.Value = place;
            answer = lookup();
        }, null);
        return answer;
    }

    /// <summary>
    /// The request the caller was serving, for a flow that serves none itself. While it is served all of the work sees it, before
    /// any scope the work begins, as the caller's own flow does. Once it has ended only the library's own part still does, as that
    /// can come after it by design: a cache answers its caller and then writes its distributed cache. What the caller waits for can
    /// start something that lives on, and that must not be the request's for the rest of the run.
    /// </summary>
    public static ServedRequest? RequestSeenBy(IHttpContextAccessor accessor)
    {
        if (Given.Value is not { Flow: { Request: { } request } flow } place)
            return null;

        // Nor is the library's own part the request's any more where something in it has said whose it is, or that it is nobody's.
        var isStillTheWork = !place.InTheCallersPart && flow._named == Naming.Now;
        return isStillTheWork || StillServed(accessor) ? request : null;
    }

    private static bool StillServed(IHttpContextAccessor accessor)
    {
        try
        {
            return Ask(() => accessor.HttpContext) is not null;
        }
        catch
        {
            // As in ServedRequest.Of: what cannot be read serves nothing.
            return false;
        }
    }

    /// <summary>Where a flow that was given this is in the work.</summary>
    private sealed record Place(CallersFlow Flow, bool InTheCallersPart);

    /// <summary>Whose a flow says it is: what a scope, a message or a detachment sets, each anew.</summary>
    private readonly record struct Naming(object? Scope, DetachedFlow? Detachment, (string Name, string Id)? Scenario)
    {
        public static Naming Now => new(TestIdentityScope.Mark, TestIdentityScope.CurrentFlow, TestIdentityScope.Current);
    }
}
