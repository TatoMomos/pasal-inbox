using MediatR;
using Microsoft.EntityFrameworkCore;
using Pasal.Domain.Messaging;

namespace Pasal.Application.Inbox;

/// <summary>
/// Queues a reply. The client picks the message id, so repeating a request (double click,
/// network retry) returns the first message instead of sending a second one.
/// </summary>
public sealed record SendReplyCommand(Guid ConversationId, Guid MessageId, string Text, Guid? SuggestionId = null) : IRequest<SendReplyResult>;

/// <summary>Message is null when the conversation doesn't exist or the suggestion was already sent.</summary>
public sealed record SendReplyResult(MessageDto? Message, bool SuggestionAlreadySent = false, ChannelKind? TooLongFor = null);

public sealed class SendReplyHandler(IPasalDb db, IInboxNotifier notifier, IWorkSignal signal, TimeProvider clock)
    : IRequestHandler<SendReplyCommand, SendReplyResult>
{
    public async Task<SendReplyResult> Handle(SendReplyCommand request, CancellationToken cancellationToken)
    {
        Message? reply = null;
        var alreadySent = false;
        ChannelKind? tooLongFor = null;
        var found = await db.UpdateConversationAsync(request.ConversationId, async conversation =>
        {
            reply = await db.Messages.FirstOrDefaultAsync(
                m => m.Id == request.MessageId && m.ConversationId == request.ConversationId, cancellationToken);
            if (reply is null)
            {
                var suggestion = request.SuggestionId is null ? null : await db.Suggestions.FirstOrDefaultAsync(
                    s => s.Id == request.SuggestionId && s.ConversationId == request.ConversationId, cancellationToken);
                alreadySent = suggestion?.Status == SuggestionStatus.Sent;
                if (alreadySent)
                {
                    return;
                }

                if (!ReplyLimit.Allows(conversation.Channel, request.Text))
                {
                    tooLongFor = conversation.Channel;
                    return;
                }

                reply = conversation.Reply(request.MessageId, request.Text, clock.GetUtcNow());
                db.Messages.Add(reply);
                suggestion?.MarkSent(reply);
            }
        }, cancellationToken);
        if (!found || reply is null)
        {
            return new SendReplyResult(null, alreadySent, tooLongFor);
        }

        signal.OutboundReady();
        await notifier.ConversationChangedAsync(request.ConversationId, cancellationToken);
        return new SendReplyResult(MessageDto.From(reply));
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
