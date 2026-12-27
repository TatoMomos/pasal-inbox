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

    Task<SendResult> SendAsync(OutboundMessage message, CancellationToken cancellationToken);
}

public sealed record InboundMessage(
    ExternalMessageKey Key, string PlatformChatId, string CustomerName, string Text, DateTimeOffset SentAt);

public sealed record OutboundMessage(string PlatformChatId, string Text);

public sealed record SendResult(
    ExternalMessageKey? Key, string? Error = null, bool CanRetry = false, TimeSpan? RetryAfter = null)
{
    public static SendResult Sent(ExternalMessageKey key) => new(key);

    public static SendResult Failed(string error, bool canRetry, TimeSpan? retryAfter = null) =>
        new(null, error, canRetry, retryAfter);
}
