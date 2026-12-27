namespace Pasal.Domain.Messaging;

public enum AttachmentState
{
    Pending = 0,
    Stored = 1,
    Failed = 2,
}

public enum ReadState
{
    None = 0,
    Pending = 1,
    Done = 2,
    Failed = 3,
}

/// <summary>An image a customer sent. It is downloaded first, then checked by the AI for a payment.</summary>
public sealed class Attachment
{
    /// <summary>Leaves room for base64 encoding within the AI's image size limit.</summary>
    public const int MaxBytes = 3_500_000;

    /// <summary>Messenger and Instagram identify a file by its long, signed download link.</summary>
    public const int MaxFileIdLength = 2000;
    public const int MaxDownloadAttempts = 5;
    public const int MaxReadAttempts = 3;

    public Guid Id { get; private set; }
    public Guid MessageId { get; private set; }
    public Guid ConversationId { get; private set; }
    public ChannelKind Channel { get; private set; }
    public string PlatformFileId { get; private set; } = "";
    public AttachmentState State { get; private set; }
    public byte[]? Content { get; private set; }
    public string? ContentType { get; private set; }
    public int DownloadAttempts { get; private set; }
    public DateTimeOffset NextDownloadAt { get; private set; }
    public ReadState ReadState { get; private set; }
    public int ReadAttempts { get; private set; }
    public DateTimeOffset? NextReadAt { get; private set; }

    private Attachment() { }

    public static Attachment For(Message message, string platformFileId, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        MessageId = message.Id,
        ConversationId = message.ConversationId,
        Channel = message.Channel,
        PlatformFileId = platformFileId,
        NextDownloadAt = now,
    };

    public void Store(byte[] content, string contentType, DateTimeOffset now)
    {
        Content = content;
        ContentType = contentType;
        State = AttachmentState.Stored;
        ReadState = ReadState.Pending;
        NextReadAt = now;
    }

    public void MarkDownloadFailed(bool canRetry, DateTimeOffset now)
    {
        DownloadAttempts++;
        State = canRetry && DownloadAttempts < MaxDownloadAttempts ? AttachmentState.Pending : AttachmentState.Failed;
        NextDownloadAt = now + Backoff.For(DownloadAttempts);
    }

    public void MarkRead()
    {
        ReadState = ReadState.Done;
        NextReadAt = null;
    }

    public void MarkReadFailed(bool canRetry, DateTimeOffset now)
    {
        ReadAttempts++;
        var retry = canRetry && ReadAttempts < MaxReadAttempts;
        ReadState = retry ? ReadState.Pending : ReadState.Failed;
        NextReadAt = retry ? now + Backoff.For(ReadAttempts + 2) : null;
    }

    /// <summary>Goes by the file's first bytes, because the sender controls its name and declared type.</summary>
    public static string? DetectImageType(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? "image/png"
        : bytes.Length > 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8) ? "image/webp"
        : null;
}
