using System.Text.Json.Serialization;
using Pasal.Ai;
using Pasal.Api.Accounts;
using Pasal.Api.Catalog;
using Pasal.Api.Demo;
using Pasal.Api.Inbox;
using Pasal.Api.Sales;
using Pasal.Api.Webhooks;
using Pasal.Application.Ai;
using Pasal.Application.Demo;
using Pasal.Application.Inbox;
using Pasal.Channels;
using Pasal.Infrastructure;
using Pasal.Infrastructure.Accounts;

var builder = WebApplication.CreateBuilder(args);
var demo = new DemoSettings(
    builder.Configuration.GetValue<bool>("Demo:Enabled"),
    builder.Configuration.GetValue("Demo:DailyAiCalls", 100));

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
builder.Services.AddSignalR();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSingleton<IInboxNotifier, SignalRInboxNotifier>();
builder.Services.AddChannels(builder.Configuration);
builder.Services.AddAi(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<ICurrentVisitor, CurrentVisitor>();
if (demo.Enabled)
{
    builder.Services.AddDemoAssistant();
}

builder.Services.AddInfrastructure(builder.Configuration.GetConnectionString("Pasal")
    ?? throw new InvalidOperationException("Set ConnectionStrings:Pasal (see README, Running locally)."),
    useAi: builder.Configuration.GetValue<bool>("Ai:Enabled"), demo);
builder.AddLogin(allowVisitors: demo.Enabled);

var app = builder.Build();

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await app.Services.MigrateDatabaseAsync();
}

if (app.Configuration.GetValue<bool>("Database:SeedDemoCatalog"))
{
    await app.Services.SeedDemoCatalogAsync();
}

if (await app.Services.SyncAgentsAsync(app.Configuration.GetSection("Login:Accounts").Get<AgentAccount[]>() ?? []) == 0)
{
    app.Logger.LogNobodyCanSignIn();
}

app.UseWebhooksOnlyPort();
app.UseExceptionHandler();
app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (Exception ex) when (context.RequestAborted.IsCancellationRequested)
    {
        // The browser went away. SQL Server reports that as an error, which would otherwise be logged as a crash.
        app.Logger.LogRequestAborted(ex);
        context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
    }
});
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapHealthChecks("/health").AllowAnonymous();

app.MapGet("/api/info", (IAiAssistant ai) =>
        new ApiInfo("Pasal Inbox", typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.0.0", ai.IsEnabled))
    .WithName("GetApiInfo");

app.MapSession();
app.MapDemo(demo);
app.MapInbox();
app.MapSales();
app.MapCatalog();
app.MapWebhooks();
app.MapHub<InboxHub>("/hubs/inbox", o => o.CloseOnAuthenticationExpiration = true);

await app.RunAsync();

internal sealed record ApiInfo(string Name, string Version, bool AiEnabled);

internal static partial class Log
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "The client closed the request")]
    public static partial void LogRequestAborted(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No login accounts are set, so nobody can open the inbox. Set Login:Accounts (see README)")]
    public static partial void LogNobodyCanSignIn(this ILogger logger);
}

/// <summary>Exposed for WebApplicationFactory in integration tests.</summary>
public partial class Program;
