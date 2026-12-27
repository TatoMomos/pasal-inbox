using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Pasal.Application.Channels;

namespace Pasal.Channels.Telegram;

public sealed record TelegramSendResponse(long? MessageId, string? Error = null, bool CanRetry = false, TimeSpan? RetryAfter = null);

/// <summary>The few Bot API calls the inbox needs.</summary>
public sealed class TelegramClient(HttpClient http, IOptions<TelegramOptions> options)
{
    public const int PollSeconds = 25;

    private static readonly string[] AllowedUpdates = ["message"];

    public async Task<TelegramSendResponse> SendMessageAsync(long chatId, string text, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(options.Value.BotToken))
        {
            return new TelegramSendResponse(null, "Telegram bot token is not configured.");
        }

        using var response = await http.PostAsJsonAsync(Method("sendMessage"), new { chat_id = chatId, text }, cancellationToken);
        JsonElement body;
        try
        {
            body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        }
        catch (JsonException)
        {
            // A gateway error page. We can't tell whether the message got through.
            return new TelegramSendResponse(null, $"Delivery not confirmed (HTTP {(int)response.StatusCode}).");
        }

        if (response.IsSuccessStatusCode && body.TryGetProperty("result", out var result))
        {
            return new TelegramSendResponse(result.GetProperty("message_id").GetInt64());
        }

        var description = body.TryGetProperty("description", out var d) ? d.GetString() : null;
        TimeSpan? retryAfter = body.TryGetProperty("parameters", out var p) && p.TryGetProperty("retry_after", out var seconds)
            ? TimeSpan.FromSeconds(seconds.GetInt32())
            : null;
        // Telegram explicitly refused the message, so trying again can't duplicate it.
        var canRetry = (int)response.StatusCode is 429 or >= 500;
        return new TelegramSendResponse(null, description ?? $"HTTP {(int)response.StatusCode}", canRetry, retryAfter);
    }

    /// <summary>Waits up to <see cref="PollSeconds"/> for updates and returns each one as raw JSON.</summary>
    public async Task<IReadOnlyList<string>> GetUpdatesAsync(long offset, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync(
            Method("getUpdates"), new { offset, timeout = PollSeconds, allowed_updates = AllowedUpdates }, cancellationToken);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        return [.. body.GetProperty("result").EnumerateArray().Select(u => u.GetRawText())];
    }

    public async Task<DownloadResult> DownloadFileAsync(string fileId, int maxBytes, CancellationToken cancellationToken)
    {
        using var info = await http.PostAsJsonAsync(Method("getFile"), new { file_id = fileId }, cancellationToken);
        if (!info.IsSuccessStatusCode)
        {
            return new DownloadResult(null, IsTemporary(info));
        }

        var body = await info.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        if (!body.GetProperty("result").TryGetProperty("file_path", out var path))
        {
            return new DownloadResult(null);
        }

        var url = new Uri(options.Value.ApiBaseUrl, $"/file/bot{options.Value.BotToken}/{path.GetString()}");
        using var file = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!file.IsSuccessStatusCode)
        {
            return new DownloadResult(null, IsTemporary(file));
        }

        // Stop at the limit instead of trusting the declared size.
        await using var stream = await file.Content.ReadAsStreamAsync(cancellationToken);
        using var content = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (content.Length + read > maxBytes)
            {
                return new DownloadResult(null);
            }

            content.Write(buffer, 0, read);
        }

        return new DownloadResult(content.ToArray());
    }

    private static bool IsTemporary(HttpResponseMessage response) => (int)response.StatusCode is 429 or >= 500;

    private Uri Method(string name) => new(options.Value.ApiBaseUrl, $"/bot{options.Value.BotToken}/{name}");
}
