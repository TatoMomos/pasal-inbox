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
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString, bool useAi, DemoSettings demo)
    {
        services.AddDbContext<PasalDbContext>(o => o.UseSqlServer(connectionString));
        services.AddScoped<IPasalDb>(sp => sp.GetRequiredService<PasalDbContext>());
        services.AddMediatR(c => c.RegisterServicesFromAssemblyContaining<IPasalDb>());
        services.AddSingleton(TimeProvider.System);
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
