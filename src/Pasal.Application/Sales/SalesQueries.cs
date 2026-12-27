using MediatR;
using Microsoft.EntityFrameworkCore;
using Pasal.Domain.Messaging;
using Pasal.Domain.Sales;

namespace Pasal.Application.Sales;

public sealed record OrderLineDto(int ProductId, string ProductName, decimal UnitPrice, int Quantity, string Options, bool InStock);

public sealed record OrderDto(
    Guid Id, OrderStatus Status, IReadOnlyList<OrderLineDto> Lines, string CustomerName, string Phone, string Address,
    decimal DeliveryFee, decimal Total, bool IsCashOnDelivery, bool IsPaid, string Notes, IReadOnlyList<OrderDetail> Missing, string Version);

/// <param name="OrderId">The order it paid for or, while unverified, the one it seems to pay for.</param>
public sealed record PaymentDto(
    Guid Id, Guid AttachmentId, Wallet Wallet, decimal? AmountNpr, string? TransactionId, string? PaidAt,
    PaymentOutcome Outcome, LabelConfidence Confidence, PaymentProofStatus Status, Guid? OrderId, IReadOnlyList<PaymentIssue> Issues);

public sealed record SalesDto(IReadOnlyList<OrderDto> Orders, IReadOnlyList<PaymentDto> Payments);

public sealed record ProductDto(int Id, string Name, string Details, decimal PriceNpr, int Stock);

/// <summary>A conversation's orders and payment screenshots, newest first.</summary>
public sealed record GetSalesQuery(Guid ConversationId) : IRequest<SalesDto>;

public sealed class GetSalesHandler(IPasalDb db) : IRequestHandler<GetSalesQuery, SalesDto>
{
    public async Task<SalesDto> Handle(GetSalesQuery request, CancellationToken cancellationToken)
    {
        var orders = await db.Orders.AsNoTracking().Include(o => o.Lines)
            .Where(o => o.ConversationId == request.ConversationId)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync(cancellationToken);
        var proofs = await db.PaymentProofs.AsNoTracking()
            .Where(p => p.ConversationId == request.ConversationId)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync(cancellationToken);

        var productIds = orders.SelectMany(o => o.Lines).Select(l => l.ProductId).Distinct().ToList();
        var stock = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Stock, cancellationToken);

        var payments = new List<PaymentDto>();
        foreach (var proof in proofs)
        {
            var unverified = proof.Status == PaymentProofStatus.Unverified;
            var order = unverified ? proof.FindOrder(orders) : null;
            payments.Add(new PaymentDto(
                proof.Id, proof.AttachmentId, proof.Wallet, proof.AmountNpr, proof.TransactionId, proof.PaidAt,
                proof.Outcome, proof.Confidence, proof.Status, unverified ? order?.Id : proof.OrderId,
                unverified ? proof.Check(order, await db.IsTransactionSeenBeforeAsync(proof, cancellationToken)) : []));
        }

        return new SalesDto(orders.ConvertAll(o => ToDto(o, stock)), payments);
    }

    private static OrderDto ToDto(Order o, Dictionary<int, int> stock)
    {
        // Two lines can be the same product in different sizes, so compare the stock with their sum.
        var needed = o.Lines.GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        return new OrderDto(
            o.Id, o.Status,
            o.Lines.Select(l => new OrderLineDto(l.ProductId, l.ProductName, l.UnitPrice, l.Quantity, l.Options,
                stock.GetValueOrDefault(l.ProductId) >= needed[l.ProductId])).ToList(),
            o.CustomerName, o.Phone, o.Address, o.DeliveryFee, o.Total, o.IsCashOnDelivery, o.IsPaid, o.Notes, o.Missing,
            Convert.ToBase64String(o.Version));
    }
}

public sealed record GetProductsQuery : IRequest<IReadOnlyList<ProductDto>>;

public sealed class GetProductsHandler(IPasalDb db) : IRequestHandler<GetProductsQuery, IReadOnlyList<ProductDto>>
{
    public async Task<IReadOnlyList<ProductDto>> Handle(GetProductsQuery request, CancellationToken cancellationToken) =>
        await db.Products.OrderBy(p => p.Name)
            .Select(p => new ProductDto(p.Id, p.Name, p.Details, p.PriceNpr, p.Stock))
            .ToListAsync(cancellationToken);
}

internal static class PaymentLookups
{
    /// <summary>True when another screenshot, from any customer, already used this transaction.</summary>
    public static async Task<bool> IsTransactionSeenBeforeAsync(this IPasalDb db, PaymentProof proof, CancellationToken cancellationToken) =>
        proof.TransactionId is not null && await db.PaymentProofs.AnyAsync(
            p => p.TransactionId == proof.TransactionId && p.Id != proof.Id && p.Status != PaymentProofStatus.Rejected, cancellationToken);
}
