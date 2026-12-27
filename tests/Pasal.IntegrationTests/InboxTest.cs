using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Pasal.Channels.Telegram;

namespace Pasal.IntegrationTests;

/// <summary>Acts as one new Telegram customer and as the shop's agent.</summary>
public abstract class InboxTest(PasalApp app) : IDisposable
{
    private static long _nextId = 5000;

    private readonly HttpClient _client = app.CreateAgentClient();
    private readonly long _chatId = Interlocked.Increment(ref _nextId);
    private readonly string _customer = $"Customer {Guid.NewGuid():N}";

    protected PasalApp App { get; } = app;
    protected HttpClient Client => _client;
    protected long ChatId => _chatId;
    protected string CustomerName => _customer;

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing) => _client.Dispose();

    protected static long NextId() => Interlocked.Increment(ref _nextId);

    protected string Update(long updateId, long messageId, string text) => JsonSerializer.Serialize(new
    {
        update_id = updateId,
        message = new
        {
            message_id = messageId,
            chat = new { id = _chatId, type = "private", first_name = _customer },
            date = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            text,
        },
    });

    protected async Task<HttpResponseMessage> SendWebhookAsync(string body, string? secret)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/telegram") { Content = new StringContent(body) };
        if (secret is not null)
        {
            request.Headers.Add(TelegramAdapter.SecretHeader, secret);
        }

        return await _client.SendAsync(request);
    }

    protected async Task PostWebhookAsync(string body)
    {
        using var response = await SendWebhookAsync(body, PasalApp.WebhookSecret);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    protected async Task<Guid> StartConversationAsync(string text = "hello")
    {
        await PostWebhookAsync(Update(NextId(), 1, text));
        return (await WaitForConversationAsync()).GetProperty("id").GetGuid();
    }

    protected Task<HttpResponseMessage> ReplyAsync(Guid conversationId, Guid messageId, string text, Guid? suggestionId = null) =>
        _client.PostAsJsonAsync($"/api/conversations/{conversationId}/messages", new { id = messageId, text, suggestionId });

    protected async Task<JsonElement[]> MessagesAsync(Guid id) =>
        (await _client.GetFromJsonAsync<JsonElement[]>($"/api/conversations/{id}/messages"))!;

    protected IEnumerable<string> SentToCustomer() => App.Telegram.Sent.Where(s => s.ChatId == _chatId).Select(s => s.Text);

    protected async Task<JsonElement> WaitForConversationAsync(Func<JsonElement, bool>? condition = null)
    {
        JsonElement found = default;
        await WaitUntilAsync(async () =>
        {
            var all = await _client.GetFromJsonAsync<JsonElement[]>("/api/conversations");
            found = all!.FirstOrDefault(c => c.GetProperty("customerName").GetString() == _customer && (condition?.Invoke(c) ?? true));
            return found.ValueKind != JsonValueKind.Undefined;
        });
        return found;
    }

    protected Task WaitForStatusAsync(Guid id, int count, string status) => WaitUntilAsync(async () =>
    {
        var messages = await MessagesAsync(id);
        return messages.Length == count && messages[^1].GetProperty("status").GetString() == status;
    });

    protected static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!await condition())
        {
            await Task.Delay(50, timeout.Token);
        }
    }
}
