using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Pasal.IntegrationTests;

[Collection(PasalAppGroup.Name)]
public sealed class SalesFlowTests(PasalApp app) : InboxTest(app)
{
    private readonly string _transaction = Guid.NewGuid().ToString("N").ToUpperInvariant();

    [Fact]
    public async Task Chat_becomes_an_order_and_a_matching_screenshot_is_approved_by_the_agent()
    {
        var id = await StartConversationAsync("Euta kurta L, Sita, Patan, 9800000000");
        await DraftAsync(id, useAi: true);

        var draft = Orders(await SalesAsync(id)).Single();
        Assert.Equal("Draft", draft.GetProperty("status").GetString());
        Assert.Equal(1500, draft.GetProperty("total").GetDecimal());
        Assert.Empty(draft.GetProperty("missing").EnumerateArray());

        Assert.Equal(HttpStatusCode.NoContent, await EditAsync(draft, quantity: 2, fee: 100));
        Assert.Equal(HttpStatusCode.NoContent, await ActAsync(await OrderAsync(id), "Confirm"));

        var payment = await SendScreenshotAsync(id, "3100", _transaction);
        Assert.Empty(payment.GetProperty("issues").EnumerateArray());
        Assert.Equal("AwaitingPayment", (await OrderAsync(id)).GetProperty("status").GetString());

        Assert.Equal(HttpStatusCode.NoContent, await VerifyAsync(payment));
        var paid = await OrderAsync(id);
        Assert.True(paid.GetProperty("isPaid").GetBoolean());
        Assert.Equal("ToDispatch", paid.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, await VerifyAsync(payment));

        using var image = await Client.GetAsync(new Uri($"/api/images/{payment.GetProperty("attachmentId").GetGuid()}", UriKind.Relative));
        Assert.Equal("image/jpeg", image.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", image.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task Wrong_amount_and_reused_screenshot_need_the_agent_to_accept_them()
    {
        var id = await ConfirmedOrderAsync();
        var first = await SendScreenshotAsync(id, "100", _transaction);
        Assert.Equal(["AmountMismatch"], Issues(first));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await VerifyAsync(first));

        var reused = await SendScreenshotAsync(id, "1500", _transaction, messageId: 3, count: 2);
        Assert.Equal(["DuplicateTransaction"], Issues(reused));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await VerifyAsync(reused, "AmountMismatch"));

        using var reject = await Client.PostAsync(new Uri($"/api/payments/{first.GetProperty("id").GetGuid()}/reject", UriKind.Relative), null);
        Assert.Equal(HttpStatusCode.NoContent, reject.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, await VerifyAsync(reused));
    }

