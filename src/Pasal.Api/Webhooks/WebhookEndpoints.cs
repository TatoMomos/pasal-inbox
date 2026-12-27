using System.Text;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Pasal.Application.Channels;
using Pasal.Application.Inbox;
using Pasal.Domain.Messaging;

namespace Pasal.Api.Webhooks;

internal static class WebhookEndpoints
{
    private const int MaxBodyBytes = 1_000_000;

    public static void MapWebhooks(this IEndpointRouteBuilder app) =>
        app.MapPost("/webhooks/telegram", (HttpRequest request, IEnumerable<IChannelAdapter> adapters, ISender sender, CancellationToken ct) =>
                ReceiveAsync(ChannelKind.Telegram, request, adapters, sender, ct))
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes))
            .WithName("TelegramWebhook");

    /// <summary>Checks the signature, saves the raw event and answers. Workers do the rest.</summary>
    private static async Task<IResult> ReceiveAsync(
        ChannelKind channel, HttpRequest request, IEnumerable<IChannelAdapter> adapters, ISender sender, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer, ct);
        var body = buffer.ToArray();

        var adapter = adapters.Single(a => a.Kind == channel);
        if (!adapter.VerifySignature(name => request.Headers[name], body))
        {
            return Results.Unauthorized();
        }

        var payload = Encoding.UTF8.GetString(body);
        if (adapter.GetEventKey(payload) is not { } eventKey)
        {
            return Results.BadRequest();
        }

        await sender.Send(new ReceiveWebhookCommand(channel, eventKey, payload), ct);
        return Results.Ok();
    }
}
