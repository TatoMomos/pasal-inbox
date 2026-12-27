using Microsoft.EntityFrameworkCore;
using Pasal.Application.Ai;
using Pasal.Domain.Messaging;

namespace Pasal.Application.Inbox;

internal static class ConversationHistory
{
    /// <summary>Enough for the current topic without paying to resend a customer's whole history.</summary>
    private const int Limit = 20;

    public static async Task<List<ChatLine>> UpToAsync(IPasalDb db, Message last, CancellationToken cancellationToken)
    {
        var lines = await db.Messages
            .Where(m => m.ConversationId == last.ConversationId && m.Sequence <= last.Sequence && m.Status != MessageStatus.Failed)
            .OrderByDescending(m => m.Sequence)
            .Take(Limit)
            .Select(m => new ChatLine(m.Direction == MessageDirection.Inbound, m.Text))
            .ToListAsync(cancellationToken);
        lines.Reverse();
        return lines;
    }
}
