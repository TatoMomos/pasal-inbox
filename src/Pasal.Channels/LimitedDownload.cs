using Pasal.Application.Channels;

namespace Pasal.Channels;

internal static class LimitedDownload
{
    public static bool IsTemporary(this HttpResponseMessage response) => (int)response.StatusCode is 429 or >= 500;

    /// <summary>Downloads a file, stopping at the limit instead of trusting the declared size.</summary>
    public static async Task<DownloadResult> DownloadAsync(
        this HttpClient http, HttpRequestMessage request, int maxBytes, CancellationToken cancellationToken)
    {
        using var file = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!file.IsSuccessStatusCode)
        {
            return new DownloadResult(null, file.IsTemporary());
        }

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
}
