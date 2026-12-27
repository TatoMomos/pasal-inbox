namespace Pasal.Application.Demo;

/// <summary>
/// Keeps one address from using up the whole day's AI calls. It's only in memory, so addresses are never stored;
/// the daily total is what protects the bill.
/// </summary>
public sealed class VisitorLimits(TimeProvider clock)
{
    public const int Messages = 300;
    public const int OwnMessages = 15;
    public const int AiAnswers = 30;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, int> _used = [];
    private DateOnly _day;

    /// <summary>Any message, saved or not. Only a script would need more.</summary>
    public bool TryTakeMessage(string? address) => TryTake("any", address, Messages);

    public bool TryTakeOwnMessage(string? address) => TryTake("own", address, OwnMessages);

    public bool TryTakeAiAnswer(string? address) => TryTake("answer", address, AiAnswers);

    private bool TryTake(string kind, string? address, int limit)
    {
        lock (_lock)
        {
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            if (_day != today)
            {
                _used.Clear();
                _day = today;
            }

            var key = $"{kind} {address}";
            var used = _used.GetValueOrDefault(key);
            if (used >= limit)
            {
                return false;
            }

            _used[key] = used + 1;
            return true;
        }
    }
}
