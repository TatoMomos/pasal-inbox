using System.Net;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace Pasal.IntegrationTests;

[Collection(PasalAppGroup.Name)]
public sealed class TelegramEndToEndTests(PasalApp app) : InboxTest(app)
{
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
        App.Telegram.RefuseOnce[ChatId] = true;

        using var first = await ReplyAsync(id, Guid.NewGuid(), "first");
        using var second = await ReplyAsync(id, Guid.NewGuid(), "second");

        await WaitForStatusAsync(id, 3, "Sent");
        Assert.Equal(["first", "second"], SentToCustomer());
    }

    [Fact]
    public async Task Open_inboxes_are_told_about_new_messages()
    {
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(App.Server.BaseAddress, "/hubs/inbox"), o =>
            {
                o.HttpMessageHandlerFactory = _ => App.Server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;
                o.Headers.Add("Cookie", App.AgentCookie);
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

        using var response = await Client.PostAsync(new Uri($"/api/conversations/{id}/read", UriKind.Relative), null);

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
}
