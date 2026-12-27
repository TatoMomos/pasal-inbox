using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Pasal.Channels.Telegram;

namespace Pasal.IntegrationTests;

[Collection(PasalAppGroup.Name)]
public sealed class TelegramEndToEndTests(PasalApp app) : IDisposable
{
    private static long _nextId = 5000;

    private readonly HttpClient _client = app.CreateClient();
    private readonly long _chatId = Interlocked.Increment(ref _nextId);
    private readonly string _customer = $"Customer {Guid.NewGuid():N}";

    public void Dispose() => _client.Dispose();

    [Fact]
    public async Task Customer_message_reaches_the_inbox_and_the_reply_reaches_telegram()
    {
        await PostWebhookAsync(Update(NextId(), 1, "XL cha?"));

        var conversation = await WaitForConversationAsync();
        Assert.Equal("Telegram", conversation.GetProperty("channel").GetString());
        Assert.Equal("XL cha?", conversation.GetProperty("lastMessagePreview").GetString());
        Assert.Equal(1, conversation.GetProperty("unreadCount").GetInt32());

        var id = conversation.GetProperty("id").GetGuid();
        using var reply = await ReplyAsync(id, Guid.NewGuid(), "Cha, Rs 1500");
        Assert.Equal(HttpStatusCode.Accepted, reply.StatusCode);

        await WaitForStatusAsync(id, 2, "Sent");
        Assert.Equal("Cha, Rs 1500", Assert.Single(SentToCustomer()));
        Assert.Equal(0, (await WaitForConversationAsync()).GetProperty("unreadCount").GetInt32());
    }

    [Fact]
    public async Task Redelivered_webhook_is_stored_once()
    {
        var first = Update(NextId(), 1, "hello");
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => PostWebhookAsync(first)));
        // The same message under a new update id is also a duplicate.
        await PostWebhookAsync(Update(NextId(), 1, "hello"));
        await PostWebhookAsync(Update(NextId(), 2, "last"));

        var id = (await WaitForConversationAsync(c => c.GetProperty("lastMessagePreview").GetString() == "last")).GetProperty("id").GetGuid();

        Assert.Equal(["hello", "last"], (await MessagesAsync(id)).Select(m => m.GetProperty("text").GetString()));
    }

    [Fact]
    public async Task Repeating_a_reply_request_sends_it_once()
    {
        var id = await StartConversationAsync();
        var messageId = Guid.NewGuid();

        var replies = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ReplyAsync(id, messageId, "once")));
        Assert.All(replies, r => Assert.Equal(HttpStatusCode.Accepted, r.StatusCode));

        // A later reply is only sent after everything before it, so once it's out no duplicate can follow.
        using var last = await ReplyAsync(id, Guid.NewGuid(), "last");
        await WaitForStatusAsync(id, 3, "Sent");
        Assert.Equal(["once", "last"], SentToCustomer());
    }

    [Fact]
    public async Task Refused_send_is_retried_and_keeps_order()
    {
        var id = await StartConversationAsync();
        app.Telegram.RefuseOnce[_chatId] = true;

        using var first = await ReplyAsync(id, Guid.NewGuid(), "first");
        using var second = await ReplyAsync(id, Guid.NewGuid(), "second");

        await WaitForStatusAsync(id, 3, "Sent");
        Assert.Equal(["first", "second"], SentToCustomer());
    }

    [Fact]
    public async Task Open_inboxes_are_told_about_new_messages()
    {
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(app.Server.BaseAddress, "/hubs/inbox"), o =>
            {
                o.HttpMessageHandlerFactory = _ => app.Server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;
            })
            .Build();
        var changed = new System.Collections.Concurrent.ConcurrentBag<Guid>();
        hub.On<Guid>("conversationChanged", changed.Add);
        await hub.StartAsync();

        var id = await StartConversationAsync();

        await WaitUntilAsync(() => Task.FromResult(changed.Contains(id)));
    }

    [Fact]
    public async Task Marking_read_clears_the_unread_count()
    {
        var id = await StartConversationAsync();

        using var response = await _client.PostAsync(new Uri($"/api/conversations/{id}/read", UriKind.Relative), null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, (await WaitForConversationAsync()).GetProperty("unreadCount").GetInt32());
    }

    [Theory]
    [InlineData("wrong", "{\"update_id\":1}", HttpStatusCode.Unauthorized)]
    [InlineData(null, "{\"update_id\":1}", HttpStatusCode.Unauthorized)]
    [InlineData(PasalApp.WebhookSecret, "not json", HttpStatusCode.BadRequest)]
    public async Task Bad_webhooks_are_rejected(string? secret, string body, HttpStatusCode expected)
    {
        using var response = await SendWebhookAsync(body, secret);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Invalid_replies_are_rejected()
    {
        var id = await StartConversationAsync();

        using var empty = await ReplyAsync(id, Guid.NewGuid(), "   ");
        using var tooLong = await ReplyAsync(id, Guid.NewGuid(), new string('x', 4097));
        using var noId = await ReplyAsync(id, Guid.Empty, "hi");
        using var unknown = await ReplyAsync(Guid.NewGuid(), Guid.NewGuid(), "hi");

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noId.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    private static long NextId() => Interlocked.Increment(ref _nextId);

    private string Update(long updateId, long messageId, string text) => JsonSerializer.Serialize(new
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

    private async Task<HttpResponseMessage> SendWebhookAsync(string body, string? secret)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/telegram") { Content = new StringContent(body) };
        if (secret is not null)
        {
            request.Headers.Add(TelegramAdapter.SecretHeader, secret);
        }

        return await _client.SendAsync(request);
    }

    private async Task PostWebhookAsync(string body)
    {
        using var response = await SendWebhookAsync(body, PasalApp.WebhookSecret);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<Guid> StartConversationAsync()
    {
        await PostWebhookAsync(Update(NextId(), 1, "hello"));
        return (await WaitForConversationAsync()).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> ReplyAsync(Guid conversationId, Guid messageId, string text) =>
        _client.PostAsJsonAsync($"/api/conversations/{conversationId}/messages", new { id = messageId, text });

    private async Task<JsonElement[]> MessagesAsync(Guid id) =>
        (await _client.GetFromJsonAsync<JsonElement[]>($"/api/conversations/{id}/messages"))!;

    private IEnumerable<string> SentToCustomer() => app.Telegram.Sent.Where(s => s.ChatId == _chatId).Select(s => s.Text);

    private async Task<JsonElement> WaitForConversationAsync(Func<JsonElement, bool>? condition = null)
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

    private Task WaitForStatusAsync(Guid id, int count, string status) => WaitUntilAsync(async () =>
    {
        var messages = await MessagesAsync(id);
        return messages.Length == count && messages[^1].GetProperty("status").GetString() == status;
    });

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!await condition())
        {
            await Task.Delay(50, timeout.Token);
        }
    }
}
