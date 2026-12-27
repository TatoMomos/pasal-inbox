using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using Pasal.Application.Channels;
using Pasal.Channels.Meta;
using Pasal.Domain.Messaging;

namespace Pasal.UnitTests.Meta;

/// <summary>The payloads follow the examples in Meta's webhook reference (Graph API v27.0).</summary>
public sealed class MetaAdapterTests : IDisposable
{
    private readonly StubHandler _http = new();
    private readonly MetaOptions _options = new()
    {
        AppSecret = "Jefe",
        WhatsApp = new() { Id = "106540352242922", AccessToken = "wa-token" },
        Messenger = new() { Id = "PAGE", AccessToken = "page-token" },
        Instagram = new() { Id = "IG", AccessToken = "ig-token" },
    };

    public void Dispose() => _http.Dispose();

    [Fact]
    public void WhatsApp_text_is_parsed()
    {
        var message = Assert.Single(WhatsApp().Parse(Payload("whatsapp-text")));

        Assert.StartsWith("wamid.", message.Key.PlatformMessageId, StringComparison.Ordinal);
        Assert.Equal("NP.13491208655302741918", message.PlatformChatId);
        Assert.Equal("Sita Rai", message.CustomerName);
        Assert.Equal("Kurta ko price kati ho? 😊", message.Text);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1798340400), message.SentAt);
    }

    [Fact]
    public void WhatsApp_customer_keeps_one_conversation_with_or_without_a_visible_phone_number() =>
        Assert.Equal(
            Assert.Single(WhatsApp().Parse(Payload("whatsapp-text"))).PlatformChatId,
            Assert.Single(WhatsApp().Parse(Payload("whatsapp-username"))).PlatformChatId);

    [Fact]
    public void WhatsApp_image_carries_its_id_and_caption()
    {
        var message = Assert.Single(WhatsApp().Parse(Payload("whatsapp-image")));

        Assert.Equal(("[photo] payment garen", "1003383421387256"), (message.Text, message.ImageFileId));
    }

    [Fact]
    public void WhatsApp_messages_to_another_number_are_ignored()
    {
        _options.WhatsApp.Id = "999";
        Assert.Empty(WhatsApp().Parse(Payload("whatsapp-text")));
    }

    [Fact]
    public void WhatsApp_reports_messages_it_could_not_deliver()
    {
        Assert.Empty(WhatsApp().Parse(Payload("whatsapp-failed")));
        var failure = Assert.Single(WhatsApp().ParseFailures(Payload("whatsapp-failed")));

        Assert.Equal("wamid.FAILED", failure.Key.PlatformMessageId);
        Assert.Contains("24 hours", failure.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Messenger_text_is_parsed()
    {
        var message = Assert.Single(Messenger().Parse(Payload("messenger-text")));

        Assert.Equal(("m_AG5Hz2U", "PSID", "", "Kati ho?"),
            (message.Key.PlatformMessageId, message.PlatformChatId, message.CustomerName, message.Text));
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1798340400123), message.SentAt);
    }

    [Fact]
    public void Every_photo_in_a_message_is_kept()
    {
        var messages = Messenger().Parse(Payload("messenger-photos"));

        Assert.Equal(["m_photos", "m_photos#2"], messages.Select(m => m.Key.PlatformMessageId));
        Assert.Equal(2, messages.Select(m => m.ImageFileId).OfType<string>().Distinct().Count());
    }

    [Fact]
    public void Sticker_is_not_treated_as_a_photo()
    {
        var message = Assert.Single(Messenger().Parse(Payload("messenger-sticker")));

        Assert.Equal(("[sticker]", null), (message.Text, message.ImageFileId));
    }

    [Fact]
    public void Instagram_messages_are_put_in_order_without_echoes_deletions_and_receipts() =>
        Assert.Equal(["First", "Second", "[unsupported message]"],
            Instagram().Parse(Payload("instagram-mixed")).Select(m => m.Text));

    [Fact]
    public void Another_channels_events_are_ignored() => Assert.Empty(Instagram().Parse(Payload("messenger-text")));

    // RFC 4231, test case 2.
    [Theory]
    [InlineData("sha256=5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843", true)]
    [InlineData("5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843", false)]
    [InlineData("sha256=5bdc", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Signature_must_match_the_body(string? header, bool expected)
    {
        var body = "what do ya want for nothing?"u8;
        Assert.Equal(expected, Messenger().VerifySignature(name => name == MetaAdapter.SignatureHeader ? header : null, body));

        _options.Messenger.AppSecret = "another";
        Assert.False(Messenger().VerifySignature(_ => header, body));
        _options.Messenger.AppSecret = _options.AppSecret = "";
        Assert.False(Messenger().VerifySignature(_ => header, body));
    }

    [Theory]
    [InlineData("{\"object\":\"page\"}", true)]
    [InlineData("{}", false)]
    [InlineData("[]", false)]
    [InlineData("nope", false)]
    public void Only_meta_events_get_a_key(string payload, bool expected) =>
        Assert.Equal(expected, Messenger().GetEventKey(payload) is not null);

    [Theory]
    [InlineData("NP.123", "\"recipient\":\"NP.123\"")]
    [InlineData("9779800000000", "\"to\":\"9779800000000\"")]
    public async Task WhatsApp_replies_go_to_a_user_id_or_a_phone_number(string chatId, string expected)
    {
        _http.Answer("""{"messages":[{"id":"wamid.NEW"}]}""");

        var result = await WhatsApp().SendAsync(new OutboundMessage(chatId, "Cha"), CancellationToken.None);

        Assert.Equal("wamid.NEW", result.Key?.PlatformMessageId);
        Assert.Equal("https://graph.facebook.com/v27.0/106540352242922/messages", _http.Url);
        Assert.Equal("Bearer wa-token", _http.Authorization);
        Assert.Contains(expected, _http.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Instagram_uses_its_own_host_and_token()
    {
        _http.Answer("""{"recipient_id":"IGSID","message_id":"new"}""");

        var result = await Instagram().SendAsync(new OutboundMessage("IGSID", "Cha"), CancellationToken.None);

        Assert.Equal("new", result.Key?.PlatformMessageId);
        Assert.Equal("https://graph.instagram.com/v27.0/IG/messages", _http.Url);
        Assert.Equal("Bearer ig-token", _http.Authorization);
        Assert.Equal("""{"recipient":{"id":"IGSID"},"message":{"text":"Cha"}}""", _http.Body);
    }

    [Fact]
    public async Task Messenger_reply_is_marked_as_a_response()
    {
        _http.Answer("""{"recipient_id":"PSID","message_id":"new"}""");

        await Messenger().SendAsync(new OutboundMessage("PSID", "Cha"), CancellationToken.None);

        Assert.Contains("\"messaging_type\":\"RESPONSE\"", _http.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(400, """{"error":{"message":"(#10) outside of allowed window","code":10,"error_subcode":2018278}}""", false, "24 hours")]
    [InlineData(400, """{"error":{"message":"(#130429) Rate limit hit","code":130429}}""", true, "Rate limit")]
    [InlineData(401, """{"error":{"message":"Session expired","code":190}}""", false, "access token")]
    [InlineData(500, """{"error":{"message":"Unknown","code":131000}}""", false, "131000")]
    [InlineData(200, "{}", false, "not confirmed")]
    [InlineData(502, "<html>", false, "not confirmed")]
    public async Task Only_clear_temporary_refusals_are_retried(int status, string body, bool canRetry, string error)
    {
        _http.Answer(body, (HttpStatusCode)status);

        var result = await Messenger().SendAsync(new OutboundMessage("PSID", "Cha"), CancellationToken.None);

        Assert.Null(result.Key);
        Assert.Equal(canRetry, result.CanRetry);
        Assert.Contains(error, result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Channel_without_a_token_says_so()
    {
        _options.Messenger.AccessToken = "";
        var result = await Messenger().SendAsync(new OutboundMessage("PSID", "Cha"), CancellationToken.None);

        Assert.Equal(("Messenger is not connected.", false), (result.Error, result.CanRetry));
        Assert.Null(_http.Url);
    }

    [Theory]
    [InlineData("https://scontent.xx.fbcdn.net/a.jpg", true)]
    [InlineData("https://lookaside.fbsbx.com/ig_messaging_cdn/?asset_id=1", true)]
    [InlineData("http://scontent.xx.fbcdn.net/a.jpg", false)]
    [InlineData("https://fbcdn.net.example.com/a.jpg", false)]
    [InlineData("https://evilfbcdn.net/a.jpg", false)]
    [InlineData("https://scontent.xx.fbcdn.net:8443/a.jpg", false)]
    [InlineData("http://169.254.169.254/latest", false)]
    [InlineData("file:///etc/passwd", false)]
    public async Task Photos_are_only_fetched_from_meta(string url, bool expected)
    {
        _http.Answer("image");

        var result = await Messenger().DownloadAsync(url, CancellationToken.None);

        Assert.Equal(expected, result.Content is not null);
        Assert.Equal(expected, _http.Url is not null);
        Assert.Null(_http.Authorization);
    }

    [Fact]
    public async Task Customer_name_falls_back_to_the_username()
    {
        _http.Answer("""{"name":null,"username":"sita_rai"}""");
        Assert.Equal("sita_rai", await Instagram().GetCustomerNameAsync("IGSID", CancellationToken.None));

        _http.Answer("""{"error":{"code":100}}""", HttpStatusCode.BadRequest);
        Assert.Null(await Instagram().GetCustomerNameAsync("IGSID", CancellationToken.None));
    }

    [Theory]
    [InlineData(ChannelKind.Instagram, 'a', 1000, true)]
    [InlineData(ChannelKind.Instagram, 'a', 1001, false)]
    [InlineData(ChannelKind.Instagram, 'क', 333, true)]
    [InlineData(ChannelKind.Instagram, 'क', 334, false)]
    [InlineData(ChannelKind.Messenger, 'क', 2000, true)]
    [InlineData(ChannelKind.Messenger, 'a', 2001, false)]
    [InlineData(ChannelKind.WhatsApp, 'a', 4096, true)]
    public void Reply_length_depends_on_the_channel(ChannelKind channel, char letter, int count, bool expected) =>
        Assert.Equal(expected, ReplyLimit.Allows(channel, new string(letter, count)));

    private WhatsAppAdapter WhatsApp() => new(Client(), Options.Create(_options));
    private MessengerAdapter Messenger() => new(Client(), Options.Create(_options));
    private InstagramAdapter Instagram() => new(Client(), Options.Create(_options));
    private MetaClient Client() => new(new HttpClient(_http, disposeHandler: false), Options.Create(_options));

    private static string Payload(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Meta", "Payloads", $"{name}.json"));

    private sealed class StubHandler : HttpMessageHandler
    {
        private string _answer = "{}";
        private HttpStatusCode _status = HttpStatusCode.OK;

        public string? Url { get; private set; }
        public string? Authorization { get; private set; }
        public string Body { get; private set; } = "";

        public void Answer(string body, HttpStatusCode status = HttpStatusCode.OK) => (_answer, _status) = (body, status);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Url = request.RequestUri!.ToString();
            Authorization = request.Headers.Authorization?.ToString();
            Body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(_status) { Content = new StringContent(_answer, Encoding.UTF8, "application/json") };
        }
    }
}
