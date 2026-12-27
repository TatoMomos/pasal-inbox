using MediatR;
using Microsoft.EntityFrameworkCore;
using Pasal.Domain.Messaging;

namespace Pasal.Application.Inbox;

/// <summary>Saves a raw event once. Redelivered events are accepted and ignored.</summary>
public sealed record ReceiveWebhookCommand(ChannelKind Channel, string EventKey, string Payload) : IRequest;

public sealed class ReceiveWebhookHandler(IPasalDb db, IWorkSignal signal, TimeProvider clock)
    : IRequestHandler<ReceiveWebhookCommand>
{
    public async Task Handle(ReceiveWebhookCommand request, CancellationToken cancellationToken)
    {
        if (await ExistsAsync(request, cancellationToken))
        {
            return;
        }

        db.WebhookEvents.Add(WebhookEvent.Create(request.Channel, request.EventKey, request.Payload, clock.GetUtcNow()));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Two deliveries raced and the unique index stopped the second one.
            db.ChangeTracker.Clear();
            if (!await ExistsAsync(request, cancellationToken))
            {
                throw;
            }
        }

        signal.InboundReady();
    }

    private Task<bool> ExistsAsync(ReceiveWebhookCommand request, CancellationToken cancellationToken) =>
        db.WebhookEvents.AnyAsync(e => e.Channel == request.Channel && e.EventKey == request.EventKey, cancellationToken);
}
