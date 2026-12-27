using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pasal.Application.Inbox;
using Pasal.Domain.Messaging;

namespace Pasal.Application.Demo;

/// <summary>What the simulator "delivers". It goes through the same queue as real webhooks.</summary>
public sealed record SimulatedMessage(Guid VisitorId, Guid Id, string CustomerName, string Text, bool IsReceipt, DateTimeOffset SentAt)
{
    public string Key => $"{VisitorId:N}-{Id:N}";

    public ReceiveWebhookCommand ToWebhook() => new(ChannelKind.Simulator, Key, JsonSerializer.Serialize(this));
}

/// <summary>Gives a new visitor an inbox with the first message of every demo customer.</summary>
public sealed record StartDemoCommand(Guid VisitorId) : IRequest;

public sealed class StartDemoHandler(ISender sender, TimeProvider clock) : IRequestHandler<StartDemoCommand>
{
    public async Task Handle(StartDemoCommand request, CancellationToken cancellationToken)
    {
        var sentAt = clock.GetUtcNow() - TimeSpan.FromMinutes(4 * DemoScript.Customers.Count);
        foreach (var customer in DemoScript.Customers)
        {
            var message = new SimulatedMessage(request.VisitorId, Guid.NewGuid(), customer.Name, customer.Lines[0].Text, IsReceipt: false, sentAt);
            await sender.Send(message.ToWebhook(), cancellationToken);
            sentAt += TimeSpan.FromMinutes(4);
        }
    }
}

public enum SimulateOutcome
{
    Done,
    NotFound,
    LimitReached,
}

/// <summary>A demo visitor writes as the customer. A null text sends the made-up receipt.</summary>
public sealed record WriteAsCustomerCommand(Guid ConversationId, Guid MessageId, string? Text) : IRequest<SimulateOutcome>
{
    public const int MaxLength = 500;
}

public sealed class WriteAsCustomerHandler(IPasalDb db, ISender sender, ICurrentVisitor visitor, VisitorLimits limits, TimeProvider clock)
    : IRequestHandler<WriteAsCustomerCommand, SimulateOutcome>
{
    public async Task<SimulateOutcome> Handle(WriteAsCustomerCommand request, CancellationToken cancellationToken)
    {
        var customer = await db.Conversations
            .Where(c => c.Id == request.ConversationId && c.VisitorId != null && c.VisitorId == visitor.Id)
            .Select(c => c.CustomerName)
            .FirstOrDefaultAsync(cancellationToken);
        if (customer is null)
        {
            return SimulateOutcome.NotFound;
        }

        var isOwn = request.Text is not null && DemoScript.Find(request.Text) is null;
        if (!limits.TryTakeMessage(visitor.Address) || (isOwn && !limits.TryTakeOwnMessage(visitor.Address)))
        {
            return SimulateOutcome.LimitReached;
        }

        var message = new SimulatedMessage(
            visitor.Id!.Value, request.MessageId, customer, request.Text ?? DemoScript.ReceiptText, request.Text is null, clock.GetUtcNow());
        await sender.Send(message.ToWebhook(), cancellationToken);
        return SimulateOutcome.Done;
    }
}

/// <summary>Deletes what demo visitors wrote, a day after their last message.</summary>
public sealed record DeleteOldDemosCommand : IRequest;

public sealed class DeleteOldDemosHandler(IPasalDb db, TimeProvider clock) : IRequestHandler<DeleteOldDemosCommand>
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(1);

    public async Task Handle(DeleteOldDemosCommand request, CancellationToken cancellationToken)
    {
        var before = clock.GetUtcNow() - KeepFor;
        // The database deletes the messages, images, orders, payments and drafts along with the conversation.
        await db.Conversations.Where(c => c.VisitorId != null && c.LastMessageAt < before).ExecuteDeleteAsync(cancellationToken);
        await db.WebhookEvents.Where(e => e.Channel == ChannelKind.Simulator && e.ReceivedAt < before).ExecuteDeleteAsync(cancellationToken);
    }
}
