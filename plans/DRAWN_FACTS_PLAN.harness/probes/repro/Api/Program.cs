using System.Diagnostics;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient("stock");
var app = builder.Build();

app.MapGet("/orders/{id:int}", async (int id, IHttpClientFactory clients, IConfiguration config) =>
{
    using var load = Telemetry.Source.StartActivity("Orders.Load");
    load?.SetTag("order.id", id);
    await Task.Delay(5);
    string stock;
    using (var ask = Telemetry.Source.StartActivity("Stock.Ask", ActivityKind.Client))
    {
        stock = await clients.CreateClient("stock").GetStringAsync($"{config["StockUrl"]}/stock/{id}");
        ask?.SetStatus(ActivityStatusCode.Ok);
    }
    using (var price = Telemetry.Source.StartActivity("Orders.Price"))
    {
        await Task.Delay(3);
        price?.SetStatus(ActivityStatusCode.Error, "no price list, used the default");
    }
    return Results.Ok(new { id, stock });
});

app.Run();

public static class Telemetry { public static readonly ActivitySource Source = new("Repro.Orders"); }
public partial class Program;
