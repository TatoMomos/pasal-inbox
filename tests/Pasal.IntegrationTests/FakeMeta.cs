using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Pasal.IntegrationTests;

/// <summary>Stands in for graph.facebook.com, graph.instagram.com and Meta's file servers.</summary>
public sealed class FakeMeta : HttpMessageHandler
{
    private int _nextMessageId;

    /// <summary>Profile names by customer id.</summary>
    public ConcurrentDictionary<string, string> Names { get; } = new();

    public ConcurrentQueue<(string Host, string To, string Text, string MessageId)> Sent { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!;
        var last = url.Segments[^1];
        if (url.Host.EndsWith(".fbsbx.com", StringComparison.Ordinal) || url.Host.EndsWith(".fbcdn.net", StringComparison.Ordinal))
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([0xFF, 0xD8, 0xFF, .. Encoding.UTF8.GetBytes(last)]) };
        }

        if (request.Method == HttpMethod.Post)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var root = body.RootElement;
            var isWhatsApp = root.TryGetProperty("messaging_product", out _);
            var id = $"sent-{Interlocked.Increment(ref _nextMessageId)}";
            Sent.Enqueue((url.Host,
                isWhatsApp ? root.GetProperty("recipient").GetString()! : root.GetProperty("recipient").GetProperty("id").GetString()!,
                root.GetProperty(isWhatsApp ? "text" : "message").GetProperty(isWhatsApp ? "body" : "text").GetString()!, id));
            return Json(isWhatsApp ? (object)new { messages = new[] { new { id } } } : new { message_id = id });
        }

        return Names.TryGetValue(last, out var name)
            ? Json(new { name })
            : Json(new { url = $"https://lookaside.fbsbx.com/{last}" });
    }

    private static HttpResponseMessage Json(object body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
}
