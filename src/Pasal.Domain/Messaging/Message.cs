namespace Pasal.Domain.Messaging;

public enum MessageDirection
{
    Inbound = 0,
    Outbound = 1,
}

public enum MessageStatus
{
    Received = 0,
    Queued = 1,
    Sending = 2,
    Sent = 3,
    Failed = 4,
}

/// <summary>
/// A message in a conversation. An outbound message is also its own outbox entry:
/// it is saved as <see cref="MessageStatus.Queued"/> and a background worker sends it.
/// </summary>
public sealed class Message
{
    public const int MaxOutboundLength = 4096;
    public const int MaxErrorLength = 500;
    public const int MaxAttempts = 5;

    public Guid Id { get; private set; }

    /// <summary>Database-assigned arrival order.</summary>
    public long Sequence { get; private set; }

    public Guid ConversationId { get; private set; }
    public ChannelKind Channel { get; private set; }
    public MessageDirection Direction { get; private set; }
    public string Text { get; private set; } = "";
    public string? PlatformMessageId { get; private set; }
    public DateTimeOffset SentAt { get; private set; }
    public MessageStatus Status { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset? NextAttemptAt { get; private set; }
    public string? Error { get; private set; }

    public const int MaxSortAttempts = 3;
    public SortState SortState { get; private set; }
    public int SortAttempts { get; private set; }
    public DateTimeOffset? NextSortAt { get; private set; }
    public MessageCategory? Category { get; private set; }
    public CustomerLanguage? Language { get; private set; }
    public LabelConfidence? Confidence { get; private set; }
    public bool IsUrgent { get; private set; }

    private Message() { }

    internal static Message Inbound(Conversation conversation, ExternalMessageKey key, string text, DateTimeOffset sentAt) => new()
    {
        Id = Guid.CreateVersion7(),
        ConversationId = conversation.Id,
        Channel = key.Channel,
        Direction = MessageDirection.Inbound,
        Text = text,
        PlatformMessageId = key.PlatformMessageId,
        SentAt = sentAt,
        Status = MessageStatus.Received,
        SortState = SortState.Pending,
        NextSortAt = sentAt,
    };

    internal static Message Outbound(Conversation conversation, Guid id, string text, DateTimeOffset now)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Message id is required.", nameof(id));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var trimmed = text.Trim();
        if (!ReplyLimit.Allows(conversation.Channel, trimmed))
        {
            throw new ArgumentException($"Too long for {conversation.Channel}.", nameof(text));
        }

        return new Message
        {
            Id = id,
            ConversationId = conversation.Id,
            Channel = conversation.Channel,
            Direction = MessageDirection.Outbound,
            Text = trimmed,
            SentAt = now,
            Status = MessageStatus.Queued,
            NextAttemptAt = now,
        };
    }

    /// <summary>
    /// Saved before calling the platform. If the app dies mid-send, the message is left in
    /// Sending rather than Queued, so it's never sent twice without a person deciding.
    /// </summary>
    public void BeginSending(DateTimeOffset now)
    {
        Require(MessageStatus.Queued);
        Status = MessageStatus.Sending;
        Attempts++;
        NextAttemptAt = now;
    }

    public void MarkSent(ExternalMessageKey key, DateTimeOffset sentAt)
    {
        Require(MessageStatus.Sending);
        Status = MessageStatus.Sent;
        PlatformMessageId = key.PlatformMessageId;
        SentAt = sentAt;
        NextAttemptAt = null;
        Error = null;
    }

    public void MarkSendFailed(string error, bool canRetry, DateTimeOffset now, TimeSpan? retryAfter = null)
    {
        Require(MessageStatus.Sending);
        SetError(error);
        var retry = canRetry && Attempts < MaxAttempts;
        Status = retry ? MessageStatus.Queued : MessageStatus.Failed;
        NextAttemptAt = retry ? now + (retryAfter ?? Backoff.For(Attempts)) : null;
    }

    /// <summary>The platform accepted the message but reported later that it couldn't deliver it.</summary>
    public bool MarkUndelivered(string error)
    {
        if (Status != MessageStatus.Sent)
        {
            return false;
        }

        Status = MessageStatus.Failed;
        SetError(error);
        return true;
    }

    private void SetError(string error) => Error = error.Length <= MaxErrorLength ? error : error[..MaxErrorLength];

    public void Label(MessageLabel label)
    {
        SortState = SortState.Done;
        NextSortAt = null;
        Category = label.Category;
        Language = label.Language;
        Confidence = label.Confidence;
        IsUrgent = label.IsUrgent;
    }

    public void SkipSorting()
    {
        SortState = SortState.Skipped;
        NextSortAt = null;
    }

    public void MarkSortFailed(bool canRetry, DateTimeOffset now)
    {
        SortAttempts++;
        var retry = canRetry && SortAttempts < MaxSortAttempts;
        SortState = retry ? SortState.Pending : SortState.Failed;
        NextSortAt = retry ? now + Backoff.For(SortAttempts + 2) : null;
    }

    private void Require(MessageStatus expected)
    {
        if (Status != expected)
        {
            throw new InvalidOperationException($"Message is {Status}, expected {expected}.");
        }
    }
}
