using Kronikol.Constants;
using Microsoft.AspNetCore.Http;

namespace Kronikol.Tracking;

/// <summary>What the request a flow serves says in its tracking headers.</summary>
/// <param name="Scenario">The scenario the request is made for, decoded; null when it names none.</param>
/// <param name="TraceHeader">The trace header as it was sent; null when there is none.</param>
internal sealed record ServedRequest((string Name, string Id)? Scenario, string? TraceHeader)
{
    /// <summary>The request's Kronikol trace id; null when another tool wrote the header in some other form.</summary>
    public Guid? Trace => Guid.TryParse(TraceHeader, out var trace) ? trace : null;

    /// <summary>
    /// The request the current flow serves, as <paramref name="accessor"/> sees it; in work that was given its caller's flow and
    /// serves none of its own, the one its caller was serving (<see cref="CallersFlow.RequestSeenBy"/>). Null when there is
    /// neither, and for a tracker given no accessor, which does not see the request in the request's own flow either.
    /// </summary>
    public static ServedRequest? Of(IHttpContextAccessor? accessor)
    {
        if (accessor is null)
            return null;

        try
        {
            if (accessor.HttpContext is { } context)
                return Read(context.Request.Headers);
        }
        catch
        {
            // Reading the HttpContext can fail in edge cases, such as a request that ends meanwhile. The call is still made.
        }

        return CallersFlow.RequestSeenBy(accessor);
    }

    public static ServedRequest Read(IHeaderDictionary headers)
    {
        var name = First(headers, TestTrackingHttpHeaders.CurrentTestNameHeader);
        var id = First(headers, TestTrackingHttpHeaders.CurrentTestIdHeader);
        return new ServedRequest(
            name is not null && id is not null ? (TrackingHeaderValue.Decode(name), TrackingHeaderValue.Decode(id)) : null,
            First(headers, TestTrackingHttpHeaders.TraceIdHeader));
    }

    private static string? First(IHeaderDictionary headers, string name) =>
        headers.TryGetValue(name, out var values) && values.Count > 0 ? values[0] : null;
}
