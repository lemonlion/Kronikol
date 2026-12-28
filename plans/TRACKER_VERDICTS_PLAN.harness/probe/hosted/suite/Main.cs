using Kronikol;
using Kronikol.Extensions.EfCore.Relational;
using Kronikol.Reports;
using Kronikol.Tracking;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// A suite of the shop's under WebApplicationFactory, one case a process: a request the shop's own cache answers, one a stub of the suite's
/// answers in front, and the wiki's EF Core setup as it was (option-a-before) and as it is (option-a, three-steps).
/// usage: suite own-cache|stub|option-a-before|option-a|three-steps [folder for a report of the run] [the scenario's id, for reports to merge]
/// </summary>
public static class Suite
{
    static readonly AsyncLocal<(string Name, string Id)?> Test = new();
    static string Id = "t1", Scenario = "One is asked for";
    static readonly Func<(string Name, string Id)> Fetch = () => Test.Value ?? throw new InvalidOperationException("no test is running here");
    static SqlTrackingInterceptorOptions Sql => new() { ServiceName = "Database", CallerName = "My API", CurrentTestInfoFetcher = Fetch };

    public static async Task Main(string[] args)
    {
        if (args.Length > 2) (Id, Scenario) = (args[2], $"One is asked for in {args[2]}");
        Feature[] run = [new Feature { DisplayName = "Shop", Scenarios = [new Scenario { Id = Id, DisplayName = Scenario, Result = ExecutionResult.Passed }] }];
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            switch (args[0])
            {
                case "own-cache" or "stub":
                    services.AddHttpClient("payments").AddHttpMessageHandler(() => new Stub());
                    ServiceCollectionHelper.TrackDependenciesForDiagrams(services, new TestTrackingMessageHandlerOptions { CallerName = "Shop API", CurrentTestInfoFetcher = Fetch });
                    break;
                case "option-a":    // the wiki's, as corrected
                    services.AddHttpContextAccessor();
                    services.RemoveDbContext<ShopDb>();
                    services.AddDbContext<ShopDb>((sp, options) => { var with = Sql; with.HttpContextAccessor = new HttpContextAccessor(); options.UseSqlite("Data Source=:memory:").WithSqlTestTracking(with); });
                    break;
                case "option-a-before":
                    services.RemoveDbContext<ShopDb>();
                    services.AddDbContext<ShopDb>((sp, options) => options.UseSqlite("Data Source=:memory:").WithSqlTestTracking(Sql));
                    break;
                case "three-steps":
                    services.AddSqlTestTracking(Sql);
                    services.RemoveDbContext<ShopDb>();
                    services.AddDbContext<ShopDb>((sp, builder) => builder.UseSqlite("Data Source=:memory:").WithSqlTestTracking(sp));
                    services.AddHttpContextAccessor();
                    break;
            }
        }));
        Test.Value = (Scenario, Id);
        using (var client = app.CreateTestTrackingClient(new TestTrackingMessageHandlerOptions { CallerName = "Tests", FixedNameForReceivingService = "Shop API", CurrentTestInfoFetcher = Fetch }))
            Console.WriteLine($"{args[0]}: {(int)(await client.GetAsync(args[0] switch { "own-cache" => "/rates", "stub" => "/pay", _ => "/orders" })).StatusCode}, application: {app.Services.GetRequiredService<IHostEnvironment>().ApplicationName}");
        var logs = RequestResponseLogger.RequestAndResponseLogs;
        foreach (var l in logs.Where(l => l.Type == RequestResponseType.Request)) Console.WriteLine($"  recorded: {l.CallerName} -> {l.ServiceName} | {l.TestName} | {l.AttributionSource}");
        foreach (var l in ReportDiagnostics.Analyse(logs, run, false, false, null, null).Where(l => l.StartsWith("Warning") || l.StartsWith("Info"))) Console.WriteLine("  " + l);
        var html = DiagnosticReportGenerator.BuildHtml(logs, [], new ReportConfigurationOptions());
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html, "<li>(.*?)</li>")) if (m.Value.Contains("HTTP client")) Console.WriteLine("  page: " + System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(m.Groups[1].Value, "<[^>]+>", "")));
        if (args.Length > 1)
            ReportGenerator.CreateStandardReportsWithDiagrams(run, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow, new ReportConfigurationOptions { ReportsFolderPath = Path.GetFullPath(args[1]), GenerateMergeableData = true });
    }

    sealed class Stub : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{}"), RequestMessage = request });
    }
}
