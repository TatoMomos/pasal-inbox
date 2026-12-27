namespace Pasal.Application.Demo;

/// <param name="Enabled">Lets anyone try the inbox without an account.</param>
/// <param name="DailyAiCalls">The most AI calls the whole site makes in a day, whoever causes them.</param>
public sealed record DemoSettings(bool Enabled, int DailyAiCalls);

/// <summary>Who is behind the current request. Both are null for agents and background work.</summary>
public interface ICurrentVisitor
{
    /// <summary>The demo visitor's id. The database only shows a visitor their own conversations.</summary>
    Guid? Id { get; }

    string? Address { get; }
}

/// <summary>Counts AI calls. Kept in the database, so a restart doesn't refill the budget.</summary>
public interface IAiBudget
{
    Task<bool> TryTakeAsync(CancellationToken cancellationToken);
}
