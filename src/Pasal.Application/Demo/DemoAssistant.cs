using Pasal.Application.Ai;
using Pasal.Domain.Messaging;
using Pasal.Domain.Sales;

namespace Pasal.Application.Demo;

/// <summary>Answers the demo's own messages from <see cref="DemoScript"/>, and anything else with real AI while the budget lasts.</summary>
public sealed class DemoAssistant(IAiAssistant ai, IAiBudget budget, VisitorLimits limits, ICurrentVisitor visitor) : IAiAssistant
{
    public bool IsEnabled => true;

    public async Task<MessageLabel> SortAsync(IReadOnlyList<ChatLine> conversation, CancellationToken cancellationToken)
    {
        if (LastFromCustomer(conversation) is { } line)
        {
            return line.Label;
        }

        await TakeAsync(cancellationToken);
        return await ai.SortAsync(conversation, cancellationToken);
    }

    public async Task<DraftReply> DraftReplyAsync(
        IReadOnlyList<ChatLine> conversation, ShopKnowledge shop, CancellationToken cancellationToken)
    {
        if (LastFromCustomer(conversation) is { } line)
        {
            var sources = shop.Products.Where(p => line.Sources.Contains(p.Name)).Select(ShopKnowledge.IdOf)
                .Concat(shop.Faq.Where(f => line.Sources.Contains(f.Question)).Select(ShopKnowledge.IdOf))
                .ToList();
            // If the owner changed the catalog since, the reply may be wrong, so ask for a check.
            return new DraftReply(line.Reply, sources, FullyAnswered: sources.Count == line.Sources.Length, IsSaved: true);
        }

        await TakeAsync(cancellationToken);
        return await ai.DraftReplyAsync(conversation, shop, cancellationToken);
    }

    public async Task<OrderReading> ReadOrderAsync(
        IReadOnlyList<ChatLine> conversation, ShopKnowledge shop, CancellationToken cancellationToken)
    {
        // A visitor's own words can change the order, so the saved one only fits a chat without any.
        if (conversation.Where(l => l.FromCustomer).All(l => DemoScript.Find(l.Text) is not null))
        {
            var order = LastFromCustomer(conversation)?.Order;
            var product = shop.Products.FirstOrDefault(p => p.Name == order?.Product);
            return new OrderReading(
                product is null ? [] : [new OrderReadingLine(ShopKnowledge.IdOf(product), 1, order!.Options)],
                order?.Name, order?.Phone, order?.Address, []);
        }

        await TakeAsync(cancellationToken);
        return await ai.ReadOrderAsync(conversation, shop, cancellationToken);
    }

    public async Task<PaymentReading> ReadPaymentAsync(byte[] image, string contentType, CancellationToken cancellationToken)
    {
        if (image.AsSpan().SequenceEqual(DemoScript.Receipt))
        {
            return DemoScript.ReceiptReading;
        }

        await TakeAsync(cancellationToken);
        return await ai.ReadPaymentAsync(image, contentType, cancellationToken);
    }

    private static DemoLine? LastFromCustomer(IReadOnlyList<ChatLine> conversation) =>
        conversation.LastOrDefault(l => l.FromCustomer) is { } last ? DemoScript.Find(last.Text) : null;

    private async Task TakeAsync(CancellationToken cancellationToken)
    {
        if (!ai.IsEnabled
            || (visitor.Id is not null && !limits.TryTakeAiAnswer(visitor.Address))
            || !await budget.TryTakeAsync(cancellationToken))
        {
            throw AiException.Limit();
        }
    }
}
