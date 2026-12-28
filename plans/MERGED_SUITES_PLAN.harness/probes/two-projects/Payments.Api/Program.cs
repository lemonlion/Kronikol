var app = WebApplication.CreateBuilder(args).Build();
app.MapPost("/messages", (Message m) => m.Kind == "bad" ? Results.BadRequest(new { error = "bad" }) : Results.Ok(new { handledBy = "Payments", m.Kind }));
app.Run();
public record Message(string Kind);
public partial class Program;
