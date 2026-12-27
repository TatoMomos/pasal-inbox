namespace Pasal.Domain.Messaging;

public enum MessageCategory
{
    Other = 0,
    Order = 1,
    PriceQuestion = 2,
    DeliveryQuestion = 3,
    Complaint = 4,
    Spam = 5,
}

public enum CustomerLanguage
{
    Other = 0,
    English = 1,
    Nepali = 2,
    RomanizedNepali = 3,
    Mixed = 4,
}

public enum LabelConfidence
{
    Low = 0,
    Medium = 1,
    High = 2,
}

public enum SortState
{
    /// <summary>Not for sorting: replies, and messages from before sorting existed.</summary>
    None = 0,
    Pending = 1,
    Done = 2,
    Failed = 3,

    /// <summary>A newer message in the same conversation was sorted instead.</summary>
    Skipped = 4,
}

/// <summary>What the AI thinks a customer message is about.</summary>
public sealed record MessageLabel(MessageCategory Category, bool IsUrgent, CustomerLanguage Language, LabelConfidence Confidence);
