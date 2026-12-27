using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Pasal.Infrastructure.Accounts;

namespace Pasal.IntegrationTests;

[Collection(PasalAppGroup.Name)]
public sealed class LoginTests(PasalApp app)
{
    private static int _nextIp;

    // Sign-ins are limited per address, so each test comes from its own.
    private readonly IPAddress _ip = new([10, 0, 0, (byte)Interlocked.Increment(ref _nextIp)]);

    [Fact]
    public void Only_these_endpoints_work_without_a_login()
    {
        var open = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(e => $"{string.Join(",", e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [])} {e.RoutePattern.RawText}")
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            [
                " /health",
                "DELETE /api/session",
                "GET /api/demo",
                "GET /webhooks/Instagram", "GET /webhooks/Messenger", "GET /webhooks/WhatsApp",
                "POST /api/session",
                "POST /webhooks/Instagram", "POST /webhooks/Messenger", "POST /webhooks/Telegram", "POST /webhooks/WhatsApp",
            ],
            open);
    }

    [Theory]
    [InlineData("GET", "/api/session")]
    [InlineData("GET", "/api/info")]
    [InlineData("GET", "/api/conversations")]
    [InlineData("GET", "/api/images/0197f0a0-0000-7000-8000-000000000000")]
    [InlineData("POST", "/api/conversations/0197f0a0-0000-7000-8000-000000000000/read")]
    [InlineData("POST", "/hubs/inbox/negotiate?negotiateVersion=1")]
    [InlineData("GET", "/openapi/v1.json")]
    [InlineData("GET", "/no-such-page")]
    public async Task Visitors_are_refused(string method, string path)
    {
        using var client = app.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Signing_in_opens_a_session_and_signing_out_ends_it()
    {
        using var signedIn = await SignInAsync(PasalApp.AgentEmail.ToUpperInvariant(), PasalApp.AgentPassword);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        var cookie = signedIn.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);

        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        Assert.Contains(PasalApp.AgentEmail, await client.GetStringAsync(new Uri("/api/session", UriKind.Relative)), StringComparison.Ordinal);

        using var signedOut = await client.DeleteAsync(new Uri("/api/session", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NoContent, signedOut.StatusCode);
        Assert.Contains(signedOut.Headers.GetValues("Set-Cookie"), c => c.StartsWith("pasal=;", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(PasalApp.AgentEmail, "wrong password")]
    [InlineData("nobody@shop.test", PasalApp.AgentPassword)]
    [InlineData(PasalApp.AgentEmail, "")]
    [InlineData(null, null)]
    public async Task Wrong_details_all_get_the_same_answer(string? email, string? password)
    {
        using var refused = await SignInAsync(email, password);

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.False(refused.Headers.Contains("Set-Cookie"));
        using var body = await JsonDocument.ParseAsync(await refused.Content.ReadAsStreamAsync());
        Assert.Equal("Wrong email or password.", body.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Five_wrong_passwords_pause_the_account()
    {
        for (var i = 0; i < 5; i++)
        {
            await AssertSignInAsync(HttpStatusCode.Unauthorized, PasalApp.LockedEmail, "wrong password");
        }

        await AssertSignInAsync(HttpStatusCode.Unauthorized, PasalApp.LockedEmail, PasalApp.AgentPassword);
    }

    [Fact]
    public async Task Too_many_tries_from_one_address_are_refused()
    {
        for (var i = 0; i < 10; i++)
        {
            await AssertSignInAsync(HttpStatusCode.Unauthorized, "nobody@shop.test", "x");
        }

        await AssertSignInAsync(HttpStatusCode.TooManyRequests, PasalApp.AgentEmail, PasalApp.AgentPassword);
    }

    [Fact]
    public async Task Accounts_follow_the_settings()
    {
        static AgentAccount Account(string email, string password = PasalApp.AgentPassword) => new() { Email = email, Password = password };
        var owner = new AgentAccount { Email = PasalApp.OwnerEmail, Password = PasalApp.AgentPassword, IsOwner = true };
        AgentAccount[] others = [owner, Account(PasalApp.AgentEmail), Account(PasalApp.LockedEmail)];
        await app.Services.SyncAgentsAsync([.. others, Account(PasalApp.ChangedEmail)]);
        var agentStamp = await StampAsync(PasalApp.AgentEmail);
        var changedStamp = await StampAsync(PasalApp.ChangedEmail);

        await app.Services.SyncAgentsAsync([.. others, Account(PasalApp.ChangedEmail, "another long password")]);

        // A new stamp ends open sessions. Nobody else is signed out.
        Assert.NotEqual(changedStamp, await StampAsync(PasalApp.ChangedEmail));
        Assert.Equal(agentStamp, await StampAsync(PasalApp.AgentEmail));
        await AssertSignInAsync(HttpStatusCode.Unauthorized, PasalApp.ChangedEmail, PasalApp.AgentPassword);
        await AssertSignInAsync(HttpStatusCode.OK, PasalApp.ChangedEmail, "another long password");

        var weak = await Assert.ThrowsAsync<InvalidOperationException>(
            () => app.Services.SyncAgentsAsync([.. others, Account("new@shop.test", "short")]));
        Assert.Contains("at least 12", weak.Message, StringComparison.Ordinal);

        Assert.Equal(3, await app.Services.SyncAgentsAsync(others));
        Assert.Null(await StampAsync(PasalApp.ChangedEmail));
        await AssertSignInAsync(HttpStatusCode.Unauthorized, PasalApp.ChangedEmail, "another long password");
    }

    [Fact]
    public async Task The_owner_role_follows_the_settings()
    {
        static AgentAccount[] Accounts(bool changedIsOwner) =>
        [
            new() { Email = PasalApp.OwnerEmail, Password = PasalApp.AgentPassword, IsOwner = true },
            new() { Email = PasalApp.AgentEmail, Password = PasalApp.AgentPassword },
            new() { Email = PasalApp.LockedEmail, Password = PasalApp.AgentPassword, IsOwner = changedIsOwner },
        ];

        await app.Services.SyncAgentsAsync(Accounts(true));
        Assert.True(await IsOwnerAsync(PasalApp.LockedEmail));

        await app.Services.SyncAgentsAsync(Accounts(false));
        Assert.False(await IsOwnerAsync(PasalApp.LockedEmail));
    }

    private async Task<bool> IsOwnerAsync(string email)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<Agent>>();
        return (await signIn.CreateUserPrincipalAsync((await signIn.UserManager.FindByEmailAsync(email))!)).IsInRole("Owner");
    }

    private async Task<string?> StampAsync(string email)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<Agent>>().FindByEmailAsync(email))?.SecurityStamp;
    }

    private async Task<HttpResponseMessage> SignInAsync(string? email, string? password)
    {
        using var client = new HttpClient(app.Server.CreateHandler(context => context.Connection.RemoteIpAddress = _ip))
        {
            BaseAddress = app.Server.BaseAddress,
        };
        return await client.PostAsJsonAsync("/api/session", new { email, password });
    }

    private async Task AssertSignInAsync(HttpStatusCode expected, string email, string password)
    {
        using var response = await SignInAsync(email, password);
        Assert.Equal(expected, response.StatusCode);
    }
}
