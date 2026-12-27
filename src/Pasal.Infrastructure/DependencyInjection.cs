using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pasal.Application;
using Pasal.Application.Catalog;
using Pasal.Application.Inbox;
using Pasal.Infrastructure.Persistence;
using Pasal.Infrastructure.Workers;

namespace Pasal.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString, bool useAi)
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
        if (useAi)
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

    /// <summary>Fills an empty catalog with a made-up shop, for local use and the demo.</summary>
    public static async Task SeedDemoCatalogAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PasalDbContext>();
        if (!await db.Products.AnyAsync() && !await db.FaqEntries.AnyAsync())
        {
            db.Products.AddRange(DemoCatalog.Products());
            db.FaqEntries.AddRange(DemoCatalog.Faq());
            await db.SaveChangesAsync();
        }
    }
}
