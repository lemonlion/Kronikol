using Microsoft.AspNetCore.Http;

namespace Kronikol.Tracking;

/// <summary>
/// Reads test tracking context from HTTP request headers, enabling code running on the
/// WebApplicationFactory server thread to obtain the test name and ID that was propagated
/// by <see cref="TestTrackingMessageHandler"/>, or by the gRPC package's <c>GrpcTrackingInterceptor</c>.
/// </summary>
public static class TestTrackingServerBridge
{
    /// <summary>
    /// Reads test name and ID from the current HTTP request headers, decoded: Kronikol sends a value that is not
    /// plain printable ASCII (or that begins or ends with a space) in the RFC 8187 form <c>UTF-8''</c> followed by
    /// its percent-encoded UTF-8 bytes, and this returns the value as the test named it.
    /// Returns null if no test context headers are present (e.g. outside a request). In what a request's <c>HybridCache</c> fetch
    /// calls, which may run on a flow with no <c>HttpContext</c>, it returns what that request's headers say.
    /// </summary>
    public static (string Name, string Id)? GetCurrentTestInfo(IHttpContextAccessor httpContextAccessor) =>
        ServedRequest.Of(httpContextAccessor)?.Scenario is { Name.Length: > 0, Id.Length: > 0 } scenario ? scenario : null;
}
