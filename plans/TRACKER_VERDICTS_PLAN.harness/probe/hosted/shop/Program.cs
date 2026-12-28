using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddTransient<CachedRates>();
builder.Services.AddHttpClient("rates", c => c.BaseAddress = new("http://rates.test")).AddHttpMessageHandler<CachedRates>();
builder.Services.AddHttpClient("payments", c => c.BaseAddress = new("http://payments.test"));
builder.Services.AddDbContext<ShopDb>(o => o.UseSqlite("Data Source=:memory:"));
var app = builder.Build();
app.MapGet("/rates", async (IHttpClientFactory clients) => await clients.CreateClient("rates").GetStringAsync("/eur"));
app.MapGet("/pay", async (IHttpClientFactory clients) => await clients.CreateClient("payments").GetStringAsync("/charges"));
app.MapGet("/orders", async (ShopDb db) => await db.Database.ExecuteSqlRawAsync("select 1"));
app.Run();

public partial class Program;
public sealed class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options);
/// <summary>The application's own cache, which has the entry.</summary>
public sealed class CachedRates : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("1.08"), RequestMessage = request });
}
