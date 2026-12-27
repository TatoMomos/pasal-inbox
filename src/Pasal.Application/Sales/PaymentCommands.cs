using MediatR;
using Microsoft.EntityFrameworkCore;
using Pasal.Application.Inbox;
using Pasal.Domain.Sales;

namespace Pasal.Application.Sales;

/// <summary>An agent confirms the money arrived. This is the only way an order becomes paid.</summary>
/// <param name="AcceptedIssues">The issues the agent saw and accepted. A new one stops the payment.</param>
public sealed record VerifyPaymentCommand(Guid PaymentId, Guid OrderId, IReadOnlyList<PaymentIssue> AcceptedIssues) : IRequest<SalesOutcome>;

public sealed class VerifyPaymentHandler(IPasalDb db, IInboxNotifier notifier, TimeProvider clock)
    : IRequestHandler<VerifyPaymentCommand, SalesOutcome>
{
    public async Task<SalesOutcome> Handle(VerifyPaymentCommand request, CancellationToken cancellationToken)
    {
        var proof = await db.PaymentProofs.FirstOrDefaultAsync(p => p.Id == request.PaymentId, cancellationToken);
        var order = await db.Orders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == request.OrderId, cancellationToken);
        if (proof is null || order is null)
        {
            return SalesOutcome.NotFound;
        }

        var issues = proof.Check(order, await db.IsTransactionSeenBeforeAsync(proof, cancellationToken));
        if (issues.Except(request.AcceptedIssues).Any())
        {
            return SalesOutcome.NeedsReview;
        }

        return proof.TryVerify(order, clock.GetUtcNow())
            ? await db.SaveSalesAsync(notifier, order.ConversationId, cancellationToken)
            : SalesOutcome.Conflict;
    }
}

public sealed record RejectPaymentCommand(Guid PaymentId) : IRequest<SalesOutcome>;

public sealed class RejectPaymentHandler(IPasalDb db, IInboxNotifier notifier) : IRequestHandler<RejectPaymentCommand, SalesOutcome>
{
    public async Task<SalesOutcome> Handle(RejectPaymentCommand request, CancellationToken cancellationToken)
    {
        var proof = await db.PaymentProofs.FirstOrDefaultAsync(p => p.Id == request.PaymentId, cancellationToken);
        return proof is null ? SalesOutcome.NotFound
            : proof.TryReject() ? await db.SaveSalesAsync(notifier, proof.ConversationId, cancellationToken)
            : SalesOutcome.Conflict;
    }
}
