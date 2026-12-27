using MediatR;
using Microsoft.EntityFrameworkCore;
using Pasal.Domain.Messaging;

namespace Pasal.Application.Inbox;

/// <summary>
/// Queues a reply. The client picks the message id, so repeating a request (double click,
/// network retry) returns the first message instead of sending a second one.
/// Returns null when the conversation doesn't exist.
/// </summary>
public sealed record SendReplyCommand(Guid ConversationId, Guid MessageId, string Text) : IRequest<MessageDto?>;

public sealed class SendReplyHandler(IPasalDb db, IInboxNotifier notifier, IWorkSignal signal, TimeProvider clock)
    : IRequestHandler<SendReplyCommand, MessageDto?>
{
    public async Task<MessageDto?> Handle(SendReplyCommand request, CancellationToken cancellationToken)
    {
        Message? reply = null;
        var found = await db.UpdateConversationAsync(request.ConversationId, async conversation =>
        {
            reply = await db.Messages.FirstOrDefaultAsync(
                m => m.Id == request.MessageId && m.ConversationId == request.ConversationId, cancellationToken);
            if (reply is null)
            {
                reply = conversation.Reply(request.MessageId, request.Text, clock.GetUtcNow());
                db.Messages.Add(reply);
            }
        }, cancellationToken);
        if (!found || reply is null)
        {
            return null;
        }

        signal.OutboundReady();
        await notifier.ConversationChangedAsync(request.ConversationId, cancellationToken);
        return MessageDto.From(reply);
    }
}

public sealed record MarkReadCommand(Guid ConversationId) : IRequest<bool>;

public sealed class MarkReadHandler(IPasalDb db, IInboxNotifier notifier) : IRequestHandler<MarkReadCommand, bool>
{
    public async Task<bool> Handle(MarkReadCommand request, CancellationToken cancellationToken)
    {
        var changed = false;
        var found = await db.UpdateConversationAsync(request.ConversationId, conversation =>
        {
            changed = conversation.UnreadCount > 0;
            conversation.MarkRead();
            return Task.CompletedTask;
        }, cancellationToken);
        if (changed)
        {
            await notifier.ConversationChangedAsync(request.ConversationId, cancellationToken);
        }

        return found;
    }
}

internal static class ConversationUpdates
{
    private const int MaxTries = 3;

    /// <summary>Loads, changes and saves a conversation, starting over if someone else saved it first.</summary>
    public static async Task<bool> UpdateConversationAsync(
        this IPasalDb db, Guid id, Func<Conversation, Task> change, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var conversation = await db.Conversations.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
            if (conversation is null)
            {
                return false;
            }

            await change(conversation);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return true;
            }
            catch (DbUpdateException) when (attempt < MaxTries)
            {
                // A concurrent update, or the same reply submitted twice at once.
                db.ChangeTracker.Clear();
            }
        }
    }
}
