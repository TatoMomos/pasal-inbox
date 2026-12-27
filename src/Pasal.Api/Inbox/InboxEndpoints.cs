using MediatR;
using Pasal.Application.Inbox;
using Pasal.Domain.Messaging;

namespace Pasal.Api.Inbox;

internal sealed record SendReplyRequest(Guid Id, string? Text);

internal static class InboxEndpoints
{
    public static void MapInbox(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/conversations");

        group.MapGet("/", (ISender sender, CancellationToken ct) => sender.Send(new GetConversationsQuery(), ct));

        group.MapGet("/{id:guid}/messages", async (Guid id, ISender sender, CancellationToken ct) =>
            await sender.Send(new GetMessagesQuery(id), ct) is { } messages ? Results.Ok(messages) : Results.NotFound());

        group.MapPost("/{id:guid}/messages", async (Guid id, SendReplyRequest request, ISender sender, CancellationToken ct) =>
        {
            var text = request.Text?.Trim() ?? "";
            var errors = new Dictionary<string, string[]>();
            if (request.Id == Guid.Empty)
            {
                errors["id"] = ["A message id is required."];
            }

            if (text.Length is 0 or > Message.MaxOutboundLength)
            {
                errors["text"] = [$"Text must be 1 to {Message.MaxOutboundLength} characters."];
            }

            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            return await sender.Send(new SendReplyCommand(id, request.Id, text), ct) is { } message
                ? Results.Accepted(value: message)
                : Results.NotFound();
        });

        group.MapPost("/{id:guid}/read", async (Guid id, ISender sender, CancellationToken ct) =>
            await sender.Send(new MarkReadCommand(id), ct) ? Results.NoContent() : Results.NotFound());
    }
}
