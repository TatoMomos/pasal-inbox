using Pasal.Domain.Messaging;

namespace Pasal.Application.Channels;

/// <summary>Everything that differs between messaging platforms.</summary>
public interface IChannelAdapter
{
    ChannelKind Kind { get; }

    bool VerifySignature(Func<string, string?> getHeader, ReadOnlySpan<byte> body);

    /// <summary>The platform's id for this event, or null when the body isn't a valid event.</summary>
    string? GetEventKey(string payload);

    /// <summary>Extracts customer messages. Events the inbox doesn't use return an empty list.</summary>
    IReadOnlyList<InboundMessage> Parse(string payload);

    /// <summary>Messages the platform accepted earlier but couldn't deliver.</summary>
    IReadOnlyList<DeliveryFailure> ParseFailures(string payload) => [];

    Task<SendResult> SendAsync(OutboundMessage message, CancellationToken cancellationToken);

    /// <summary>Fetches a file a customer sent, up to <see cref="Attachment.MaxBytes"/>.</summary>
    Task<DownloadResult> DownloadAsync(string fileId, CancellationToken cancellationToken);

    /// <summary>Looks up a name when messages don't include one. Null when it isn't available.</summary>
    Task<string?> GetCustomerNameAsync(string platformChatId, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
}

/// <param name="CustomerName">Empty when the platform doesn't send names with messages.</param>
public sealed record InboundMessage(
    ExternalMessageKey Key, string PlatformChatId, string CustomerName, string Text, DateTimeOffset SentAt,
    string? ImageFileId = null, Guid? VisitorId = null);

public sealed record DeliveryFailure(ExternalMessageKey Key, string Error);

public sealed record OutboundMessage(string PlatformChatId, string Text);

/// <param name="Content">Null when the download failed.</param>
public sealed record DownloadResult(byte[]? Content, bool CanRetry = false);

public sealed record SendResult(
    ExternalMessageKey? Key, string? Error = null, bool CanRetry = false, TimeSpan? RetryAfter = null)
{
    public static SendResult Sent(ExternalMessageKey key) => new(key);

    public static SendResult Failed(string error, bool canRetry, TimeSpan? retryAfter = null) =>
        new(null, error, canRetry, retryAfter);
}
