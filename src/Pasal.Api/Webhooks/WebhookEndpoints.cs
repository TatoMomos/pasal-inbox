using System.Security.Cryptography;
using System.Text;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Pasal.Application.Channels;
using Pasal.Application.Inbox;
using Pasal.Channels.Meta;
using Pasal.Domain.Messaging;

namespace Pasal.Api.Webhooks;

internal static class WebhookEndpoints
{
    /// <summary>Meta sends up to 3 MB.</summary>
    private const int MaxBodyBytes = 4_000_000;
    private const string Prefix = "/webhooks";

    public static void MapWebhooks(this IEndpointRouteBuilder app)
    {
        foreach (var channel in new[] { ChannelKind.Telegram, ChannelKind.WhatsApp, ChannelKind.Messenger, ChannelKind.Instagram })
        {
            // Routes ignore case, so this is /webhooks/whatsapp.
            app.MapPost($"{Prefix}/{channel}", (HttpRequest request, IEnumerable<IChannelAdapter> adapters, ISender sender, CancellationToken ct) =>
                    ReceiveAsync(channel, request, adapters, sender, ct))
                .AllowAnonymous() // The signature is checked instead.
                .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes))
                .WithName($"{channel}Webhook");
            if (channel != ChannelKind.Telegram)
            {
                app.MapGet($"{Prefix}/{channel}", AnswerSetupCheck).AllowAnonymous().WithName($"{channel}WebhookSetup");
            }
        }
    }

    /// <summary>
    /// A tunnel for webhooks shouldn't also expose the login page, so this port serves webhooks and nothing else.
    /// </summary>
    public static void UseWebhooksOnlyPort(this WebApplication app)
    {
        if (app.Configuration.GetValue<int?>("Webhooks:PublicPort") is { } port)
        {
            app.Use((context, next) =>
            {
                if (context.Connection.LocalPort == port && !context.Request.Path.StartsWithSegments(Prefix, StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return Task.CompletedTask;
                }

                return next(context);
            });
        }
    }

    /// <summary>Meta calls this once when the webhook URL is entered, to check that it's ours.</summary>
    private static IResult AnswerSetupCheck(
        [FromQuery(Name = "hub.mode")] string? mode,
        [FromQuery(Name = "hub.verify_token")] string? token,
        [FromQuery(Name = "hub.challenge")] string? challenge,
        IOptions<MetaOptions> options)
    {
        var expected = options.Value.VerifyToken;
        return mode == "subscribe" && challenge is not null
            && !string.IsNullOrEmpty(expected) && !string.IsNullOrEmpty(token)
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(token))
                ? Results.Text(challenge)
                : Results.StatusCode(StatusCodes.Status403Forbidden);
    }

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
