using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pasal.Application;
using Pasal.Application.Ai;
using Pasal.Application.Demo;
using Pasal.Domain.Messaging;

namespace Pasal.IntegrationTests;

/// <summary>The same app in demo mode, with its own database.</summary>
public sealed class DemoApp(PasalApp app) : IDisposable
{
    public const int DailyAiCalls = 20;

    public WebApplicationFactory<Program> Server { get; } = Create(app, enabled: true);

    public static WebApplicationFactory<Program> Create(PasalApp app, bool enabled)
    {
        var connection = new SqlConnectionStringBuilder(
            app.Services.GetRequiredService<IConfiguration>().GetConnectionString("Pasal")) { InitialCatalog = "PasalDemo" };
        return app.WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Pasal", connection.ConnectionString);
            b.UseSetting("Demo:Enabled", enabled.ToString());
            b.UseSetting("Proxy:TrustForwardedHeaders", "true");
            b.UseWebRoot(Path.Combine(AppContext.BaseDirectory, "site"));
            b.UseSetting("Demo:DailyAiCalls", $"{DailyAiCalls}");
            b.ConfigureTestServices(s => s.AddSingleton<IAiAssistant>(sp => new DemoAssistant(
                app.Assistant, sp.GetRequiredService<IAiBudget>(), sp.GetRequiredService<VisitorLimits>(), sp.GetRequiredService<ICurrentVisitor>())));
        });
    }

    public void Dispose() => Server.Dispose();
}

[Collection(PasalAppGroup.Name)]
public sealed class DemoTests(PasalApp app, DemoApp demo) : IClassFixture<DemoApp>
{
    private static readonly string[] SitasLines = [.. DemoScript.Customers.Single(c => c.Name == "Sita Rai").Lines.Select(l => l.Text)];

    [Fact]
    public async Task A_visitor_can_go_from_question_to_paid_order_without_any_ai_calls()
    {
        using var visitor = await StartAsync();
        var aiCalls = app.Assistant.Drafted.Count + app.Assistant.Sorted.Count + app.Assistant.ImagesRead.Count;
        var sita = await SitaAsync(visitor);
        await WaitAsync(async () => (await ConversationsAsync(visitor)).All(c => c.GetProperty("category").ValueKind == JsonValueKind.String));

        foreach (var (line, i) in SitasLines.SkipLast(1).Select((line, i) => (line, i)))
        {
            if (i > 0)
            {
                await SayAsync(visitor, sita, new { id = Guid.NewGuid(), text = line });
            }

            await WaitForMessagesAsync(visitor, sita, i + 1);
            var suggestion = await SuggestAsync(visitor, sita);
            Assert.True(suggestion.GetProperty("isSaved").GetBoolean());
            Assert.False(suggestion.GetProperty("needsCheck").GetBoolean());
        }

        (await visitor.PostAsJsonAsync($"/api/conversations/{sita}/orders/draft", new { useAi = true })).EnsureSuccessStatusCode();
        var order = (await SalesAsync(visitor, sita)).GetProperty("orders")[0];
        Assert.Empty(order.GetProperty("missing").EnumerateArray());
        (await visitor.PutAsJsonAsync($"/api/orders/{order.GetProperty("id")}", new
        {
            version = order.GetProperty("version").GetString(),
            lines = order.GetProperty("lines"),
            customerName = order.GetProperty("customerName").GetString(),
            phone = order.GetProperty("phone").GetString(),
            address = order.GetProperty("address").GetString(),
            deliveryFee = 100,
        })).EnsureSuccessStatusCode();
        order = (await SalesAsync(visitor, sita)).GetProperty("orders")[0];
        (await visitor.PostAsJsonAsync($"/api/orders/{order.GetProperty("id")}/action",
            new { version = order.GetProperty("version").GetString(), action = "Confirm" })).EnsureSuccessStatusCode();

        await SayAsync(visitor, sita, new { id = Guid.NewGuid(), sendReceipt = true });
        await WaitAsync(async () => (await SalesAsync(visitor, sita)).GetProperty("payments").GetArrayLength() == 1);
        var payment = (await SalesAsync(visitor, sita)).GetProperty("payments")[0];
        Assert.Empty(payment.GetProperty("issues").EnumerateArray());
        (await visitor.PostAsJsonAsync($"/api/payments/{payment.GetProperty("id")}/verify",
            new { orderId = order.GetProperty("id").GetGuid() })).EnsureSuccessStatusCode();

        Assert.True((await SalesAsync(visitor, sita)).GetProperty("orders")[0].GetProperty("isPaid").GetBoolean());
        Assert.Equal(aiCalls, app.Assistant.Drafted.Count + app.Assistant.Sorted.Count + app.Assistant.ImagesRead.Count);
    }

