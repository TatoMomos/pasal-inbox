using System.Text.Json;
using Microsoft.Extensions.Options;
using Pasal.Application.Channels;
using Pasal.Domain.Messaging;

namespace Pasal.Channels.Meta;

/// <summary>Messenger and Instagram direct messages share one webhook format and one way of sending.</summary>
public abstract class DirectMessageAdapter(MetaClient client, IOptions<MetaOptions> options) : MetaAdapter(client, options)
{
    private static readonly TimeSpan NameTimeout = TimeSpan.FromSeconds(5);

    /// <summary>The webhook's "object" value.</summary>
    protected abstract string ObjectName { get; }

    protected abstract string NameFields { get; }

    protected override IEnumerable<InboundMessage> Read(JsonElement root)
    {
        if (root.GetText("object") != ObjectName)
        {
            yield break;
        }

        foreach (var item in root.Each("entry").SelectMany(e => e.Each("messaging")))
        {
            // Echoes are the shop's own messages.
            if (item.Get("message") is not { } message
                || message.IsTrue("is_echo")
                || message.IsTrue("is_deleted")
                || message.GetText("mid") is not { } id
                || item.Get("sender")?.GetText("id") is not { } chatId
                || item.Get("timestamp") is not { ValueKind: JsonValueKind.Number } timestamp)
            {
                continue;
            }

            var sentAt = DateTimeOffset.FromUnixTimeMilliseconds(timestamp.GetInt64());
            var attachments = message.Each("attachments").ToList();
            var images = attachments.Select(GetImageUrl).OfType<string>().Distinct().ToList();
            var text = message.GetText("text");
            var other = attachments.Find(a => GetImageUrl(a) is null);
            var label = images.Count > 0 ? "[photo]"
                : other.ValueKind == JsonValueKind.Object ? $"[{LabelFor(other)}]"
                : message.IsTrue("is_unsupported") ? "[unsupported message]"
                : null;
            if (text is null && label is null)
            {
                continue;
            }

            yield return new InboundMessage(
                ExternalMessageKey.Create(Kind, id), chatId, "", label is null ? text! : $"{label} {text}".TrimEnd(), sentAt, images.FirstOrDefault());

            // Several photos can arrive as one message. Each becomes its own, so no payment screenshot is lost.
            for (var i = 1; i < images.Count; i++)
            {
                yield return new InboundMessage(ExternalMessageKey.Create(Kind, $"{id}#{i + 1}"), chatId, "", "[photo]", sentAt, images[i]);
            }
        }
    }

    public override Task<SendResult> SendAsync(OutboundMessage message, CancellationToken cancellationToken) =>
        Client.SendAsync(
            Kind,
            Body(message.PlatformChatId, message.Text),
            answer => answer.GetText("message_id"),
            cancellationToken);

    protected virtual object Body(string recipientId, string text) =>
        new { recipient = new { id = recipientId }, message = new { text } };

    /// <summary>These webhooks have no names. Without the right app access Meta returns nothing, which is fine.</summary>
    public override async Task<string?> GetCustomerNameAsync(string platformChatId, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(NameTimeout);
        try
        {
            var profile = await Client.GetAsync(Kind, $"{Uri.EscapeDataString(platformChatId)}?fields={NameFields}", timeout.Token);
            return profile?.GetText("name") ?? profile?.GetText("username");
        }
        catch (Exception ex) when (IsConnectionProblem(ex, cancellationToken))
        {
            return null;
        }
    }

    protected override Task<DownloadResult> FetchAsync(string fileId, CancellationToken cancellationToken) =>
        Client.DownloadAsync(Kind, fileId, withToken: false, cancellationToken);

    private static string? GetImageUrl(JsonElement attachment) =>
        attachment.GetText("type") == "image"
        && attachment.Get("payload") is { } payload
        && payload.Get("sticker_id") is null
        && payload.GetText("url") is { Length: <= Attachment.MaxFileIdLength } url
            ? url
            : null;

    private static string LabelFor(JsonElement attachment) =>
        attachment.Get("payload")?.Get("sticker_id") is not null ? "sticker"
        : attachment.GetText("type") switch
        {
            "image" => "photo",
            null or "fallback" or "template" => "attachment",
            var type => type.Replace('_', ' '),
        };
}

public sealed class MessengerAdapter(MetaClient client, IOptions<MetaOptions> options) : DirectMessageAdapter(client, options)
{
    public override ChannelKind Kind => ChannelKind.Messenger;
    protected override string ObjectName => "page";
    protected override string NameFields => "name";

    protected override object Body(string recipientId, string text) =>
        new { recipient = new { id = recipientId }, messaging_type = "RESPONSE", message = new { text } };
}

/// <summary>Instagram API with Instagram Login, so the account doesn't need a linked Facebook Page.</summary>
public sealed class InstagramAdapter(MetaClient client, IOptions<MetaOptions> options) : DirectMessageAdapter(client, options)
{
    public override ChannelKind Kind => ChannelKind.Instagram;
    protected override string ObjectName => "instagram";
    protected override string NameFields => "name,username";
}
