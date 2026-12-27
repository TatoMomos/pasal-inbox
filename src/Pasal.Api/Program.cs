using System.Text.Json.Serialization;
using Pasal.Api.Inbox;
using Pasal.Api.Webhooks;
using Pasal.Application.Inbox;
using Pasal.Channels;
using Pasal.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
builder.Services.AddSignalR();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSingleton<IInboxNotifier, SignalRInboxNotifier>();
builder.Services.AddChannels(builder.Configuration);
builder.Services.AddInfrastructure(builder.Configuration.GetConnectionString("Pasal")
    ?? throw new InvalidOperationException("Set ConnectionStrings:Pasal (see README, Running locally)."));

var app = builder.Build();

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await app.Services.MigrateDatabaseAsync();
}

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapHealthChecks("/health");

app.MapGet("/api/info", () => new ApiInfo("Pasal Inbox", typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.0.0"))
    .WithName("GetApiInfo");

app.MapInbox();
app.MapWebhooks();
app.MapHub<InboxHub>("/hubs/inbox");

await app.RunAsync();

internal sealed record ApiInfo(string Name, string Version);

/// <summary>Exposed for WebApplicationFactory in integration tests.</summary>
public partial class Program;
