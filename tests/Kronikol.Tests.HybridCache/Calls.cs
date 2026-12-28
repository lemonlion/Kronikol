using Kronikol.Tracking;

namespace Kronikol.Tests.HybridCaching;

/// <summary>Kronikol's log, read for the calls made for one key, whoever they were recorded under.</summary>
internal static class Calls
{
    /// <summary>Both halves of each call that names <paramref name="key"/> in its address or, as a gRPC call does, in what it sends.</summary>
    public static RequestResponseLog[] For(string key)
    {
        var logs = RequestResponseLogger.RequestAndResponseLogs;
        var named = logs.Where(l => l.TestId == key || Names(l.Uri.ToString(), key) || Names(l.Content, key)).Select(l => l.RequestResponseId).ToHashSet();
        return logs.Where(l => named.Contains(l.RequestResponseId)).ToArray();
    }

    /// <summary>The requests alone.</summary>
    public static RequestResponseLog[] Requests(string key) => For(key).Where(l => l.Type == RequestResponseType.Request && !l.IsDiagramMarker).ToArray();

    public static string Said(RequestResponseLog call) => $"{call.Uri.AbsolutePath} {call.TestId} by {call.AttributionSource}";

    private static bool Names(string? text, string key) => text?.Contains(key, StringComparison.Ordinal) == true;
}
