#:package Kronikol@5.35.2
#:property TargetFramework=net10.0
#:property PublishAot=false
// The report page a run writes when its calls' addresses hold a redacted value, one scenario per address (p6-label.cs's).
using System.Net;
using Kronikol;
using Kronikol.Reports;
using Kronikol.Tracking;
Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", "off");
string[] urls = File.ReadAllLines("urls.txt");
for (var i = 0; i < urls.Length; i++)
{
    Guid t = Guid.NewGuid(), r = Guid.NewGuid();
    foreach (var type in new[] { RequestResponseType.Request, RequestResponseType.Response })
        RequestResponseLogger.Log(new("t" + i, "t" + i, HttpMethod.Get, null, new Uri(urls[i]), [], "Svc", "App", type, t, r, false, type == RequestResponseType.Response ? HttpStatusCode.OK : null));
}
ReportGenerator.CreateStandardReportsWithDiagrams([new Feature { DisplayName = "Labels", Scenarios = urls.Select((u, i) => new Scenario { Id = "t" + i, DisplayName = $"label {i}", Result = ExecutionResult.Passed }).ToArray() }],
    DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow, new ReportConfigurationOptions { ReportsFolderPath = Path.GetFullPath("out") });
