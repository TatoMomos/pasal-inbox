using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pasal.Application;
using Pasal.Application.Catalog;
using Pasal.Application.Demo;
using Pasal.Application.Inbox;
using Pasal.Infrastructure.Persistence;
using Pasal.Infrastructure.Workers;

namespace Pasal.Infrastructure;

public static class DependencyInjection
{
    private const int NoSuchDatabase = 4060;
    private const int LoginFailed = 18456;

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString, bool useAi, DemoSettings demo)
    {
        services.AddDbContext<PasalDbContext>(o => o.UseSqlServer(
            // Cloud databases drop a connection now and then, and refuse the first one after a pause.
            connectionString, sql => sql.EnableRetryOnFailure()));
        services.AddScoped<IPasalDb>(sp => sp.GetRequiredService<PasalDbContext>());
        services.AddMediatR(c => c.RegisterServicesFromAssemblyContaining<IPasalDb>());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<StartupGate>();
        services.AddSingleton<WorkSignal>();
        services.AddSingleton<IWorkSignal>(sp => sp.GetRequiredService<WorkSignal>());
        services.AddHostedService<InboundWorker>();
        services.AddHostedService<OutboundWorker>();
        services.AddHostedService<DownloadWorker>();
        services.AddSingleton(demo);
        services.AddSingleton<VisitorLimits>();
        services.AddSingleton<IAiBudget, AiBudget>();
        if (demo.Enabled)
        {
            services.AddHostedService<DemoCleanupWorker>();
        }

        if (useAi || demo.Enabled)
        {
            services.AddHostedService<SortingWorker>();
            services.AddHostedService<ImageReadingWorker>();
        }

        return services;
    }

    public static async Task MigrateDatabaseAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PasalDbContext>().Database.MigrateAsync();
    }

    /// <summary>Waits up to three minutes for a database server that is still starting or waking up.</summary>
    public static async Task WaitForDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var connectionString = scope.ServiceProvider.GetRequiredService<PasalDbContext>().Database.GetConnectionString();
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        var started = clock.GetTimestamp();
        while (true)
        {
            try
            {
                await using var connection = new SqlConnection(connectionString);
                await connection.OpenAsync(cancellationToken);
                return;
            }
            catch (SqlException ex) when (ex.Number is NoSuchDatabase or LoginFailed)
            {
                // The server answers. Migrating creates the database, or reports what is wrong with the login.
                return;
            }
            catch (SqlException) when (clock.GetElapsedTime(started) < TimeSpan.FromMinutes(3))
            {
                await Task.Delay(TimeSpan.FromSeconds(2), clock, cancellationToken);
            }
        }
    }

    /// <summary>
    /// Fills the catalog of a new database with a made-up shop, for local use and the demo. Call it before the
    /// accounts are created: once someone can sign in, an empty catalog means the owner emptied it.
    /// </summary>
    public static async Task SeedDemoCatalogAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PasalDbContext>();
        if (!await db.Users.AnyAsync() && !await db.Products.AnyAsync() && !await db.FaqEntries.AnyAsync())
        {
            db.Products.AddRange(DemoCatalog.Products());
            db.FaqEntries.AddRange(DemoCatalog.Faq());
            await db.SaveChangesAsync();
        }
    }
}
