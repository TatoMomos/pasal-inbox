using Pasal.Domain.Messaging;

namespace Pasal.Domain.Sales;

public enum Wallet
{
    Other = 0,
    Esewa = 1,
    Khalti = 2,
    Bank = 3,
}

/// <summary>What the screenshot says happened to the payment.</summary>
public enum PaymentOutcome
{
    Unclear = 0,
    Completed = 1,
    Pending = 2,
    Failed = 3,
}

public enum PaymentProofStatus
{
    Unverified = 0,
    Verified = 1,
    Rejected = 2,
}

public enum PaymentIssue
{
    NoOrder = 0,
    AmountMissing = 1,
    AmountMismatch = 2,
    TransactionIdMissing = 3,
    DuplicateTransaction = 4,
    NotCompleted = 5,
    HardToRead = 6,
}

/// <summary>What the AI read from an image.</summary>
public sealed record PaymentReading(
    bool IsPayment, Wallet Wallet, decimal? AmountNpr, string? TransactionId, string? PaidAt,
    PaymentOutcome Outcome, LabelConfidence Confidence);

/// <summary>A payment screenshot. It proves nothing by itself: only an agent can mark an order as paid.</summary>
public sealed class PaymentProof
{
    public const int MaxTransactionIdLength = 100;

    public Guid Id { get; private set; }
    public Guid ConversationId { get; private set; }
    public Guid AttachmentId { get; private set; }
    public Wallet Wallet { get; private set; }
    public decimal? AmountNpr { get; private set; }
    public string? TransactionId { get; private set; }

    /// <summary>As written on the screenshot; it may use Bikram Sambat dates.</summary>
    public string? PaidAt { get; private set; }
    public PaymentOutcome Outcome { get; private set; }
    public LabelConfidence Confidence { get; private set; }
    public PaymentProofStatus Status { get; private set; }

    /// <summary>The order this paid for, once an agent verified it.</summary>
    public Guid? OrderId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public byte[] Version { get; private set; } = [];

    private PaymentProof() { }

    public static PaymentProof Create(Attachment attachment, PaymentReading reading, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        ConversationId = attachment.ConversationId,
        AttachmentId = attachment.Id,
        Wallet = reading.Wallet,
        AmountNpr = reading.AmountNpr is > 0 and < 100_000_000 ? Math.Round(reading.AmountNpr.Value, 2) : null,
        TransactionId = NormalizeId(reading.TransactionId),
        PaidAt = Limit(reading.PaidAt?.Trim()),
        Outcome = reading.Outcome,
        Confidence = reading.Confidence,
        CreatedAt = now,
    };

    /// <summary>The order this most likely pays for: the exact amount first, otherwise the newest one waiting.</summary>
    public Order? FindOrder(IEnumerable<Order> orders)
    {
        var waiting = orders.Where(o => o.Status == OrderStatus.AwaitingPayment).OrderByDescending(o => o.CreatedAt).ToList();
        return waiting.Find(o => o.Total == AmountNpr) ?? waiting.FirstOrDefault();
    }

    /// <summary>Reasons an agent should look closer before accepting the payment.</summary>
    public IReadOnlyList<PaymentIssue> Check(Order? order, bool transactionSeenBefore)
    {
        var issues = new List<PaymentIssue>();
        if (order is null)
        {
            issues.Add(PaymentIssue.NoOrder);
        }

        if (AmountNpr is null)
        {
            issues.Add(PaymentIssue.AmountMissing);
        }
        else if (order is not null && order.Total != AmountNpr)
        {
            issues.Add(PaymentIssue.AmountMismatch);
        }

        if (TransactionId is null)
        {
            issues.Add(PaymentIssue.TransactionIdMissing);
        }
        else if (transactionSeenBefore)
        {
            issues.Add(PaymentIssue.DuplicateTransaction);
        }

        if (Outcome != PaymentOutcome.Completed)
        {
            issues.Add(PaymentIssue.NotCompleted);
        }

        if (Confidence == LabelConfidence.Low)
        {
            issues.Add(PaymentIssue.HardToRead);
        }

        return issues;
    }

    public bool TryVerify(Order order, DateTimeOffset now)
    {
        if (Status != PaymentProofStatus.Unverified || order.ConversationId != ConversationId || !order.TryMarkPaid(now))
        {
            return false;
        }

        Status = PaymentProofStatus.Verified;
        OrderId = order.Id;
        return true;
    }

    public bool TryReject()
    {
        if (Status != PaymentProofStatus.Unverified)
        {
            return false;
        }

        Status = PaymentProofStatus.Rejected;
        return true;
    }

    /// <summary>Same id however it was spaced or cased, so a reused screenshot is recognised.</summary>
    private static string? NormalizeId(string? id)
    {
        var clean = string.Concat((id ?? "").Where(char.IsLetterOrDigit)).ToUpperInvariant();
        return clean.Length == 0 ? null : Limit(clean);
    }

    private static string? Limit(string? value) =>
        string.IsNullOrEmpty(value) ? null : value.Length <= MaxTransactionIdLength ? value : value[..MaxTransactionIdLength];
}