    [Fact]
    public async Task Visitors_cannot_see_or_change_each_others_conversations()
    {
        using var first = await StartAsync();
        using var second = await StartAsync();
        var sita = await SitaAsync(first);
        await SayAsync(first, sita, new { id = Guid.NewGuid(), sendReceipt = true });
        await WaitAsync(async () => (await SalesAsync(first, sita)).GetProperty("payments").GetArrayLength() == 1);
        (await first.PostAsJsonAsync($"/api/conversations/{sita}/orders/draft", new { useAi = false })).EnsureSuccessStatusCode();
        var sales = await SalesAsync(first, sita);
        var image = $"/api/images/{sales.GetProperty("payments")[0].GetProperty("attachmentId")}";
        await SitaAsync(second);

        Assert.DoesNotContain(await ConversationsAsync(second), c => c.GetProperty("id").GetGuid() == sita);
        Assert.Equal(HttpStatusCode.OK, (await first.GetAsync(image)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await second.GetAsync(image)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await second.GetAsync($"/api/conversations/{sita}/messages")).StatusCode);
        var othersSales = await SalesAsync(second, sita);
        Assert.Equal(0, othersSales.GetProperty("orders").GetArrayLength() + othersSales.GetProperty("payments").GetArrayLength());

        var order = sales.GetProperty("orders")[0];
        foreach (var (url, body) in new (string, object)[]
        {
            ($"/api/conversations/{sita}/messages", new { id = Guid.NewGuid(), text = "hi" }),
            ($"/api/conversations/{sita}/suggestion", new { again = true }),
            ($"/api/conversations/{sita}/orders/draft", new { useAi = false }),
            ($"/api/orders/{order.GetProperty("id")}/action", new { version = order.GetProperty("version").GetString(), action = "Cancel" }),
            ($"/api/payments/{sales.GetProperty("payments")[0].GetProperty("id")}/reject", new { }),
            ($"/api/demo/conversations/{sita}/messages", new { id = Guid.NewGuid(), text = "hi" }),
        })
        {
            Assert.Equal((url, HttpStatusCode.NotFound), (url, (await second.PostAsJsonAsync(url, body)).StatusCode));
        }
    }

    [Fact]
    public async Task Visitors_cannot_change_the_catalog_and_agents_cannot_play_customers()
    {
        using var visitor = await StartAsync();
        var session = await visitor.GetFromJsonAsync<JsonElement>("/api/session");
        Assert.True(session.GetProperty("isDemo").GetBoolean());
        Assert.False(session.GetProperty("isOwner").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await visitor.PostAsJsonAsync("/api/products", new { name = "x", details = "", priceNpr = 1, stock = 1 })).StatusCode);

