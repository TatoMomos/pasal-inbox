using MediatR;
using Microsoft.EntityFrameworkCore;
using Pasal.Application.Ai;
using Pasal.Domain.Messaging;

namespace Pasal.Application.Inbox;

/// <summary>
/// Labels the newest unsorted message of one conversation. Earlier unsorted messages are skipped:
/// they are part of the context, so a burst of messages costs one AI call. Returns false when nothing is due.
/// </summary>
public sealed record SortNextMessageCommand : IRequest<bool>;

public sealed class SortNextMessageHandler(IPasalDb db, IAiAssistant ai, IInboxNotifier notifier, TimeProvider clock)
    : IRequestHandler<SortNextMessageCommand, bool>
{
    public async Task<bool> Handle(SortNextMessageCommand request, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var due = await db.Messages
            .Where(m => m.SortState == SortState.Pending && m.NextSortAt <= now)
            .OrderBy(m => m.Sequence)
            .Select(m => (Guid?)m.ConversationId)
            .FirstOrDefaultAsync(cancellationToken);
        if (due is not { } conversationId)
        {
            return false;
        }

        var target = await db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.SortState == SortState.Pending)
            .OrderByDescending(m => m.Sequence)
            .FirstAsync(cancellationToken);

        MessageLabel? label = null;
        var canRetry = false;
        try
        {
            label = await ai.SortAsync(await ConversationHistory.UpToAsync(db, target, cancellationToken), cancellationToken);
        }
        catch (AiException ex)
        {
            canRetry = ex.CanRetry;
        }

        await db.UpdateConversationAsync(conversationId, async conversation =>
        {
            var unsorted = await db.Messages
                .Where(m => m.ConversationId == conversationId && m.SortState == SortState.Pending && m.Sequence <= target.Sequence)
                .ToListAsync(cancellationToken);
            foreach (var message in unsorted)
            {
                if (message.Id != target.Id)
                {
                    message.SkipSorting();
                }
                else if (label is null)
                {
                    message.MarkSortFailed(canRetry, clock.GetUtcNow());
                }
                else
                {
                    message.Label(label);
                }
            }

            if (label is not null)
            {
                var answered = await db.Messages.AnyAsync(
                    m => m.ConversationId == conversationId && m.Direction == MessageDirection.Outbound && m.Sequence > target.Sequence,
                    cancellationToken);
                conversation.Label(label, answered);
            }
        }, cancellationToken);

        await notifier.ConversationChangedAsync(conversationId, cancellationToken);
        return true;
    }
}
