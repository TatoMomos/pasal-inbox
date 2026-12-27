using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Pasal.Application.Channels;
using Pasal.Domain.Messaging;

namespace Pasal.Channels.Meta;

/// <summary>The few Graph API calls the inbox needs. The access token always goes in a header, never in a URL.</summary>
public sealed class MetaClient(HttpClient http, IOptions<MetaOptions> options)
{
    private static readonly string[] MediaHosts = [".fbcdn.net", ".fbsbx.com", ".cdninstagram.com"];

    /// <summary>Rate limits and "temporarily unavailable": Meta refused the message, so a retry can't duplicate it.</summary>
    private static readonly int[] RetryableCodes = [4, 613, 80007, 130429, 131016, 131056];

    /// <param name="getMessageId">Finds the new message's id in a successful answer.</param>
    public async Task<SendResult> SendAsync(
        ChannelKind channel, object body, Func<JsonElement, string?> getMessageId, CancellationToken cancellationToken)
    {
        var account = options.Value.AccountFor(channel);
        if (string.IsNullOrEmpty(account.Id) || string.IsNullOrEmpty(account.AccessToken))
        {
            return SendResult.Failed($"{channel} is not connected.", canRetry: false);
        }

        using var request = Request(HttpMethod.Post, Url(channel, $"{account.Id}/messages"), account.AccessToken);
        request.Content = JsonContent.Create(body);
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            var answer = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            if (response.IsSuccessStatusCode && getMessageId(answer) is { } id)
            {
                return SendResult.Sent(ExternalMessageKey.Create(channel, id));
            }

            if (answer.Get("error") is { } error)
            {
                var canRetry = (int)response.StatusCode == 429 || RetryableCodes.Contains(error.GetInt("code") ?? 0);
                return SendResult.Failed(MetaErrors.Describe(channel, error), canRetry);
            }

            return SendResult.Failed($"Delivery not confirmed (HTTP {(int)response.StatusCode}).", canRetry: false);
        }
        catch (JsonException)
        {
            // A gateway error page. We can't tell whether the message got through.
            return SendResult.Failed("Delivery not confirmed (unreadable answer).", canRetry: false);
        }
        catch (HttpRequestException ex) when (
            ex.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError)
        {
            // Never reached Meta, so a retry can't duplicate the message.
            return SendResult.Failed($"Could not reach {channel}.", canRetry: true);
        }
    }

    /// <summary>Reads an object from the Graph API. Null when it isn't available.</summary>
    public async Task<JsonElement?> GetAsync(ChannelKind channel, string path, CancellationToken cancellationToken)
    {
        if (options.Value.AccountFor(channel).AccessToken is not { Length: > 0 } token)
        {
            return null;
        }

        using var request = Request(HttpMethod.Get, Url(channel, path), token);
        using var response = await http.SendAsync(request, cancellationToken);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken) : null;
    }

    /// <param name="withToken">WhatsApp files need the access token; Messenger and Instagram links work without it.</param>
    public async Task<DownloadResult> DownloadAsync(ChannelKind channel, string url, bool withToken, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsMediaUrl(uri))
        {
            return new DownloadResult(null);
        }

        using var request = Request(HttpMethod.Get, uri, withToken ? options.Value.AccountFor(channel).AccessToken : null);
        return await http.DownloadAsync(request, Attachment.MaxBytes, cancellationToken);
    }

    /// <summary>Only Meta's own servers, so a link can't make this server call something else or leak the token.</summary>
    private bool IsMediaUrl(Uri url) =>
        (url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort
            && Array.Exists(MediaHosts, host => url.Host.EndsWith(host, StringComparison.OrdinalIgnoreCase)))
        || url.GetLeftPart(UriPartial.Authority) == options.Value.GraphBaseUrl.GetLeftPart(UriPartial.Authority);

    private Uri Url(ChannelKind channel, string path) => new(
        channel == ChannelKind.Instagram ? options.Value.InstagramBaseUrl : options.Value.GraphBaseUrl,
        $"/{options.Value.ApiVersion}/{path}");

    private static HttpRequestMessage Request(HttpMethod method, Uri url, string? token) => new(method, url)
    {
        Headers = { Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token) },
    };
}
