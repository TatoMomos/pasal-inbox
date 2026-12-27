using MediatR;
using Microsoft.EntityFrameworkCore;
using Pasal.Application.Channels;
using Pasal.Domain.Messaging;

namespace Pasal.Application.Inbox;

/// <summary>Sends the oldest queued reply. Returns false when nothing is due.</summary>
public sealed record SendNextMessageCommand : IRequest<bool>;

public sealed class SendNextMessageHandler(
    IPasalDb db, IEnumerable<IChannelAdapter> adapters, IInboxNotifier notifier, TimeProvider clock)
    : IRequestHandler<SendNextMessageCommand, bool>
{
    public async Task<bool> Handle(SendNextMessageCommand request, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        // A reply waiting for a retry holds back later replies in the same conversation, so order is kept.
        var message = await db.Messages
            .Where(m => m.Status == MessageStatus.Queued && m.NextAttemptAt <= now)
            .Where(m => !db.Messages.Any(earlier =>
                earlier.ConversationId == m.ConversationId
                && earlier.Status == MessageStatus.Queued
                && earlier.Sequence < m.Sequence))
            .OrderBy(m => m.Sequence)
            .FirstOrDefaultAsync(cancellationToken);
        if (message is null)
        {
            return false;
        }

        var chatId = await db.Conversations
            .Where(c => c.Id == message.ConversationId)
            .Select(c => c.PlatformChatId)
            .SingleAsync(cancellationToken);

        message.BeginSending(now);
        await db.SaveChangesAsync(cancellationToken);

        var result = await SendAsync(message, chatId, cancellationToken);
        if (result.Key is { } key)
        {
            message.MarkSent(key, clock.GetUtcNow());
        }
        else
        {
            message.MarkSendFailed(result.Error ?? "Unknown error", result.CanRetry, clock.GetUtcNow(), result.RetryAfter);
        }

        // The platform has already answered, so record it even if the app is shutting down.
        await db.SaveChangesAsync(CancellationToken.None);
        await notifier.ConversationChangedAsync(message.ConversationId, cancellationToken);
        return true;
    }

    private async Task<SendResult> SendAsync(Message message, string chatId, CancellationToken cancellationToken)
    {
        try
        {
            var adapter = adapters.Single(a => a.Kind == message.Channel);
            return await adapter.SendAsync(new OutboundMessage(chatId, message.Text), cancellationToken);
        }
        catch (Exception ex)
        {
            return SendResult.Failed($"Delivery not confirmed ({ex.GetType().Name}).", canRetry: false);
        }
    }
}

/// <summary>Flags replies interrupted by a crash, so an agent can check before sending again.</summary>
public sealed record RecoverInterruptedSendsCommand : IRequest;

public sealed class RecoverInterruptedSendsHandler(IPasalDb db, TimeProvider clock)
    : IRequestHandler<RecoverInterruptedSendsCommand>
{
    public async Task Handle(RecoverInterruptedSendsCommand request, CancellationToken cancellationToken)
    {
        var interrupted = await db.Messages.Where(m => m.Status == MessageStatus.Sending).ToListAsync(cancellationToken);
        foreach (var message in interrupted)
        {
            message.MarkSendFailed("Delivery not confirmed (the app restarted while sending).", canRetry: false, clock.GetUtcNow());
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
