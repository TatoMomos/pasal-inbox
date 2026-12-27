using MediatR;
using Microsoft.EntityFrameworkCore;
using Pasal.Application.Ai;
using Pasal.Application.Inbox;
using Pasal.Domain.Messaging;
using Pasal.Domain.Sales;

namespace Pasal.Application.Sales;

public enum SalesOutcome
{
    Done,
    NotFound,

    /// <summary>Someone else changed it first, or its state doesn't allow this.</summary>
    Conflict,

    /// <summary>The request names a product that doesn't exist.</summary>
    Invalid,
    AiUnavailable,
    AiLimitReached,

    /// <summary>The payment has issues the agent hasn't accepted.</summary>
    NeedsReview,
}

/// <summary>
/// Starts a draft order, or refills the conversation's open draft. With <paramref name="UseAi"/> it is
/// filled in from the conversation; otherwise it starts empty.
/// </summary>
public sealed record DraftOrderCommand(Guid ConversationId, bool UseAi) : IRequest<SalesOutcome>;

public sealed class DraftOrderHandler(IPasalDb db, IAiAssistant ai, IInboxNotifier notifier, TimeProvider clock)
    : IRequestHandler<DraftOrderCommand, SalesOutcome>
{
    public async Task<SalesOutcome> Handle(DraftOrderCommand request, CancellationToken cancellationToken)
    {
        var last = await db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == request.ConversationId)
            .OrderByDescending(m => m.Sequence)
            .FirstOrDefaultAsync(cancellationToken);
        if (last is null)
        {
            return SalesOutcome.NotFound;
        }

        List<OrderItem> items = [];
        var delivery = new DeliveryDetails("", "", "");
        var notes = "";
        if (request.UseAi)
        {
            if (!ai.IsEnabled)
            {
                return SalesOutcome.AiUnavailable;
            }

            var conversation = await ConversationHistory.UpToAsync(db, last, cancellationToken);
            var shop = await ShopData.LoadAsync(db, cancellationToken);
            try
            {
                (items, delivery, notes) = OrderReader.Check(await ai.ReadOrderAsync(conversation, shop, cancellationToken), shop, conversation);
            }
            catch (AiException ex)
            {
                return ex.LimitReached ? SalesOutcome.AiLimitReached : SalesOutcome.AiUnavailable;
            }
        }

        var now = clock.GetUtcNow();
        var order = await db.Orders.Include(o => o.Lines).FirstOrDefaultAsync(
            o => o.ConversationId == request.ConversationId && o.Status == OrderStatus.Draft, cancellationToken);
        if (order is null)
        {
            order = Order.Draft(request.ConversationId, now);
            db.Orders.Add(order);
        }
        else if (!request.UseAi)
        {
            // An empty draft must not wipe one that's already being filled in.
            return SalesOutcome.Done;
        }

        // The fee depends on the shop's policy, so the agent sets it. Keep it when refilling.
        order.Edit(items, delivery, order.DeliveryFee, notes, now);
        return await db.SaveSalesAsync(notifier, request.ConversationId, cancellationToken);
    }
}

public sealed record EditedLine(int ProductId, int Quantity, string Options);

public sealed record EditOrderCommand(
    Guid OrderId, string Version, IReadOnlyList<EditedLine> Lines, DeliveryDetails Delivery, decimal DeliveryFee) : IRequest<SalesOutcome>;

public sealed class EditOrderHandler(IPasalDb db, IInboxNotifier notifier, TimeProvider clock)
    : IRequestHandler<EditOrderCommand, SalesOutcome>
{
    public async Task<SalesOutcome> Handle(EditOrderCommand request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == request.OrderId, cancellationToken);
        if (order is null)
        {
            return SalesOutcome.NotFound;
        }

        if (order.Status != OrderStatus.Draft || Convert.ToBase64String(order.Version) != request.Version)
        {
            return SalesOutcome.Conflict;
        }

        var ids = request.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);
        if (products.Count != ids.Count)
        {
            return SalesOutcome.Invalid;
        }

        order.Edit(
            request.Lines.Select(l => new OrderItem(products[l.ProductId], l.Quantity, l.Options)).ToList(),
            request.Delivery, request.DeliveryFee, order.Notes, clock.GetUtcNow());
        return await db.SaveSalesAsync(notifier, order.ConversationId, cancellationToken);
    }
}

public sealed record OrderActionCommand(Guid OrderId, string Version, OrderAction Action) : IRequest<SalesOutcome>;

public sealed class OrderActionHandler(IPasalDb db, IInboxNotifier notifier, TimeProvider clock)
    : IRequestHandler<OrderActionCommand, SalesOutcome>
{
    public async Task<SalesOutcome> Handle(OrderActionCommand request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == request.OrderId, cancellationToken);
        if (order is null)
        {
            return SalesOutcome.NotFound;
        }

        // The version makes sure the agent confirms the order they were looking at.
        return Convert.ToBase64String(order.Version) == request.Version && order.TryApply(request.Action, clock.GetUtcNow())
            ? await db.SaveSalesAsync(notifier, order.ConversationId, cancellationToken)
            : SalesOutcome.Conflict;
    }
}

internal static class ShopData
{
    /// <summary>A fixed order keeps the prompt identical between calls, so it can be cached.</summary>
    public static async Task<ShopKnowledge> LoadAsync(IPasalDb db, CancellationToken cancellationToken) => new(
        await db.Products.AsNoTracking().OrderBy(p => p.Id).ToListAsync(cancellationToken),
        await db.FaqEntries.AsNoTracking().OrderBy(f => f.Id).ToListAsync(cancellationToken));
}

internal static class SalesUpdates
{
    public static async Task<SalesOutcome> SaveSalesAsync(
        this IPasalDb db, IInboxNotifier notifier, Guid conversationId, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Changed at the same moment, or a second open draft for the conversation.
            return SalesOutcome.Conflict;
        }

        await notifier.ConversationChangedAsync(conversationId, cancellationToken);
        return SalesOutcome.Done;
    }
}
