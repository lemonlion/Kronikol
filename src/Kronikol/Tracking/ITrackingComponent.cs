namespace Kronikol.Tracking;

/// <summary>
/// Implemented by the tracking handlers, interceptors and wrappers a suite puts on its clients, so the run can say what each
/// one saw. One nothing went through is a fact and no fault: a client no scenario uses looks the same.
/// </summary>
public interface ITrackingComponent
{
    /// <summary>
    /// Human-readable name shown in diagnostic messages (e.g. "SqlTrackingInterceptor", "CosmosDB handler").
    /// </summary>
    string ComponentName { get; }

    /// <summary>
    /// True once the component has processed at least one request/command.
    /// </summary>
    bool WasInvoked { get; }

    /// <summary>
    /// Number of requests or commands processed so far, those its options told it not to record among them.
    /// </summary>
    int InvocationCount { get; }

    /// <summary>
    /// <c>true</c> when this component holds an <c>IHttpContextAccessor</c>, which lets it attribute a call made in a
    /// host to the test whose request the host is serving, read from that request's identity headers. <c>false</c>
    /// when it holds none, and for every component that does not take one (the default). It says only that an
    /// accessor is held: a test-side client given a host's accessor reads <c>true</c> though no request is current
    /// where it runs, and resolves its identity from the test framework as one without an accessor does.
    /// The diagnostic page's HttpContextAccessor column counts the instances of each component that read <c>true</c>, and shows
    /// <c>—</c> for a component that leaves this member to the interface, which is right for one that needs no accessor.
    /// </summary>
    bool HasHttpContextAccessor => false;
}
