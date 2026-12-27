using MediatR;
using Microsoft.EntityFrameworkCore;
using Pasal.Application.Ai;
using Pasal.Application.Channels;
using Pasal.Domain.Messaging;
using Pasal.Domain.Sales;

namespace Pasal.Application.Inbox;

/// <summary>Fetches the oldest image that isn't stored yet. Returns false when nothing is due.</summary>
public sealed record DownloadNextAttachmentCommand : IRequest<bool>;

public sealed class DownloadNextAttachmentHandler(
    IPasalDb db, IEnumerable<IChannelAdapter> adapters, IInboxNotifier notifier, IWorkSignal signal, TimeProvider clock)
    : IRequestHandler<DownloadNextAttachmentCommand, bool>
{
    public async Task<bool> Handle(DownloadNextAttachmentCommand request, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var attachment = await db.Attachments
            .Where(a => a.State == AttachmentState.Pending && a.NextDownloadAt <= now)
            .OrderBy(a => a.NextDownloadAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (attachment is null)
        {
            return false;
        }

        var file = await adapters.Single(a => a.Kind == attachment.Channel).DownloadAsync(attachment.PlatformFileId, cancellationToken);
        if (file.Content is null)
        {
            attachment.MarkDownloadFailed(file.CanRetry, clock.GetUtcNow());
        }
        else if (file.Content.Length <= Attachment.MaxBytes && Attachment.DetectImageType(file.Content) is { } type)
        {
            attachment.Store(file.Content, type, clock.GetUtcNow());
        }
        else
        {
            attachment.MarkDownloadFailed(canRetry: false, clock.GetUtcNow());
        }

        await db.SaveChangesAsync(cancellationToken);
        signal.ReadingReady();
        await notifier.ConversationChangedAsync(attachment.ConversationId, cancellationToken);
        return true;
    }
}

/// <summary>Has the AI check the oldest unread image for a payment. Returns false when nothing is due.</summary>
public sealed record ReadNextImageCommand : IRequest<bool>;

public sealed class ReadNextImageHandler(IPasalDb db, IAiAssistant ai, IInboxNotifier notifier, TimeProvider clock)
    : IRequestHandler<ReadNextImageCommand, bool>
{
    /// <summary>Turning AI on shouldn't suddenly pay for reading months of old images.</summary>
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

    public async Task<bool> Handle(ReadNextImageCommand request, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var oldest = now - MaxAge;
        var attachment = await db.Attachments
            .Where(a => a.ReadState == ReadState.Pending && a.NextReadAt <= now && a.NextReadAt > oldest)
            .OrderBy(a => a.NextReadAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (attachment is null)
        {
            return false;
        }

        try
        {
            var reading = await ai.ReadPaymentAsync(attachment.Content!, attachment.ContentType!, cancellationToken);
            if (reading.IsPayment)
            {
                db.PaymentProofs.Add(PaymentProof.Create(attachment, reading, clock.GetUtcNow()));
            }

            attachment.MarkRead();
        }
        catch (AiException ex)
        {
            attachment.MarkReadFailed(ex.CanRetry, clock.GetUtcNow());
        }

        await db.SaveChangesAsync(cancellationToken);
        await notifier.ConversationChangedAsync(attachment.ConversationId, cancellationToken);
        return true;
    }
}

public sealed record ImageFile(byte[] Content, string ContentType);

public sealed record GetImageQuery(Guid AttachmentId) : IRequest<ImageFile?>;

public sealed class GetImageHandler(IPasalDb db) : IRequestHandler<GetImageQuery, ImageFile?>
{
    public Task<ImageFile?> Handle(GetImageQuery request, CancellationToken cancellationToken) =>
        db.Attachments
            .Where(a => a.Id == request.AttachmentId && a.State == AttachmentState.Stored)
            .Select(a => new ImageFile(a.Content!, a.ContentType!))
            .FirstOrDefaultAsync(cancellationToken);
}
