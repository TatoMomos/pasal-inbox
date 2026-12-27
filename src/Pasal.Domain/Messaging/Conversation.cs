namespace Pasal.Domain.Messaging;

/// <summary>One customer's thread on one channel.</summary>
public sealed class Conversation
{
    public const int MaxChatIdLength = 200;
    public const int MaxCustomerNameLength = 200;
    public const int MaxPreviewLength = 140;
    private const string NoName = "Unknown customer";

    public Guid Id { get; private set; }
    public ChannelKind Channel { get; private set; }
    public string PlatformChatId { get; private set; } = "";
    public string CustomerName { get; private set; } = "";

    /// <summary>Set for conversations made up by a demo visitor. Nobody but that visitor and the shop's own staff sees them.</summary>
    public Guid? VisitorId { get; private set; }
    public string LastMessagePreview { get; private set; } = "";
    public DateTimeOffset LastMessageAt { get; private set; }
    public int UnreadCount { get; private set; }

    /// <summary>From the latest sorted customer message.</summary>
    public MessageCategory? Category { get; private set; }
    public LabelConfidence? CategoryConfidence { get; private set; }

    /// <summary>The customer is waiting for an urgent answer.</summary>
    public bool IsUrgent { get; private set; }

    /// <summary>Concurrency token, so simultaneous updates can't silently overwrite each other.</summary>
    public byte[] Version { get; private set; } = [];

    public bool HasCustomerName => CustomerName != NoName;

    private Conversation() { }

    public static Conversation Start(ChannelKind channel, string platformChatId, string customerName, Guid? visitorId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformChatId);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(platformChatId.Length, MaxChatIdLength);

        return new Conversation
        {
            Id = Guid.CreateVersion7(),
            Channel = channel,
            PlatformChatId = platformChatId,
            CustomerName = CleanName(customerName),
            VisitorId = visitorId,
        };
    }

    public Message Receive(ExternalMessageKey key, string customerName, string text, DateTimeOffset sentAt)
    {
        if (key.Channel != Channel)
        {
            throw new ArgumentException("The message belongs to a different channel.", nameof(key));
        }

        if (!string.IsNullOrWhiteSpace(customerName))
        {
            CustomerName = CleanName(customerName);
        }

        UnreadCount++;
        Touch(text, sentAt);
        return Message.Inbound(this, key, text, sentAt);
    }

    /// <summary>Queues an agent's reply. Replying also means the agent has read the thread.</summary>
    public Message Reply(Guid messageId, string text, DateTimeOffset now)
    {
        var message = Message.Outbound(this, messageId, text, now);
        UnreadCount = 0;
        IsUrgent = false;
        Touch(message.Text, now);
        return message;
    }

    public void Label(MessageLabel label, bool alreadyAnswered)
    {
        Category = label.Category;
        CategoryConfidence = label.Confidence;
        IsUrgent = label.IsUrgent && !alreadyAnswered;
    }

    public void MarkRead() => UnreadCount = 0;

    private void Touch(string text, DateTimeOffset at)
    {
        LastMessagePreview = Truncate(text, MaxPreviewLength);
        LastMessageAt = at > LastMessageAt ? at : LastMessageAt;
    }

    private static string CleanName(string name) =>
        string.IsNullOrWhiteSpace(name) ? NoName : Truncate(name.Trim(), MaxCustomerNameLength);

    private static string Truncate(string value, int max)
    {
        if (value.Length <= max)
        {
            return value;
        }

        // Don't cut an emoji (surrogate pair) in half.
        var end = char.IsHighSurrogate(value[max - 1]) ? max - 1 : max;
        return value[..end];
    }
}
