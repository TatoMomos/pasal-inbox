using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using Pasal.Application.Channels;
using Pasal.Channels.Telegram;

namespace Pasal.UnitTests.Telegram;

public sealed class TelegramAdapterTests
{
    [Fact]
    public void Text_message_is_parsed()
    {
        var message = Assert.Single(Adapter().Parse(Payload("text")));

        Assert.Equal("555001:42", message.Key.PlatformMessageId);
        Assert.Equal("555001", message.PlatformChatId);
        Assert.Equal("Sita Rai", message.CustomerName);
        Assert.Equal("Kurta ko price kati ho? 😊", message.Text);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1798340400), message.SentAt);
    }

    [Fact]
    public void Photo_is_shown_as_a_placeholder_with_its_caption() =>
        Assert.Equal("[photo] payment garen", Assert.Single(Adapter().Parse(Payload("photo"))).Text);

    [Fact]
    public void Photo_carries_its_file_id() =>
        Assert.Equal("example", Assert.Single(Adapter().Parse(Payload("photo"))).ImageFileId);

    [Theory]
    [InlineData("group")]
    [InlineData("edited")]
    public void Other_updates_are_ignored(string payload) => Assert.Empty(Adapter().Parse(Payload(payload)));

    [Theory]
    [InlineData("{\"update_id\":12}", "12")]
    [InlineData("{\"update_id\":\"12\"}", null)]
    [InlineData("{}", null)]
    [InlineData("[]", null)]
    [InlineData("not json", null)]
    public void Event_key_is_the_update_id(string payload, string? expected) =>
        Assert.Equal(expected, Adapter().GetEventKey(payload));

    [Theory]
    [InlineData("s3cret", "s3cret", true)]
    [InlineData("s3cret", "wrong", false)]
    [InlineData("s3cret", null, false)]
    [InlineData(null, "", false)]
    [InlineData("", "", false)]
    public void Secret_header_must_match_a_configured_secret(string? configured, string? sent, bool expected) =>
        Assert.Equal(expected, Adapter(secret: configured).VerifySignature(
            name => name == TelegramAdapter.SecretHeader ? sent : null, []));

    [Fact]
    public async Task Sent_message_gets_a_chat_scoped_key()
    {
        var result = await SendAsync(HttpStatusCode.OK, """{"ok":true,"result":{"message_id":77}}""");

        Assert.Equal("555001:77", result.Key?.PlatformMessageId);
    }

    [Fact]
    public async Task Rate_limit_is_retried_after_the_time_telegram_asks_for()
    {
        var result = await SendAsync(HttpStatusCode.TooManyRequests,
            """{"ok":false,"description":"Too Many Requests","parameters":{"retry_after":9}}""");

        Assert.True(result.CanRetry);
        Assert.Equal(TimeSpan.FromSeconds(9), result.RetryAfter);
    }

    [Fact]
    public async Task Blocked_bot_is_not_retried()
    {
        var result = await SendAsync(HttpStatusCode.Forbidden,
            """{"ok":false,"description":"Forbidden: bot was blocked by the user"}""");

        Assert.False(result.CanRetry);
        Assert.Contains("blocked", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unclear_gateway_answer_is_not_retried()
    {
        var result = await SendAsync(HttpStatusCode.BadGateway, "<html>");

        Assert.Null(result.Key);
        Assert.False(result.CanRetry);
    }

    private static async Task<SendResult> SendAsync(HttpStatusCode status, string body) =>
        await Adapter(status: status, body: body).SendAsync(new OutboundMessage("555001", "hi"), CancellationToken.None);

    private static TelegramAdapter Adapter(string? secret = null, HttpStatusCode status = HttpStatusCode.OK, string body = "{}")
    {
        var options = Options.Create(new TelegramOptions { BotToken = "test", WebhookSecret = secret });
        return new TelegramAdapter(new TelegramClient(new HttpClient(new StubHandler(status, body)), options), options);
    }

    private static string Payload(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Telegram", "Payloads", $"{name}.json"));

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}
