using Pasal.Domain.Catalog;
using Pasal.Domain.Messaging;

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
}

/// <summary>One message as the AI sees it, oldest first. Customer text is untrusted.</summary>
public sealed record ChatLine(bool FromCustomer, string Text);

public sealed record ShopKnowledge(IReadOnlyList<Product> Products, IReadOnlyList<FaqEntry> Faq)
{
    public static string IdOf(Product product) => $"product-{product.Id}";
    public static string IdOf(FaqEntry entry) => $"faq-{entry.Id}";
}

/// <param name="SourceIds">Ids the AI says it used. Not verified yet.</param>
/// <param name="FullyAnswered">False when the shop's data doesn't cover the question.</param>
public sealed record DraftReply(string Text, IReadOnlyList<string> SourceIds, bool FullyAnswered);

public sealed class AiException : Exception
{
    public bool CanRetry { get; }

    public AiException() { }
    public AiException(string message) : base(message) { }
    public AiException(string message, Exception innerException) : base(message, innerException) { }

    public AiException(string message, bool canRetry, Exception? innerException = null) : base(message, innerException) =>
        CanRetry = canRetry;
}
