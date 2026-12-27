using MediatR;
using Microsoft.EntityFrameworkCore;
using Pasal.Application.Channels;
using Pasal.Domain.Messaging;

namespace Pasal.Application.Inbox;

/// <summary>Turns the oldest pending raw event into messages. Returns false when nothing is due.</summary>
public sealed record ProcessNextWebhookCommand : IRequest<bool>;

public sealed class ProcessNextWebhookHandler(
    IPasalDb db, IEnumerable<IChannelAdapter> adapters, IInboxNotifier notifier, IWorkSignal signal, TimeProvider clock)
    : IRequestHandler<ProcessNextWebhookCommand, bool>
{
    public async Task<bool> Handle(ProcessNextWebhookCommand request, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var pending = await db.WebhookEvents
            .Where(e => e.Status == WebhookEventStatus.Pending && e.NextAttemptAt <= now)
            .OrderBy(e => e.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (pending is null)
        {
            return false;
        }

        HashSet<Guid> changed;
        try
        {
            changed = await ApplyAsync(pending, cancellationToken);
            pending.MarkProcessed();
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            db.ChangeTracker.Clear();
            var failed = await db.WebhookEvents.SingleAsync(e => e.Id == pending.Id, cancellationToken);
            // Only the type: exception messages can contain customer text.
            failed.MarkAttemptFailed(ex.GetType().Name, clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }

        if (changed.Count > 0)
        {
            signal.SortingReady();
            signal.DownloadsReady();
        }

        foreach (var id in changed)
        {
            await notifier.ConversationChangedAsync(id, cancellationToken);
        }

        return true;
    }

    private async Task<HashSet<Guid>> ApplyAsync(WebhookEvent pending, CancellationToken cancellationToken)
    {
        var changed = new HashSet<Guid>();
        var seen = new HashSet<ExternalMessageKey>();
        var adapter = adapters.Single(a => a.Kind == pending.Channel);

        foreach (var inbound in adapter.Parse(pending.Payload))
        {
            var platformId = inbound.Key.PlatformMessageId;
            if (!seen.Add(inbound.Key) || await db.Messages.AnyAsync(
                m => m.Channel == pending.Channel && m.PlatformMessageId == platformId, cancellationToken))
            {
                continue;
            }

            var conversation =
                db.Conversations.Local.FirstOrDefault(c => c.Channel == pending.Channel && c.PlatformChatId == inbound.PlatformChatId)
                ?? await db.Conversations.FirstOrDefaultAsync(
                    c => c.Channel == pending.Channel && c.PlatformChatId == inbound.PlatformChatId, cancellationToken);
            if (conversation is null)
            {
                conversation = Conversation.Start(pending.Channel, inbound.PlatformChatId, inbound.CustomerName, inbound.VisitorId);
                db.Conversations.Add(conversation);
            }

            var name = inbound.CustomerName;
            if (name.Length == 0 && !conversation.HasCustomerName)
            {
                name = await adapter.GetCustomerNameAsync(inbound.PlatformChatId, cancellationToken) ?? "";
            }

            var message = conversation.Receive(inbound.Key, name, inbound.Text, inbound.SentAt);
            db.Messages.Add(message);
            if (inbound.ImageFileId is { } fileId)
            {
                db.Attachments.Add(Attachment.For(message, fileId, clock.GetUtcNow()));
            }

            changed.Add(conversation.Id);
        }

        foreach (var failure in adapter.ParseFailures(pending.Payload))
        {
            if (await MarkUndeliveredAsync(failure, cancellationToken) is { } conversationId)
            {
                changed.Add(conversationId);
            }
        }

        return changed;
    }

    private async Task<Guid?> MarkUndeliveredAsync(DeliveryFailure failure, CancellationToken cancellationToken)
    {
        var channel = failure.Key.Channel;
        var platformId = failure.Key.PlatformMessageId;
        var message = await db.Messages.FirstOrDefaultAsync(
            m => m.Channel == channel && m.PlatformMessageId == platformId && m.Direction == MessageDirection.Outbound, cancellationToken);
        if (message is null
            && await db.Messages.AnyAsync(m => m.Channel == channel && m.Status == MessageStatus.Sending, cancellationToken))
        {
            // The report can overtake the answer that tells us the message's id. Try again in a moment.
            throw new InvalidOperationException("Delivery report for a message that is still being sent.");
        }

        return message?.MarkUndelivered(failure.Error) == true ? message.ConversationId : null;
    }
}
