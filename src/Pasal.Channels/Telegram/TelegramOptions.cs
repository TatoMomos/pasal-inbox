namespace Pasal.Channels.Telegram;

public enum TelegramMode
{
    /// <summary>Telegram calls our public HTTPS webhook.</summary>
    Webhook = 0,

    /// <summary>We ask Telegram for updates. Needs no public URL, so it suits local development.</summary>
    Polling = 1,
}

public sealed class TelegramOptions
{
    public const string Section = "Telegram";

    public string? BotToken { get; set; }
    public string? WebhookSecret { get; set; }
    public TelegramMode Mode { get; set; }
    public Uri ApiBaseUrl { get; set; } = new("https://api.telegram.org");
}
