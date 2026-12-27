var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapHealthChecks("/health");

app.MapGet("/api/info", () => new ApiInfo("Pasal Inbox", typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.0.0"))
    .WithName("GetApiInfo");

app.Run();

internal sealed record ApiInfo(string Name, string Version);

/// <summary>Exposed for WebApplicationFactory in integration tests.</summary>
public partial class Program;
