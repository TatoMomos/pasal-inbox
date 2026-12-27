using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pasal.Application;
using Pasal.Application.Inbox;
using Pasal.Infrastructure.Persistence;
using Pasal.Infrastructure.Workers;

namespace Pasal.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<PasalDbContext>(o => o.UseSqlServer(connectionString));
        services.AddScoped<IPasalDb>(sp => sp.GetRequiredService<PasalDbContext>());
        services.AddMediatR(c => c.RegisterServicesFromAssemblyContaining<IPasalDb>());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<WorkSignal>();
        services.AddSingleton<IWorkSignal>(sp => sp.GetRequiredService<WorkSignal>());
        services.AddHostedService<InboundWorker>();
        services.AddHostedService<OutboundWorker>();
        return services;
    }

    public static async Task MigrateDatabaseAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PasalDbContext>().Database.MigrateAsync();
    }
}
