using System.Collections.Concurrent;
using Pasal.Application.Ai;
using Pasal.Domain.Messaging;

namespace Pasal.IntegrationTests;

/// <summary>Answers from keywords in the latest message, so tests don't depend on each other.</summary>
public sealed class FakeAssistant : IAiAssistant
{
    public ConcurrentQueue<IReadOnlyList<ChatLine>> Drafted { get; } = new();
    public ConcurrentQueue<IReadOnlyList<ChatLine>> Sorted { get; } = new();

    public bool IsEnabled => true;

    public Task<MessageLabel> SortAsync(IReadOnlyList<ChatLine> conversation, CancellationToken cancellationToken)
    {
        Sorted.Enqueue(conversation);
        var text = conversation[^1].Text;
        return text.Contains("unsortable", StringComparison.Ordinal)
            ? throw new AiException("test", canRetry: false)
            : Task.FromResult(new MessageLabel(
                text.Contains("broken", StringComparison.Ordinal) ? MessageCategory.Complaint : MessageCategory.PriceQuestion,
                text.Contains("broken", StringComparison.Ordinal), CustomerLanguage.English, LabelConfidence.High));
    }

    public Task<DraftReply> DraftReplyAsync(
        IReadOnlyList<ChatLine> conversation, ShopKnowledge shop, CancellationToken cancellationToken)
    {
        Drafted.Enqueue(conversation);
        if (conversation[^1].Text.Contains("unanswerable", StringComparison.Ordinal))
        {
            throw new AiException("test", canRetry: true);
        }

        var kurta = shop.Products.Single(p => p.Name == "Cotton Kurta");
        return Task.FromResult(new DraftReply("Rs 1500 ho", [ShopKnowledge.IdOf(kurta)], true));
    }
}
