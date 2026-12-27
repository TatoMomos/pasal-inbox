namespace Pasal.Domain.Messaging;

public static class Backoff
{
    /// <summary>2s, 4s, 8s... capped at 5 minutes.</summary>
    public static TimeSpan For(int attempt) =>
        TimeSpan.FromSeconds(Math.Min(300, Math.Pow(2, Math.Clamp(attempt, 1, 10))));
}
