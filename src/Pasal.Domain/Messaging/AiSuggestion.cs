namespace Pasal.Domain.Messaging;

public enum SuggestionStatus
{
    Proposed = 0,
    Sent = 1,
    Discarded = 2,
}

/// <summary>A reply drafted by the AI. It reaches the customer only when an agent sends it.</summary>
public sealed class AiSuggestion
{
    public Guid Id { get; private set; }
    public Guid ConversationId { get; private set; }

    /// <summary>The customer message this answers.</summary>
    public Guid AnswersMessageId { get; private set; }

    public string Text { get; private set; } = "";

    /// <summary>Names of the products and FAQ entries it used, as they were at the time.</summary>
    public IReadOnlyList<string> Sources { get; private set; } = [];

    /// <summary>True when the shop's data may not back up the whole reply.</summary>
    public bool NeedsCheck { get; private set; }

    /// <summary>Written in advance for the demo, not by the AI.</summary>
    public bool IsSaved { get; private set; }

    public SuggestionStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The message that was sent, once an agent approved it.</summary>
    public Guid? SentMessageId { get; private set; }
    public bool WasEdited { get; private set; }

    private AiSuggestion() { }

    public static AiSuggestion Propose(
        Guid conversationId, Guid answersMessageId, string text, IReadOnlyList<string> sources, bool needsCheck, DateTimeOffset now,
        bool isSaved = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return new AiSuggestion
        {
            Id = Guid.CreateVersion7(),
            ConversationId = conversationId,
            AnswersMessageId = answersMessageId,
            Text = text.Trim(),
            Sources = sources,
            NeedsCheck = needsCheck,
            CreatedAt = now,
            IsSaved = isSaved,
        };
    }

    public void MarkSent(Message message)
    {
        if (Status == SuggestionStatus.Sent)
        {
            throw new InvalidOperationException("This suggestion was already sent.");
        }

        Status = SuggestionStatus.Sent;
        SentMessageId = message.Id;
        WasEdited = message.Text != Text;
    }

    public void Discard()
    {
        if (Status == SuggestionStatus.Proposed)
        {
            Status = SuggestionStatus.Discarded;
        }
    }
}