        using var agent = await SignInAsync(PasalApp.AgentEmail);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/demo/script")).StatusCode);
        Assert.False((await agent.GetFromJsonAsync<JsonElement>("/api/session")).GetProperty("isDemo").GetBoolean());
    }

    [Fact]
    public async Task Own_messages_get_real_ai_until_the_daily_limit()
    {
        using var visitor = await StartAsync();
        var sita = await SitaAsync(visitor);
        await SayAsync(visitor, sita, new { id = Guid.NewGuid(), text = "XL ma red cha?" });
        await WaitForMessagesAsync(visitor, sita, 2);
        Assert.False((await SuggestAsync(visitor, sita)).GetProperty("isSaved").GetBoolean());
        await WaitAsync(async () => (await UsedAsync()) >= 2); // The reply and the label.

        var used = await UsedAsync();
        var budget = demo.Server.Services.GetRequiredService<IAiBudget>();
        var granted = await Task.WhenAll(Enumerable.Range(0, DemoApp.DailyAiCalls + 10).Select(_ => budget.TryTakeAsync(default)));

        Assert.Equal(DemoApp.DailyAiCalls - used, granted.Count(g => g));
        Assert.Equal(DemoApp.DailyAiCalls, await UsedAsync());
        using var refused = await visitor.PostAsJsonAsync($"/api/conversations/{sita}/suggestion", new { again = true });
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        using var draft = await visitor.PostAsJsonAsync($"/api/conversations/{sita}/orders/draft", new { useAi = true });
        Assert.Equal(HttpStatusCode.TooManyRequests, draft.StatusCode);

        await SayAsync(visitor, sita, new { id = Guid.NewGuid(), text = SitasLines[1] });
        await WaitForMessagesAsync(visitor, sita, 3);
        Assert.True((await SuggestAsync(visitor, sita)).GetProperty("isSaved").GetBoolean());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task Empty_messages_are_refused(string? text)
    {
        using var visitor = await StartAsync();
        using var response = await visitor.PostAsJsonAsync($"/api/demo/conversations/{Guid.NewGuid()}/messages", new { id = Guid.NewGuid(), text });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Old_visits_are_deleted_and_real_customers_kept()
    {
        using var visitor = await StartAsync();
        await SitaAsync(visitor);
        await using var scope = demo.Server.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IPasalDb>();
        var real = Conversation.Start(ChannelKind.Telegram, "real", "Real customer");
        db.Conversations.Add(real);
        await db.SaveChangesAsync(default);

        await new DeleteOldDemosHandler(db, TimeProvider.System).Handle(new DeleteOldDemosCommand(), default);
        Assert.Equal(3, (await ConversationsAsync(visitor)).Length);

        await new DeleteOldDemosHandler(db, new Tomorrow()).Handle(new DeleteOldDemosCommand(), default);
        Assert.Empty(await ConversationsAsync(visitor));
        Assert.True(await db.Conversations.AnyAsync(c => c.Id == real.Id));
        Assert.False(await db.WebhookEvents.AnyAsync(e => e.Channel == ChannelKind.Simulator));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_page_is_told_whether_real_ai_is_on(bool aiEnabled)
    {
        await using var server = demo.Server.WithWebHostBuilder(b => b.UseSetting("Ai:Enabled", aiEnabled.ToString()));
        using var client = server.CreateClient();

        var status = await client.GetFromJsonAsync<JsonElement>("/api/demo");

        Assert.True(status.GetProperty("enabled").GetBoolean());
        Assert.Equal(aiEnabled, status.GetProperty("realAi").GetBoolean());
    }

    [Fact]
    public async Task Turning_the_demo_off_ends_visits()
    {
        using var visitor = await StartAsync();
        await using var off = DemoApp.Create(app, enabled: false);
        using var client = off.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", visitor.DefaultRequestHeaders.GetValues("Cookie"));

        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/api/conversations")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/conversations")).StatusCode);
        Assert.False((await client.GetFromJsonAsync<JsonElement>("/api/demo")).GetProperty("enabled").GetBoolean());
        Assert.NotEqual(HttpStatusCode.OK, (await client.PostAsync("/api/demo/session", null)).StatusCode);
    }

    [Theory]
    [InlineData("/", HttpStatusCode.OK)]
    [InlineData("/inbox/123", HttpStatusCode.OK)]
    [InlineData("/missing.js", HttpStatusCode.Unauthorized)]
    [InlineData("/api/missing", HttpStatusCode.Unauthorized)]
    [InlineData("/webhooks/missing", HttpStatusCode.Unauthorized)]
    public async Task The_site_is_served_next_to_the_api(string path, HttpStatusCode expected)
    {
        using var client = demo.Server.CreateClient();
        using var response = await client.GetAsync(path);

        Assert.Equal(expected, response.StatusCode);
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        Assert.Equal(expected == HttpStatusCode.OK, (await response.Content.ReadAsStringAsync()).Contains("test site", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Limits_go_by_the_address_the_proxy_adds_not_the_one_the_caller_claims()
    {
        using var client = demo.Server.CreateClient();
        async Task<HttpStatusCode> StartFromAsync(string addresses)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/demo/session");
            request.Headers.Add("X-Forwarded-For", addresses);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await StartFromAsync($"1.2.3.{i}, 203.0.113.7"));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await StartFromAsync("1.2.3.99, 203.0.113.7"));
        Assert.Equal(HttpStatusCode.OK, await StartFromAsync("203.0.113.7, 203.0.113.8"));
    }

    private sealed class Tomorrow : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + DeleteOldDemosHandler.KeepFor + TimeSpan.FromHours(1);
    }

    private async Task<int> UsedAsync()
    {
        await using var scope = demo.Server.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<Infrastructure.Persistence.PasalDbContext>().AiUsage.SumAsync(u => u.Calls);
    }

    private Task<HttpClient> StartAsync() => SignInAsync(null);

    private async Task<HttpClient> SignInAsync(string? email)
    {
        // Starts are limited per address, so each client comes from its own.
        var address = new IPAddress([10, 1, (byte)Random.Shared.Next(256), (byte)Random.Shared.Next(256)]);
        using var signIn = new HttpClient(demo.Server.Server.CreateHandler(c => c.Connection.RemoteIpAddress = address))
        {
            BaseAddress = demo.Server.Server.BaseAddress,
        };
        using var response = email is null
            ? await signIn.PostAsync("/api/demo/session", null)
            : await signIn.PostAsJsonAsync("/api/session", new { email, password = PasalApp.AgentPassword });
        response.EnsureSuccessStatusCode();
        var client = demo.Server.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", response.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        return client;
    }

    private static async Task<JsonElement[]> ConversationsAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement[]>("/api/conversations"))!;

    private static Task<JsonElement> SalesAsync(HttpClient client, Guid id) =>
        client.GetFromJsonAsync<JsonElement>($"/api/conversations/{id}/sales")!;

    /// <summary>Waits until all demo customers have written.</summary>
    private static async Task<Guid> SitaAsync(HttpClient client)
    {
        await WaitAsync(async () => (await ConversationsAsync(client)).Length == DemoScript.Customers.Count);
        return (await ConversationsAsync(client)).Single(c => c.GetProperty("customerName").GetString() == "Sita Rai").GetProperty("id").GetGuid();
    }

    private static async Task SayAsync(HttpClient client, Guid id, object message)
    {
        using var response = await client.PostAsJsonAsync($"/api/demo/conversations/{id}/messages", message);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    private static Task WaitForMessagesAsync(HttpClient client, Guid id, int count) => WaitAsync(async () =>
        (await client.GetFromJsonAsync<JsonElement[]>($"/api/conversations/{id}/messages"))!.Length == count);

    private static async Task<JsonElement> SuggestAsync(HttpClient client, Guid id)
    {
        using var response = await client.PostAsJsonAsync($"/api/conversations/{id}/suggestion", new { again = false });
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task WaitAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!await condition())
        {
            await Task.Delay(50, timeout.Token);
        }
    }
}
