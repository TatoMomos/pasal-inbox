using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pasal.Application.Catalog;
using Pasal.Infrastructure;
using Pasal.Infrastructure.Persistence;

namespace Pasal.IntegrationTests;

[Collection(PasalAppGroup.Name)]
public sealed class CatalogTests : InboxTest
{
    private readonly HttpClient _owner;
    private readonly string _name = $"Product {Guid.NewGuid():N}";

    public CatalogTests(PasalApp app) : base(app) => _owner = app.CreateOwnerClient();

    [Theory]
    [InlineData("POST", "/api/products")]
    [InlineData("PUT", "/api/products/1")]
    [InlineData("DELETE", "/api/products/1")]
    [InlineData("POST", "/api/faq")]
    [InlineData("PUT", "/api/faq/1")]
    [InlineData("DELETE", "/api/faq/1")]
    public async Task Agents_can_read_the_catalog_but_not_change_it(string method, string path)
    {
        Assert.NotEmpty(await ListAsync(Client, path.Contains("faq", StringComparison.Ordinal) ? "faq" : "products"));

        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative)) { Content = JsonContent.Create(new { }) };
        using var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Owner_adds_edits_and_deletes_a_product()
    {
        Assert.Equal(HttpStatusCode.NoContent, await SendAsync("POST", "products", Product($"  {_name} ", 99.5m, 3)));
        var added = await FindAsync("products", "name", _name);
        Assert.Equal(99.5m, added.GetProperty("priceNpr").GetDecimal());

        Assert.Equal(HttpStatusCode.NoContent, await SendAsync("PUT", Path("products", added), Product(_name, 120, 0, Version(added))));
        Assert.Equal(HttpStatusCode.Conflict, await SendAsync("PUT", Path("products", added), Product(_name, 1, 1, Version(added))));
        var edited = await FindAsync("products", "name", _name);
        Assert.Equal(120, edited.GetProperty("priceNpr").GetDecimal());
        Assert.Equal(0, edited.GetProperty("stock").GetInt32());

        Assert.Equal(HttpStatusCode.NoContent, await SendAsync("DELETE", Path("products", added)));
        Assert.Equal(HttpStatusCode.NotFound, await SendAsync("DELETE", Path("products", added)));
        Assert.Equal(HttpStatusCode.NotFound, await SendAsync("PUT", Path("products", added), Product(_name, 1, 1, Version(edited))));
    }

    [Theory]
    [InlineData("", 10, 1)]
    [InlineData("Topi", 0, 1)]
    [InlineData("Topi", -5, 1)]
    [InlineData("Topi", 10.555, 1)]
    [InlineData("Topi", 2_000_000, 1)]
    [InlineData("Topi", 10, -1)]
    public async Task Bad_products_are_rejected(string name, double price, int stock)
    {
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync("POST", "products", Product(name, (decimal)price, stock)));
    }

    [Fact]
    public async Task Changing_an_answer_replaces_drafts_that_may_be_out_of_date()
    {
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync("POST", "faq", new { question = _name, answer = " " }));
        Assert.Equal(HttpStatusCode.NoContent, await SendAsync("POST", "faq", new { question = _name, answer = "Old" }));
        var id = await StartConversationAsync();
        var before = await SuggestAsync(id);
        Assert.Equal(before, await SuggestAsync(id));

        var entry = await FindAsync("faq", "question", _name);
        Assert.Equal(HttpStatusCode.NoContent,
            await SendAsync("PUT", Path("faq", entry), new { question = _name, answer = "New", version = Version(entry) }));

        Assert.NotEqual(before, await SuggestAsync(id));
        Assert.Equal("New", (await FindAsync("faq", "question", _name)).GetProperty("answer").GetString());
        Assert.Equal(HttpStatusCode.NoContent, await SendAsync("DELETE", Path("faq", entry)));
    }

    [Fact]
    public async Task Orders_keep_the_price_and_name_they_were_made_with()
    {
        Assert.Equal(HttpStatusCode.NoContent, await SendAsync("POST", "products", Product(_name, 700, 5)));
        var product = await FindAsync("products", "name", _name);
        var id = await StartConversationAsync();
        using var draft = await Client.PostAsJsonAsync($"/api/conversations/{id}/orders/draft", new { useAi = false });
        var order = await OrderAsync(id);
        using var edit = await Client.PutAsJsonAsync($"/api/orders/{order.GetProperty("id").GetGuid()}", new
        {
            version = Version(order),
            lines = new[] { new { productId = product.GetProperty("id").GetInt32(), quantity = 1, options = "" } },
            deliveryFee = 0,
        });
        Assert.Equal(HttpStatusCode.NoContent, edit.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, await SendAsync("DELETE", Path("products", product)));

        order = await OrderAsync(id);
        Assert.Equal(700, order.GetProperty("total").GetDecimal());
        Assert.Equal(_name, order.GetProperty("lines")[0].GetProperty("productName").GetString());
        Assert.False(order.GetProperty("lines")[0].GetProperty("inStock").GetBoolean());
    }

    [Fact]
    public async Task Demo_products_do_not_come_back_after_the_owner_deletes_them()
    {
        await using var scope = App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PasalDbContext>();
        await db.Products.ExecuteDeleteAsync();
        await db.FaqEntries.ExecuteDeleteAsync();
        try
        {
            await App.Services.SeedDemoCatalogAsync();

            Assert.Empty(await ListAsync(Client, "products"));
        }
        finally
        {
            // Other tests use the demo shop.
            db.Products.AddRange(DemoCatalog.Products());
            db.FaqEntries.AddRange(DemoCatalog.Faq());
            await db.SaveChangesAsync();
        }
    }

    protected override void Dispose(bool disposing)
    {
        _owner.Dispose();
        base.Dispose(disposing);
    }

    private static object Product(string name, decimal priceNpr, int stock, string? version = null) =>
        new { name, details = "", priceNpr, stock, version };

    private static string? Version(JsonElement item) => item.GetProperty("version").GetString();

    private static string Path(string kind, JsonElement item) => $"{kind}/{item.GetProperty("id").GetInt32()}";

    private static async Task<JsonElement[]> ListAsync(HttpClient client, string kind) =>
        (await client.GetFromJsonAsync<JsonElement[]>($"/api/{kind}"))!;

    private async Task<JsonElement> FindAsync(string kind, string field, string value) =>
        (await ListAsync(_owner, kind)).Single(i => i.GetProperty(field).GetString() == value);

    private async Task<HttpStatusCode> SendAsync(string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri($"/api/{path}", UriKind.Relative));
        request.Content = body is null ? null : JsonContent.Create(body);
        using var response = await _owner.SendAsync(request);
        return response.StatusCode;
    }

    private async Task<Guid> SuggestAsync(Guid id)
    {
        using var response = await Client.PostAsJsonAsync($"/api/conversations/{id}/suggestion", new { again = false });
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> OrderAsync(Guid id) =>
        (await Client.GetFromJsonAsync<JsonElement>($"/api/conversations/{id}/sales")).GetProperty("orders")[0];
}