    [Fact]
    public async Task Two_agents_cannot_overwrite_each_other()
    {
        var id = await StartConversationAsync("order, 9800000000");
        await DraftAsync(id, useAi: true);
        var seen = await OrderAsync(id);

        var results = await Task.WhenAll(EditAsync(seen, 2, 0), EditAsync(seen, 3, 0));

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], results.Order());
        Assert.Equal(HttpStatusCode.Conflict, await ActAsync(seen, "Cancel"));
    }

    [Fact]
    public async Task Starting_two_drafts_at_once_leaves_one()
    {
        var id = await StartConversationAsync("order, 9800000000");

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            Client.PostAsJsonAsync($"/api/conversations/{id}/orders/draft", new { useAi = false })));

        var draft = await OrderAsync(id);
        Assert.Equal(4, draft.GetProperty("missing").GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, await ActAsync(draft, "Confirm"));
    }

    [Fact]
    public async Task Ordinary_photos_are_shown_but_are_not_payments()
    {
        var id = await StartConversationAsync();
        await PostWebhookAsync(ImageUpdate(2, "photo"));
        await WaitUntilAsync(() => Task.FromResult(App.Assistant.ImagesRead.Contains($"photo_{ChatId}")));
        await PostWebhookAsync(ImageUpdate(3, "html"));

        await WaitUntilAsync(async () => (await MessagesAsync(id)) is [_, var photo, var fake]
            && photo.GetProperty("image").GetProperty("state").GetString() == "Stored"
            && fake.GetProperty("image").GetProperty("state").GetString() == "Failed");
        Assert.Empty((await SalesAsync(id)).GetProperty("payments").EnumerateArray());
        using var image = await Client.GetAsync(new Uri(
            $"/api/images/{(await MessagesAsync(id))[2].GetProperty("image").GetProperty("id").GetGuid()}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, image.StatusCode);
    }

    [Fact]
    public async Task Bad_order_edits_are_rejected()
    {
        var id = await StartConversationAsync("order, 9800000000");
        await DraftAsync(id, useAi: true);
        var order = await OrderAsync(id);

        Assert.Equal(HttpStatusCode.BadRequest, await EditAsync(order, 0, 0));
        Assert.Equal(HttpStatusCode.BadRequest, await EditAsync(order, 1, -1));
        Assert.Equal(HttpStatusCode.BadRequest, await EditAsync(order, 1, 0, productId: 987654));
    }

    private async Task<Guid> ConfirmedOrderAsync()
    {
        var id = await StartConversationAsync("order, 9800000000");
        await DraftAsync(id, useAi: true);
        Assert.Equal(HttpStatusCode.NoContent, await ActAsync(await OrderAsync(id), "Confirm"));
        return id;
    }

    private async Task DraftAsync(Guid id, bool useAi)
    {
        using var response = await Client.PostAsJsonAsync($"/api/conversations/{id}/orders/draft", new { useAi });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private Task<JsonElement> SalesAsync(Guid id) => Client.GetFromJsonAsync<JsonElement>($"/api/conversations/{id}/sales");

    private async Task<JsonElement> OrderAsync(Guid id) => Orders(await SalesAsync(id)).Single();

    private static JsonElement.ArrayEnumerator Orders(JsonElement sales) => sales.GetProperty("orders").EnumerateArray();

    private static IEnumerable<string?> Issues(JsonElement payment) =>
        payment.GetProperty("issues").EnumerateArray().Select(i => i.GetString());

    private async Task<HttpStatusCode> EditAsync(JsonElement order, int quantity, decimal fee, int? productId = null)
    {
        using var response = await Client.PutAsJsonAsync($"/api/orders/{order.GetProperty("id").GetGuid()}", new
        {
            version = order.GetProperty("version").GetString(),
            lines = new[]
            {
                new { productId = productId ?? order.GetProperty("lines")[0].GetProperty("productId").GetInt32(), quantity, options = "L" },
            },
            customerName = "Sita",
            phone = "9800000000",
            address = "Patan",
            deliveryFee = fee,
        });
        return response.StatusCode;
    }

    private async Task<HttpStatusCode> ActAsync(JsonElement order, string action)
    {
        using var response = await Client.PostAsJsonAsync($"/api/orders/{order.GetProperty("id").GetGuid()}/action",
            new { version = order.GetProperty("version").GetString(), action });
        return response.StatusCode;
    }

    private async Task<HttpStatusCode> VerifyAsync(JsonElement payment, params string[] acceptedIssues)
    {
        using var response = await Client.PostAsJsonAsync($"/api/payments/{payment.GetProperty("id").GetGuid()}/verify",
            new { orderId = payment.GetProperty("orderId").GetGuid(), acceptedIssues });
        return response.StatusCode;
    }

    /// <summary>Returns the newest payment once <paramref name="count"/> have been read.</summary>
    private async Task<JsonElement> SendScreenshotAsync(Guid id, string amount, string transaction, long messageId = 2, int count = 1)
    {
        await PostWebhookAsync(ImageUpdate(messageId, $"pay_{amount}_{transaction}"));
        JsonElement[] payments = [];
        await WaitUntilAsync(async () =>
        {
            payments = [.. (await SalesAsync(id)).GetProperty("payments").EnumerateArray()];
            return payments.Length == count;
        });
        return payments[0];
    }

    private string ImageUpdate(long messageId, string file) => JsonSerializer.Serialize(new
    {
        update_id = NextId(),
        message = new
        {
            message_id = messageId,
            chat = new { id = ChatId, type = "private", first_name = CustomerName },
            date = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            photo = new[]
            {
                new { file_id = "thumbnail", width = 90, file_size = 1000 },
                new { file_id = file.StartsWith("pay_", StringComparison.Ordinal) ? file : $"{file}_{ChatId}", width = 800, file_size = 90000 },
            },
        },
    });
}
