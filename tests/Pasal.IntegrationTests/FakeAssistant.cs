using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Pasal.Application.Ai;
using Pasal.Domain.Messaging;
using Pasal.Domain.Sales;

namespace Pasal.IntegrationTests;

/// <summary>Answers from keywords in the latest message, so tests don't depend on each other.</summary>
public sealed class FakeAssistant : IAiAssistant
{
    public ConcurrentQueue<IReadOnlyList<ChatLine>> Drafted { get; } = new();
    public ConcurrentQueue<IReadOnlyList<ChatLine>> Sorted { get; } = new();

    public ConcurrentQueue<string> ImagesRead { get; } = new();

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

    public Task<OrderReading> ReadOrderAsync(
        IReadOnlyList<ChatLine> conversation, ShopKnowledge shop, CancellationToken cancellationToken)
    {
        var kurta = shop.Products.Single(p => p.Name == "Cotton Kurta");
        // The phone number only survives when the customer typed it, which not every test does.
        return Task.FromResult(new OrderReading([new(ShopKnowledge.IdOf(kurta), 1, "L")], "Sita", "9800000000", "Patan", []));
    }

    /// <summary>The fake Telegram puts the file name in the image, such as "pay_1500_TX1".</summary>
    public Task<PaymentReading> ReadPaymentAsync(byte[] image, string contentType, CancellationToken cancellationToken)
    {
        var name = Encoding.UTF8.GetString(image.AsSpan(3));
        ImagesRead.Enqueue(name);
        return Task.FromResult(name.Split('_') is ["pay", var amount, var transaction]
            ? new PaymentReading(true, Wallet.Esewa, decimal.Parse(amount, CultureInfo.InvariantCulture), transaction, null,
                PaymentOutcome.Completed, LabelConfidence.High)
            : new PaymentReading(false, Wallet.Other, null, null, null, PaymentOutcome.Unclear, LabelConfidence.High));
    }
}
