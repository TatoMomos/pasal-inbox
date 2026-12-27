using Pasal.Application;
using Pasal.Infrastructure;
using Pasal.Infrastructure.Accounts;

namespace Pasal.Api.Hosting;

/// <summary>Prepares the database while the site is already being served, then opens the gate.</summary>
internal sealed partial class DatabaseStartup(
    IServiceProvider services, IConfiguration configuration, StartupGate gate, ILogger<DatabaseStartup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await services.WaitForDatabaseAsync(stoppingToken);
            if (configuration.GetValue<bool>("Database:MigrateOnStartup"))
            {
                await services.MigrateDatabaseAsync();
            }

            if (configuration.GetValue<bool>("Database:SeedDemoCatalog"))
            {
                await services.SeedDemoCatalogAsync();
            }

            if (await services.SyncAgentsAsync(configuration.GetSection("Login:Accounts").Get<AgentAccount[]>() ?? []) == 0)
            {
                LogNobodyCanSignIn(logger);
            }

            gate.Open();
        }
        catch (Exception) when (!stoppingToken.IsCancellationRequested)
        {
            // An exception here also stops the app, and the exit code tells the host that it wasn't on purpose.
            Environment.ExitCode = 1;
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No login accounts are set, so nobody can open the inbox. Set Login:Accounts (see README)")]
    private static partial void LogNobodyCanSignIn(ILogger logger);
}
