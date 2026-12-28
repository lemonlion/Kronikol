using System.Net.Http.Json;
using Kronikol;
using Kronikol.Extensions.EfCore.Relational;
using Kronikol.ReqNRoll;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Reqnroll;

// The shape of #196: one factory and ONE tracked client for the whole run, made in [BeforeTestRun].
[Binding]
public sealed class Hooks(ScenarioContext scenario)
{
    private const string MarkedKey = "probe-marked";
    private static WebApplicationFactory<Program>? _factory;

    public static HttpClient Client { get; private set; } = null!;

    [BeforeTestRun]
    public static void BeforeTestRun()
    {
        using (var db = new MuffinDb(new DbContextOptionsBuilder<MuffinDb>().UseSqlite(MuffinDb.Connection).Options))
        {
            db.Database.EnsureDeleted();
            db.Database.EnsureCreated();
        }

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.TrackDependenciesForDiagrams(new ReqNRollTestTrackingMessageHandlerOptions { CallerName = "Muffin API" });
            services.AddSqlTestTracking(new SqlTrackingInterceptorOptions
            {
                ServiceName = "Muffin DB",
                CallerName = "Muffin API",
                CurrentTestInfoFetcher = CurrentTestInfo.Fetcher,
            });
            services.RemoveAll<DbContextOptions<MuffinDb>>();
            services.AddDbContext<MuffinDb>((sp, o) => o.UseSqlite(MuffinDb.Connection).WithSqlTestTracking(sp));
        }));
        Client = Kronikol.WebApplicationFactoryExtensions.CreateTestTrackingClient(_factory,
            new ReqNRollTestTrackingMessageHandlerOptions { CallerName = "Test", FixedNameForReceivingService = "Muffin API" });
    }

    /// <summary>The test's own context, which seeds the database straight, through no HTTP client.</summary>
    public static MuffinDb Seeder()
    {
        var options = new DbContextOptionsBuilder<MuffinDb>().UseSqlite(MuffinDb.Connection);
        options.WithSqlTestTracking(new SqlTrackingInterceptorOptions
        {
            ServiceName = "Muffin DB",
            CallerName = "Test",
            CurrentTestInfoFetcher = CurrentTestInfo.Fetcher,
        });
        return new MuffinDb(options.Options);
    }

    [BeforeScenario("hookseed")]
    public static async Task SeedInAHook()
    {
        await using var db = Seeder();
        db.Muffins.Add(new Muffin { Name = "from a hook" });
        await db.SaveChangesAsync();
    }

    [BeforeScenario("hookpost")]
    public static async Task PostInAHook() => await Client.PostAsJsonAsync("/muffins", new { name = "from a hook" });

    [BeforeScenario("startsetup")]
    public static void SayTheHookIsSetup() => TrackingDiagramOverride.StartSetup();

    /// <summary>The reporter's workaround: StartAction() at each scenario's first When or Then.</summary>
    [BeforeStep]
    public void Workaround()
    {
        if (Environment.GetEnvironmentVariable("PROBE_WORKAROUND") != "1" || scenario.ContainsKey(MarkedKey))
            return;
        if (scenario.StepContext.StepInfo.StepDefinitionType.ToString() is not ("When" or "Then"))
            return;
        scenario[MarkedKey] = true;
        TrackingDiagramOverride.StartAction();
    }

    [AfterTestRun]
    public static void AfterTestRun()
    {
        ReqNRollReportGenerator.CreateStandardReportsWithDiagrams(new ReportConfigurationOptions
        {
            SpecificationsTitle = "Muffins",
            SeparateSetup = Environment.GetEnvironmentVariable("PROBE_SEPARATE") != "0",
            CompressTestRunReport = false,
            CompressTestRunReportPayloads = false,
            GenerateMergeableData = true,
        });
        _factory?.Dispose();
    }
}
