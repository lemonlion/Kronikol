using Kronikol.Tracking;

namespace Kronikol.Reports;

/// <summary>
/// The run's records, asked whether one of them is a request that a handler in front of Kronikol's answered (#198). Such a
/// handler may hand the request to another tracked client, under a longer path or a shorter one, or be a stub that writes down what
/// it answered. Then a record of the same call was made while the request was in the client.
/// </summary>
internal sealed class RecordedCalls(IEnumerable<RequestResponseLog> logs)
{
    private readonly Dictionary<string, RequestResponseLog[]> _requests = logs
        // A diagram marker is logged as a request to the root of an address of its own, and a user's click as one to the page's: neither is a call (#137).
        .Where(l => l is { Type: RequestResponseType.Request, IsDiagramMarker: false, IsUserAction: false, Uri: not null, Timestamp: not null })
        .GroupBy(l => l.TestId, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.OrderBy(l => l.Timestamp).ToArray(), StringComparer.Ordinal);

    private readonly Dictionary<RequestResponseLog, ClientEntrance.Call> _taken = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Whether a record is of <paramref name="call"/>. To be asked in the order the calls ended in. A record is of one call, as of two
    /// made at once it is one's, but for a call that was in the client while the other was: it was handed on by that one. It may be
    /// nobody's by now, where it came after its scenario had ended.
    /// </summary>
    public bool Take(ClientEntrance.Call call) => Take(call, call.TestId) || Take(call, TestIdentityScope.UnknownTestId);

    private bool Take(ClientEntrance.Call call, string testId)
    {
        if (!_requests.TryGetValue(testId, out var requests))
            return false;

        // The first that is no earlier than the call.
        var (from, to) = (0, requests.Length);
        while (from < to)
        {
            var middle = (from + to) / 2;
            (from, to) = requests[middle].Timestamp < call.From ? (middle + 1, to) : (from, middle);
        }
        for (var i = from; i < requests.Length && requests[i].Timestamp <= call.To; i++)
            if (IsOf(requests[i], call) && (_taken.TryAdd(requests[i], call) || _taken[requests[i]] is var inner && inner.From >= call.From && inner.To <= call.To))
                return true;
        return false;
    }

    private static bool IsOf(RequestResponseLog record, ClientEntrance.Call call)
    {
        var path = ClientEntrance.PathOf(record.Uri);
        var method = record.Method?.Value;
        if (!string.Equals(method?.ToString(), call.Method, StringComparison.OrdinalIgnoreCase))
        {
            // A label of its own, on an HTTP address, was written by hand, and often at the service's root.
            if (method is not string || record.Uri is not { IsAbsoluteUri: true, Scheme: "http" or "https" })
                return false;
            if (path == "/" && ClientEntrance.HostOf(record.Uri) == call.Host)
                return true;
        }
        return path == call.Path || Ends(path, call.Path) || Ends(call.Path, path);
    }

    // Every path ends in the root's.
    private static bool Ends(string longer, string shorter) => shorter.Length > 1 && longer.EndsWith(shorter, StringComparison.Ordinal);
}
