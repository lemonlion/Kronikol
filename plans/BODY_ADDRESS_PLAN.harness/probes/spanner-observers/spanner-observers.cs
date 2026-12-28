#:project ../../../../src/Kronikol.Extensions.Spanner/Kronikol.Extensions.Spanner.csproj
#:property PublishAot=false
// Finding B5: how often SpannerTracker.CreateServerObservers gives a response to the wrong one of two calls in flight.
//   dotnet run spanner-observers.cs
using Google.Cloud.Spanner.V1;
using Grpc.Core;
using Kronikol.Extensions.Spanner;
using Kronikol.Tracking;

const int trials = 1000;
foreach (var inFlight in new[] { 1, 2, 5 })
{
    var wrong = 0;
    for (var trial = 0; trial < trials; trial++)
    {
        var test = Guid.NewGuid().ToString();
        var tracker = new SpannerTracker(new SpannerTrackingOptions { ServiceName = "Spanner", CallerName = "Api", Verbosity = SpannerTrackingVerbosity.Detailed, CurrentTestInfoFetcher = () => ("Probe", test) });
        var (onRequest, onResponse) = SpannerTracker.CreateServerObservers(tracker);
        var requests = Enumerable.Range(0, inFlight).Select(i => new ExecuteSqlRequest { Sql = $"SELECT {i} FROM T{i}" }).ToArray();
        var at = DateTimeOffset.UtcNow;
        for (var i = 0; i < inFlight; i++)
            onRequest("ExecuteSql", requests[i], at.AddTicks(i));
        // The last call fails, and answers first; every other succeeds.
        for (var i = inFlight - 1; i >= 0; i--)
            onResponse("ExecuteSql", requests[i], null, TimeSpan.FromMilliseconds(5), i == inFlight - 1 ? StatusCode.NotFound : StatusCode.OK, at.AddMilliseconds(5));

        var logs = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == test).ToArray();
        var failed = logs.Single(l => l.Type == RequestResponseType.Response && l.StatusCode?.Value?.ToString() == "Error");
        var asked = logs.Single(l => l.Type == RequestResponseType.Request && l.RequestResponseId == failed.RequestResponseId);
        if (!asked.Content!.Contains($"FROM T{inFlight - 1}"))
            wrong++;
    }
    Console.WriteLine($"{inFlight} in flight: the failure is drawn on another call in {wrong} of {trials} runs");
}
