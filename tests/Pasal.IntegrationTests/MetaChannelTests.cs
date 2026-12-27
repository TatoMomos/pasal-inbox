using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pasal.Channels.Meta;

namespace Pasal.IntegrationTests;

[Collection(PasalAppGroup.Name)]
public sealed class MetaChannelTests(PasalApp app) : InboxTest(app)
{
    private string Customer => $"NP.{ChatId}";

    [Theory]
    [InlineData("whatsapp", "WhatsApp", "graph.facebook.com")]
    [InlineData("messenger", "Messenger", "graph.facebook.com")]
    [InlineData("instagram", "Instagram", "graph.instagram.com")]
    public async Task Customer_message_reaches_the_inbox_and_the_reply_goes_back(string path, string channel, string host)
    {
        var body = Incoming(path, "Kati ho?");
        await PostAsync(path, body);
        await PostAsync(path, body);
        // The same message inside a different event is still the same message.
        await PostAsync(path, body + " ");

        var conversation = await WaitForConversationAsync();
        Assert.Equal(channel, conversation.GetProperty("channel").GetString());
        var id = conversation.GetProperty("id").GetGuid();
        using var reply = await ReplyAsync(id, Guid.NewGuid(), "Rs 1500");
        Assert.Equal(HttpStatusCode.Accepted, reply.StatusCode);

        await WaitForStatusAsync(id, 2, "Sent");
        var sent = Assert.Single(App.Meta.Sent, s => s.To == Customer);
        Assert.Equal((host, "Rs 1500"), (sent.Host, sent.Text));
    }

    [Theory]
    [InlineData("whatsapp")]
    [InlineData("instagram")]
    public async Task Payment_screenshot_is_downloaded_and_read(string path)
    {
        await PostAsync(path, Incoming(path, null, $"pay_1500_{ChatId}"));

        var id = (await WaitForConversationAsync()).GetProperty("id").GetGuid();
        await WaitUntilAsync(async () =>
            (await MessagesAsync(id))[0].GetProperty("image").GetProperty("state").GetString() == "Stored"
            && App.Assistant.ImagesRead.Contains($"pay_1500_{ChatId}"));
    }

    [Fact]
    public async Task WhatsApp_reply_that_fails_later_is_shown_as_not_sent()
    {
        await PostAsync("whatsapp", Incoming("whatsapp", "hello"));
        var id = (await WaitForConversationAsync()).GetProperty("id").GetGuid();
        using var reply = await ReplyAsync(id, Guid.NewGuid(), "Rs 1500");
        await WaitForStatusAsync(id, 2, "Sent");

        var messageId = App.Meta.Sent.Single(s => s.To == Customer).MessageId;
        await PostAsync("whatsapp", WhatsApp(new { statuses = new[] { new { id = messageId, status = "failed", errors = new[] { new { code = 131047 } } } } }));

        await WaitForStatusAsync(id, 2, "Failed");
        Assert.Contains("24 hours", (await MessagesAsync(id))[1].GetProperty("error").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reply_too_long_for_instagram_is_refused_before_sending()
    {
        await PostAsync("instagram", Incoming("instagram", "hello"));
        var id = (await WaitForConversationAsync()).GetProperty("id").GetGuid();

        using var reply = await ReplyAsync(id, Guid.NewGuid(), new string('क', 334));

        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
        Assert.Single(await MessagesAsync(id));
    }

    [Theory]
    [InlineData("whatsapp")]
    [InlineData("messenger")]
    [InlineData("instagram")]
    public async Task Webhook_with_a_wrong_signature_is_refused(string path)
    {
        using var response = await SendAsync(path, Incoming(path, "hi"), "wrong-secret");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("hub.mode=subscribe&hub.verify_token=test-verify&hub.challenge=1158201444", HttpStatusCode.OK)]
    [InlineData("hub.mode=subscribe&hub.verify_token=wrong&hub.challenge=1158201444", HttpStatusCode.Forbidden)]
    [InlineData("hub.verify_token=test-verify&hub.challenge=1158201444", HttpStatusCode.Forbidden)]
    [InlineData("", HttpStatusCode.Forbidden)]
    public async Task Setup_check_needs_the_verify_token(string query, HttpStatusCode expected)
    {
        using var response = await Client.GetAsync(new Uri($"/webhooks/messenger?{query}", UriKind.Relative));

        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.OK)
        {
            Assert.Equal("1158201444", await response.Content.ReadAsStringAsync());
            Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        }
    }

    private string Incoming(string path, string? text, string? image = null)
    {
        var id = $"in-{ChatId}";
        if (path == "whatsapp")
        {
            object message = image is null
                ? new { from_user_id = Customer, id, timestamp = $"{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}", type = "text", text = new { body = text } }
                : new { from_user_id = Customer, id, timestamp = $"{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}", type = "image", image = new { id = image } };
            return WhatsApp(new { contacts = new[] { new { user_id = Customer, profile = new { name = CustomerName } } }, messages = new[] { message } });
        }

        App.Meta.Names[Customer] = CustomerName;
        object content = image is null
            ? new { mid = id, text }
            : new { mid = id, attachments = new[] { new { type = "image", payload = new { url = $"https://scontent.xx.fbcdn.net/{image}" } } } };
        return JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["object"] = path == "messenger" ? "page" : "instagram",
            ["entry"] = new[]
            {
                new
                {
                    messaging = new[]
                    {
                        new { sender = new { id = Customer }, timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), message = content },
                    },
                },
            },
        });
    }

    private static string WhatsApp(object value)
    {
        var full = JsonSerializer.SerializeToNode(value)!.AsObject();
        full["metadata"] = JsonSerializer.SerializeToNode(new { phone_number_id = "test-id" });
        return JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["object"] = "whatsapp_business_account",
            ["entry"] = new[] { new { changes = new[] { new { field = "messages", value = full } } } },
        });
    }

    private async Task PostAsync(string path, string body)
    {
        using var response = await SendAsync(path, body, PasalApp.WebhookSecret);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<HttpResponseMessage> SendAsync(string path, string body, string secret)
    {
        var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body));
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/webhooks/{path}") { Content = new StringContent(body) };
        request.Headers.Add(MetaAdapter.SignatureHeader, $"sha256={Convert.ToHexStringLower(signature)}");
        return await Client.SendAsync(request);
    }
}
