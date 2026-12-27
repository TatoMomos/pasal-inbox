namespace Pasal.Domain.Messaging;

/// <summary>
/// Identifies a message as the platform sees it. Platforms redeliver webhooks,
/// so this key (unique in the database) makes inbound processing idempotent.
/// </summary>
public readonly record struct ExternalMessageKey
{
    /// <summary>Instagram's ids are the longest, at well over 100 characters.</summary>
    public const int MaxPlatformIdLength = 400;

    public ChannelKind Channel { get; }
    public string PlatformMessageId { get; }

    private ExternalMessageKey(ChannelKind channel, string platformMessageId)
    {
        Channel = channel;
        PlatformMessageId = platformMessageId;
    }

    public static ExternalMessageKey Create(ChannelKind channel, string? platformMessageId)
    {
        if (!Enum.IsDefined(channel))
        {
            throw new ArgumentOutOfRangeException(nameof(channel), channel, "Unknown channel.");
        }

        var id = platformMessageId?.Trim();
        if (string.IsNullOrEmpty(id))
        {
            throw new ArgumentException("Platform message id is required.", nameof(platformMessageId));
        }

        if (id.Length > MaxPlatformIdLength)
        {
            throw new ArgumentException(
                $"Platform message id must be at most {MaxPlatformIdLength} characters.",
                nameof(platformMessageId));
        }

        return new ExternalMessageKey(channel, id);
    }

    public override string ToString() => $"{Channel}:{PlatformMessageId}";
}
