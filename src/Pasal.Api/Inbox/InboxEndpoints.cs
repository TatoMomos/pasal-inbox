using MediatR;
using Pasal.Application.Inbox;
using Pasal.Domain.Messaging;

namespace Pasal.Api.Inbox;

internal sealed record SendReplyRequest(Guid Id, string? Text, Guid? SuggestionId = null);

internal sealed record SuggestRequest(bool Again = false);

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

            var result = await sender.Send(new SendReplyCommand(id, request.Id, text, request.SuggestionId), ct);
            return result switch
            {
                { Message: { } message } => Results.Accepted(value: message),
                { TooLongFor: { } channel } => Results.ValidationProblem(new Dictionary<string, string[]> { ["text"] = [$"Too long for {channel}."] }),
                { SuggestionAlreadySent: true } => Results.Problem("This suggestion was already sent.", statusCode: StatusCodes.Status409Conflict),
                _ => Results.NotFound(),
            };
        });

        group.MapPost("/{id:guid}/suggestion", async (Guid id, SuggestRequest request, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new SuggestReplyCommand(id, request.Again), ct);
            return result.Outcome switch
            {
                SuggestOutcome.Ready => Results.Ok(result.Suggestion),
                SuggestOutcome.NothingToAnswer => Results.NoContent(),
                SuggestOutcome.NotFound => Results.NotFound(),
                SuggestOutcome.LimitReached => Results.Problem("The AI limit is used up.", statusCode: StatusCodes.Status429TooManyRequests),
                _ => Results.Problem("The AI couldn't suggest a reply.", statusCode: StatusCodes.Status503ServiceUnavailable),
            };
        });

        group.MapPost("/{id:guid}/suggestion/{suggestionId:guid}/discard", async (Guid id, Guid suggestionId, ISender sender, CancellationToken ct) =>
            await sender.Send(new DiscardSuggestionCommand(id, suggestionId), ct) ? Results.NoContent() : Results.NotFound());

        group.MapPost("/{id:guid}/read", async (Guid id, ISender sender, CancellationToken ct) =>
            await sender.Send(new MarkReadCommand(id), ct) ? Results.NoContent() : Results.NotFound());
    }
}
