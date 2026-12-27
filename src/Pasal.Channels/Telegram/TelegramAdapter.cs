using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Pasal.Application.Channels;
using Pasal.Domain.Messaging;

namespace Pasal.Channels.Telegram;

public sealed class TelegramAdapter(TelegramClient client, IOptions<TelegramOptions> options) : IChannelAdapter
{
    public const string SecretHeader = "X-Telegram-Bot-Api-Secret-Token";

    private static readonly string[] MediaKinds =
        ["photo", "voice", "video", "video_note", "audio", "document", "sticker", "location", "contact"];

    public ChannelKind Kind => ChannelKind.Telegram;

    public bool VerifySignature(Func<string, string?> getHeader, ReadOnlySpan<byte> body)
    {
        var expected = options.Value.WebhookSecret;
        var actual = getHeader(SecretHeader);
        return !string.IsNullOrEmpty(expected)
            && !string.IsNullOrEmpty(actual)
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(actual));
    }

    public string? GetEventKey(string payload)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("update_id", out var id)
                && id.ValueKind == JsonValueKind.Number
                && id.TryGetInt64(out var value)
                    ? value.ToString(CultureInfo.InvariantCulture)
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public IReadOnlyList<InboundMessage> Parse(string payload)
    {
        using var json = JsonDocument.Parse(payload);

        // Customers write to the bot in private chats. Edits, groups and channel posts are ignored.
        if (!json.RootElement.TryGetProperty("message", out var message)
            || !message.TryGetProperty("chat", out var chat)
            || GetString(chat, "type") != "private"
            || GetText(message) is not { } text)
        {
            return [];
        }

        var chatId = chat.GetProperty("id").GetInt64();
        return
        [
            new InboundMessage(
                MessageKey(chatId, message.GetProperty("message_id").GetInt64()),
                chatId.ToString(CultureInfo.InvariantCulture),
                GetName(chat),
                text,
                DateTimeOffset.FromUnixTimeSeconds(message.GetProperty("date").GetInt64()),
                GetImageFileId(message)),
        ];
    }

    public async Task<SendResult> SendAsync(OutboundMessage message, CancellationToken cancellationToken)
    {
        var chatId = long.Parse(message.PlatformChatId, CultureInfo.InvariantCulture);
        TelegramSendResponse response;
        try
        {
            response = await client.SendMessageAsync(chatId, message.Text, cancellationToken);
        }
        catch (HttpRequestException ex) when (
            ex.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError)
        {
            // Never reached Telegram, so a retry can't duplicate the message.
            return SendResult.Failed("Could not reach Telegram.", canRetry: true);
        }

        return response.MessageId is { } id
            ? SendResult.Sent(MessageKey(chatId, id))
            : SendResult.Failed(response.Error ?? "Telegram rejected the message.", response.CanRetry, response.RetryAfter);
    }

    public async Task<DownloadResult> DownloadAsync(string fileId, CancellationToken cancellationToken)
    {
        try
        {
            return await client.DownloadFileAsync(fileId, Attachment.MaxBytes, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new DownloadResult(null, CanRetry: true);
        }
    }

    /// <summary>The largest version of a photo within the size limit, or an image sent as a file.</summary>
    private static string? GetImageFileId(JsonElement message)
    {
        if (message.TryGetProperty("photo", out var photo) && photo.ValueKind == JsonValueKind.Array)
        {
            return photo.EnumerateArray()
                .Where(HasAllowedSize)
                .OrderByDescending(size => size.TryGetProperty("width", out var width) ? width.GetInt32() : 0)
                .Select(size => GetString(size, "file_id"))
                .FirstOrDefault();
        }

        return message.TryGetProperty("document", out var document)
            && GetString(document, "mime_type") is "image/jpeg" or "image/png" or "image/webp"
            && HasAllowedSize(document)
                ? GetString(document, "file_id")
                : null;
    }

    private static bool HasAllowedSize(JsonElement file) =>
        !file.TryGetProperty("file_size", out var size) || size.GetInt64() <= Attachment.MaxBytes;

    /// <summary>Telegram message ids are only unique within a chat.</summary>
    private static ExternalMessageKey MessageKey(long chatId, long messageId) =>
        ExternalMessageKey.Create(ChannelKind.Telegram, string.Create(CultureInfo.InvariantCulture, $"{chatId}:{messageId}"));

    private static string? GetText(JsonElement message)
    {
        if (GetString(message, "text") is { } text)
        {
            return text;
        }

        var media = Array.Find(MediaKinds, kind => message.TryGetProperty(kind, out _));
        if (media is null)
        {
            return null;
        }

        var label = $"[{media.Replace('_', ' ')}]";
        return GetString(message, "caption") is { } caption ? $"{label} {caption}" : label;
    }

    private static string GetName(JsonElement chat)
    {
        var name = $"{GetString(chat, "first_name")} {GetString(chat, "last_name")}".Trim();
        return name.Length > 0 ? name : GetString(chat, "username") ?? "";
    }

    private static string? GetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
