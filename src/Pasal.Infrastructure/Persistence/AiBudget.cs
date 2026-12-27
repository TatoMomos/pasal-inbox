using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pasal.Application.Demo;

namespace Pasal.Infrastructure.Persistence;

/// <summary>How many AI calls were made on one day (UTC).</summary>
public sealed class AiUsage
{
    public DateOnly Day { get; init; }
    public int Calls { get; init; }
}

internal sealed class AiBudget(IServiceScopeFactory scopes, DemoSettings settings, TimeProvider clock) : IAiBudget
{
    public async Task<bool> TryTakeAsync(CancellationToken cancellationToken)
    {
        if (settings.DailyAiCalls <= 0)
        {
            return false;
        }

        // Its own context, so that counting never saves half-finished changes of the caller.
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PasalDbContext>();
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO AiUsage (Day, Calls) SELECT {today}, 0
            WHERE NOT EXISTS (SELECT 1 FROM AiUsage WITH (UPDLOCK, HOLDLOCK) WHERE Day = {today})
            """, cancellationToken);

        // Checks and counts in one statement, so simultaneous calls can't go over the limit.
        return await db.AiUsage.Where(u => u.Day == today && u.Calls < settings.DailyAiCalls)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Calls, x => x.Calls + 1), cancellationToken) == 1;
    }
}
