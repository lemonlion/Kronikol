using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Services.AddDbContext<MuffinDb>(o => o.UseSqlite(MuffinDb.Connection));
var app = builder.Build();
app.MapPost("/muffins", async (Muffin muffin, MuffinDb db) =>
{
    db.Muffins.Add(muffin);
    await db.SaveChangesAsync();
    return Results.Created($"/muffins/{muffin.Id}", muffin);
});
app.MapGet("/muffins", async (MuffinDb db) => await db.Muffins.CountAsync());
app.Run();

public partial class Program;

public sealed class Muffin
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class MuffinDb(DbContextOptions<MuffinDb> options) : DbContext(options)
{
    public static string Connection { get; } = $"Data Source={Path.Combine(AppContext.BaseDirectory, "muffins.db")}";
    public DbSet<Muffin> Muffins => Set<Muffin>();
}
