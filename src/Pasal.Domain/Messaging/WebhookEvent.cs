namespace Pasal.Domain.Messaging;

public enum WebhookEventStatus
{
    Pending = 0,
    Processed = 1,
    Failed = 2,
}

/// <summary>A raw platform event, saved before anything else happens to it.</summary>
public sealed class WebhookEvent
{
    public const int MaxAttempts = 5;
    public const int MaxEventKeyLength = 200;

    public long Id { get; private set; }
    public ChannelKind Channel { get; private set; }
    public string EventKey { get; private set; } = "";
    public string Payload { get; private set; } = "";
    public DateTimeOffset ReceivedAt { get; private set; }
    public WebhookEventStatus Status { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public string? Error { get; private set; }

    private WebhookEvent() { }

    public static WebhookEvent Create(ChannelKind channel, string eventKey, string payload, DateTimeOffset now) => new()
    {
        Channel = channel,
        EventKey = eventKey,
        Payload = payload,
        ReceivedAt = now,
        NextAttemptAt = now,
    };

    public void MarkProcessed()
    {
        Status = WebhookEventStatus.Processed;
        Error = null;
    }

    public void MarkAttemptFailed(string error, DateTimeOffset now)
    {
        Attempts++;
        Error = error;
        NextAttemptAt = now + Backoff.For(Attempts);
        Status = Attempts >= MaxAttempts ? WebhookEventStatus.Failed : WebhookEventStatus.Pending;
    }
}
