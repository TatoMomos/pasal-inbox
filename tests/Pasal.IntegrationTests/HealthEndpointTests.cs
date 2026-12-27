using System.Net;

namespace Pasal.IntegrationTests;

[Collection(PasalAppGroup.Name)]
public sealed class HealthEndpointTests(PasalApp app)
{
    [Fact]
    public async Task Health_returns_ok()
    {
        using var client = app.CreateClient();

        var response = await client.GetAsync(new Uri("/health", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
