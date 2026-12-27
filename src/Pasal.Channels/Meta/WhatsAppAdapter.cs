using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Pasal.Application.Channels;
using Pasal.Domain.Messaging;

namespace Pasal.Channels.Meta;

/// <summary>WhatsApp Cloud API.</summary>
public sealed class WhatsAppAdapter(MetaClient client, IOptions<MetaOptions> options) : MetaAdapter(client, options)
{
    public override ChannelKind Kind => ChannelKind.WhatsApp;

    protected override IEnumerable<InboundMessage> Read(JsonElement root)
    {
        foreach (var value in Changes(root))
        {
            var names = value.Each("contacts")
                .Select(c => (Id: c.GetText("user_id") ?? c.GetText("wa_id"), Name: c.Get("profile")?.GetText("name") ?? c.Get("profile")?.GetText("username")))
                .Where(c => c.Id is not null)
                .DistinctBy(c => c.Id)
                .ToDictionary(c => c.Id!, c => c.Name);

            foreach (var message in value.Each("messages"))
            {
                // People who use a username have no phone number here, so the user id comes first.
                var chatId = message.GetText("from_user_id") ?? message.GetText("from");
                if (chatId is null
                    || message.GetText("id") is not { } id
                    || !long.TryParse(message.GetText("timestamp"), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                    || message.Get("group_id") is not null
                    || GetText(message) is not { } text)
                {
                    continue;
                }

                yield return new InboundMessage(
                    ExternalMessageKey.Create(Kind, id), chatId, names.GetValueOrDefault(chatId) ?? "", text,
                    DateTimeOffset.FromUnixTimeSeconds(seconds), GetImageId(message));
            }
        }
    }

    /// <summary>WhatsApp accepts a message first and reports here when it can't deliver it.</summary>
    public override IReadOnlyList<DeliveryFailure> ParseFailures(string payload)
    {
        using var json = JsonDocument.Parse(payload);
        var failures = new List<DeliveryFailure>();
        foreach (var status in Changes(json.RootElement).SelectMany(v => v.Each("statuses")))
        {
            if (status.GetText("status") == "failed" && status.GetText("id") is { } id)
            {
                var error = status.Each("errors").Select(e => MetaErrors.Describe(Kind, e)).FirstOrDefault();
                failures.Add(new DeliveryFailure(ExternalMessageKey.Create(Kind, id), error ?? "WhatsApp couldn't deliver it."));
            }
        }

        return failures;
    }

    public override Task<SendResult> SendAsync(OutboundMessage message, CancellationToken cancellationToken)
    {
        var body = new Dictionary<string, object>
        {
            ["messaging_product"] = "whatsapp",
            ["recipient_type"] = "individual",
            // User ids look like "NP.123"; phone numbers have only digits.
            [message.PlatformChatId.Contains('.', StringComparison.Ordinal) ? "recipient" : "to"] = message.PlatformChatId,
            ["type"] = "text",
            ["text"] = new { body = message.Text },
        };
        return Client.SendAsync(
            Kind, body, answer => answer.Each("messages").Select(m => m.GetText("id")).FirstOrDefault(), cancellationToken);
    }

    protected override async Task<DownloadResult> FetchAsync(string fileId, CancellationToken cancellationToken)
    {
        // Links expire after five minutes, so ask for a fresh one each time.
        var media = await Client.GetAsync(Kind, Uri.EscapeDataString(fileId), cancellationToken);
        return media?.GetText("url") is { } url
            ? await Client.DownloadAsync(Kind, url, withToken: true, cancellationToken)
            : new DownloadResult(null, CanRetry: true);
    }

    /// <summary>The parts of the event about our own number. A business account can have several.</summary>
    private IEnumerable<JsonElement> Changes(JsonElement root) =>
        root.GetText("object") != "whatsapp_business_account"
            ? []
            : root.Each("entry")
                .SelectMany(e => e.Each("changes"))
                .Where(c => c.GetText("field") == "messages")
                .Select(c => c.Get("value"))
                .OfType<JsonElement>()
                .Where(v => string.IsNullOrEmpty(Account.Id) || v.Get("metadata")?.GetText("phone_number_id") == Account.Id);

    private static string? GetText(JsonElement message)
    {
        var type = message.GetText("type");
        var content = type is null ? null : message.Get(type);
        switch (type)
        {
            case null or "reaction" or "system":
                return null;
            case "text":
                return content?.GetText("body");
            case "button":
                return content?.GetText("text");
            case "interactive":
                return (content?.Get("button_reply") ?? content?.Get("list_reply"))?.GetText("title") ?? "[interactive]";
            case "image":
                return Label("photo", content?.GetText("caption"));
            case "document":
                return Label("document", content?.GetText("caption") ?? content?.GetText("filename"));
            default:
                return Label(type == "unsupported" ? "unsupported message" : type, content?.GetText("caption"));
        }
    }

    private static string Label(string kind, string? caption) => caption is null ? $"[{kind}]" : $"[{kind}] {caption}";

    private static string? GetImageId(JsonElement message) =>
        message.Get("image")?.GetText("id")
        ?? (message.Get("document") is { } document && document.GetText("mime_type") is "image/jpeg" or "image/png" or "image/webp"
            ? message.Get("document")?.GetText("id")
            : null);
}
