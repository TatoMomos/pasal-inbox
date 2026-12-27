using MediatR;
using Microsoft.EntityFrameworkCore;
using Pasal.Domain.Messaging;

namespace Pasal.Application.Inbox;

public sealed record ConversationDto(
    Guid Id, ChannelKind Channel, string CustomerName, string LastMessagePreview, DateTimeOffset LastMessageAt, int UnreadCount,
    MessageCategory? Category, LabelConfidence? CategoryConfidence, bool IsUrgent);

public sealed record MessageDto(
    Guid Id, MessageDirection Direction, string Text, DateTimeOffset SentAt, MessageStatus Status, string? Error,
    ImageDto? Image = null)
{
    public static MessageDto From(Message m) => new(m.Id, m.Direction, m.Text, m.SentAt, m.Status, m.Error);
}

/// <summary>An image in a message. It can be shown once its state is Stored.</summary>
public sealed record ImageDto(Guid Id, AttachmentState State);

public sealed record GetConversationsQuery : IRequest<IReadOnlyList<ConversationDto>>;

public sealed class GetConversationsHandler(IPasalDb db)
    : IRequestHandler<GetConversationsQuery, IReadOnlyList<ConversationDto>>
{
    private const int Limit = 100;

    public async Task<IReadOnlyList<ConversationDto>> Handle(GetConversationsQuery request, CancellationToken cancellationToken) =>
        await db.Conversations
            .OrderByDescending(c => c.LastMessageAt)
            .Take(Limit)
            .Select(c => new ConversationDto(c.Id, c.Channel, c.CustomerName, c.LastMessagePreview, c.LastMessageAt, c.UnreadCount,
                c.Category, c.CategoryConfidence, c.IsUrgent))
            .ToListAsync(cancellationToken);
}

/// <summary>The latest messages, oldest first. Null when the conversation doesn't exist.</summary>
public sealed record GetMessagesQuery(Guid ConversationId) : IRequest<IReadOnlyList<MessageDto>?>;

public sealed class GetMessagesHandler(IPasalDb db) : IRequestHandler<GetMessagesQuery, IReadOnlyList<MessageDto>?>
{
    private const int Limit = 200;

    public async Task<IReadOnlyList<MessageDto>?> Handle(GetMessagesQuery request, CancellationToken cancellationToken)
    {
        if (!await db.Conversations.AnyAsync(c => c.Id == request.ConversationId, cancellationToken))
        {
            return null;
        }

        var latest = await db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == request.ConversationId)
            .OrderByDescending(m => m.Sequence)
            .Take(Limit)
            .ToListAsync(cancellationToken);
        latest.Reverse();
        var images = await db.Attachments
            .Where(a => a.ConversationId == request.ConversationId)
            .Select(a => new { a.MessageId, Image = new ImageDto(a.Id, a.State) })
            .ToDictionaryAsync(a => a.MessageId, a => a.Image, cancellationToken);
        return latest.ConvertAll(m => MessageDto.From(m) with { Image = images.GetValueOrDefault(m.Id) });
    }
}
