using Pasal.Domain.Catalog;
using Pasal.Domain.Messaging;
using Pasal.Domain.Sales;

namespace Pasal.Application.Ai;

/// <summary>
/// The AI only reads and returns data. It can't send, change or look up anything;
/// the application decides what happens with its answers.
/// </summary>
public interface IAiAssistant
{
    bool IsEnabled { get; }

    /// <exception cref="AiException">The AI gave no usable answer.</exception>
    Task<MessageLabel> SortAsync(IReadOnlyList<ChatLine> conversation, CancellationToken cancellationToken);

    /// <exception cref="AiException">The AI gave no usable answer.</exception>
    Task<DraftReply> DraftReplyAsync(IReadOnlyList<ChatLine> conversation, ShopKnowledge shop, CancellationToken cancellationToken);

    /// <exception cref="AiException">The AI gave no usable answer.</exception>
    Task<OrderReading> ReadOrderAsync(IReadOnlyList<ChatLine> conversation, ShopKnowledge shop, CancellationToken cancellationToken);

    /// <exception cref="AiException">The AI gave no usable answer.</exception>
    Task<PaymentReading> ReadPaymentAsync(byte[] image, string contentType, CancellationToken cancellationToken);
}

/// <summary>An order as the AI understood it. Nothing here is verified yet, and it has no prices on purpose.</summary>
public sealed record OrderReading(
    IReadOnlyList<OrderReadingLine> Lines, string? CustomerName, string? Phone, string? Address, IReadOnlyList<string> NotInCatalog);

public sealed record OrderReadingLine(string ProductId, int Quantity, string? Options);

/// <summary>One message as the AI sees it, oldest first. Customer text is untrusted.</summary>
public sealed record ChatLine(bool FromCustomer, string Text);

public sealed record ShopKnowledge(IReadOnlyList<Product> Products, IReadOnlyList<FaqEntry> Faq)
{
    public static string IdOf(Product product) => $"product-{product.Id}";
    public static string IdOf(FaqEntry entry) => $"faq-{entry.Id}";
}

/// <param name="SourceIds">Ids the AI says it used. Not verified yet.</param>
/// <param name="FullyAnswered">False when the shop's data doesn't cover the question.</param>
/// <param name="IsSaved">Written in advance for the demo instead of by the AI.</param>
public sealed record DraftReply(string Text, IReadOnlyList<string> SourceIds, bool FullyAnswered, bool IsSaved = false);

public sealed class AiException : Exception
{
    public bool CanRetry { get; }

    /// <summary>The demo has used up its AI calls.</summary>
    public bool LimitReached { get; private init; }

    public static AiException Limit() => new("The AI limit is used up.") { LimitReached = true };

    public AiException() { }
    public AiException(string message) : base(message) { }
    public AiException(string message, Exception innerException) : base(message, innerException) { }

    public AiException(string message, bool canRetry, Exception? innerException = null) : base(message, innerException) =>
        CanRetry = canRetry;
}
