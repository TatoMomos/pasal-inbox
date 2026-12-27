using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Pasal.Application.Ai;
using Pasal.Channels.Meta;
using Pasal.Channels.Telegram;
using Testcontainers.MsSql;

namespace Pasal.IntegrationTests;

[CollectionDefinition(Name)]
public sealed class PasalAppGroup : ICollectionFixture<PasalApp>
{
    public const string Name = "Pasal app";
}

/// <summary>The real API and workers on a real SQL Server. Only Telegram, Meta and Claude are faked.</summary>
public sealed class PasalApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string WebhookSecret = "test-secret";

    private readonly MsSqlContainer _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    public FakeTelegram Telegram { get; } = new();
    public FakeMeta Meta { get; } = new();
    public FakeAssistant Assistant { get; } = new();

    public async Task InitializeAsync() => await _sql.StartAsync();

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _sql.DisposeAsync();
        Telegram.Dispose();
        Meta.Dispose();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Pasal", _sql.GetConnectionString());
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Database:SeedDemoCatalog", "true");
        builder.UseSetting("Ai:Enabled", "true");
        builder.UseSetting("Telegram:Mode", "Webhook");
        builder.UseSetting("Telegram:BotToken", "test-token");
        builder.UseSetting("Telegram:WebhookSecret", WebhookSecret);
        builder.UseSetting("Meta:AppSecret", WebhookSecret);
        builder.UseSetting("Meta:VerifyToken", "test-verify");
        foreach (var channel in new[] { "WhatsApp", "Messenger", "Instagram" })
        {
            builder.UseSetting($"Meta:{channel}:Id", "test-id");
            builder.UseSetting($"Meta:{channel}:AccessToken", "test-token");
        }

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IAiAssistant>(Assistant);
            services.AddHttpClient<TelegramClient>()
                .ConfigurePrimaryHttpMessageHandler(() => Telegram)
                .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
            services.AddHttpClient<MetaClient>()
                .ConfigurePrimaryHttpMessageHandler(() => Meta)
                .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        });
    }
}

public sealed class FakeTelegram : HttpMessageHandler
{
    private int _nextMessageId = 1000;

    public ConcurrentQueue<(long ChatId, string Text)> Sent { get; } = new();

    /// <summary>Chats whose next send is refused with "try again now".</summary>
    public ConcurrentDictionary<long, bool> RefuseOnce { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (path.StartsWith("/file/", StringComparison.Ordinal))
        {
            var name = Encoding.UTF8.GetBytes(path.Split('/')[^1]);
            var isImage = !path.Contains("html", StringComparison.Ordinal);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(isImage ? [0xFF, 0xD8, 0xFF, .. name] : name) };
        }

        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        if (path.EndsWith("/getFile", StringComparison.Ordinal))
        {
            return Json(HttpStatusCode.OK, JsonSerializer.Serialize(new
            {
                ok = true,
                result = new { file_path = $"photos/{body.RootElement.GetProperty("file_id").GetString()}" },
            }));
        }

        var chatId = body.RootElement.GetProperty("chat_id").GetInt64();
        if (RefuseOnce.TryRemove(chatId, out _))
        {
            return Json(HttpStatusCode.TooManyRequests, """{"ok":false,"description":"slow down","parameters":{"retry_after":0}}""");
        }

        Sent.Enqueue((chatId, body.RootElement.GetProperty("text").GetString()!));
        var id = Interlocked.Increment(ref _nextMessageId).ToString(CultureInfo.InvariantCulture);
        return Json(HttpStatusCode.OK, $$$"""{"ok":true,"result":{"message_id":{{{id}}}}}""");
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
