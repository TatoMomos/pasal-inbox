using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Pasal.IntegrationTests;

[Collection(PasalAppGroup.Name)]
public sealed class AiInboxTests(PasalApp app) : InboxTest(app)
{
    [Fact]
    public async Task New_messages_are_labelled_and_replying_clears_urgent()
    {
        var id = await StartConversationAsync("It arrived broken");

        var labelled = await WaitForConversationAsync(c => c.GetProperty("category").ValueKind == JsonValueKind.String);
        Assert.Equal("Complaint", labelled.GetProperty("category").GetString());
        Assert.True(labelled.GetProperty("isUrgent").GetBoolean());

        using var reply = await ReplyAsync(id, Guid.NewGuid(), "Sorry!");
        Assert.False((await WaitForConversationAsync()).GetProperty("isUrgent").GetBoolean());
    }

    [Fact]
    public async Task A_message_the_ai_cannot_sort_still_reaches_the_inbox()
    {
        var id = await StartConversationAsync("unsortable " + ChatId);
        await WaitUntilAsync(() => Task.FromResult(App.Assistant.Sorted.Any(c => c[^1].Text == "unsortable " + ChatId)));

        Assert.Single(await MessagesAsync(id));
        Assert.Equal(JsonValueKind.Null, (await WaitForConversationAsync()).GetProperty("category").ValueKind);
    }

    [Fact]
    public async Task Suggestion_is_drafted_once_and_never_sent_without_an_agent()
    {
        var id = await StartConversationAsync("kati ho " + ChatId);

        var first = await SuggestAsync(id);
        var second = await SuggestAsync(id);

        Assert.Equal("Rs 1500 ho", first.GetProperty("text").GetString());
        Assert.Equal("Cotton Kurta", Assert.Single(first.GetProperty("sources").EnumerateArray()).GetString());
        Assert.False(first.GetProperty("needsCheck").GetBoolean());
        Assert.Equal(first.GetProperty("id").GetGuid(), second.GetProperty("id").GetGuid());
        Assert.Single(App.Assistant.Drafted, c => c[^1].Text == "kati ho " + ChatId);
        Assert.Single(await MessagesAsync(id));
        Assert.Empty(SentToCustomer());
    }

    [Fact]
    public async Task Two_agents_cannot_send_the_same_suggestion()
    {
        var id = await StartConversationAsync();
        var suggestion = (await SuggestAsync(id)).GetProperty("id").GetGuid();

        var replies = await Task.WhenAll(
            ReplyAsync(id, Guid.NewGuid(), "Rs 1500 ho", suggestion),
            ReplyAsync(id, Guid.NewGuid(), "Rs 1500 ho hajur", suggestion));

        Assert.Equal([HttpStatusCode.Accepted, HttpStatusCode.Conflict], replies.Select(r => r.StatusCode).Order());
        await WaitForStatusAsync(id, 2, "Sent");
        Assert.Single(SentToCustomer());
    }

    [Fact]
    public async Task Discarded_suggestion_stays_discarded_until_the_agent_asks_again()
    {
        var id = await StartConversationAsync();
        var first = (await SuggestAsync(id)).GetProperty("id").GetGuid();

        using var discard = await Client.PostAsync(new Uri($"/api/conversations/{id}/suggestion/{first}/discard", UriKind.Relative), null);
        Assert.Equal(HttpStatusCode.NoContent, discard.StatusCode);
        Assert.Equal("Discarded", (await SuggestAsync(id)).GetProperty("status").GetString());

        var again = await SuggestAsync(id, again: true);
        Assert.Equal("Proposed", again.GetProperty("status").GetString());
        Assert.NotEqual(first, again.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Suggestion_endpoint_reports_when_there_is_nothing_to_suggest()
    {
        var id = await StartConversationAsync("unanswerable");
        using var failed = await RequestSuggestionAsync(id);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);

        using var reply = await ReplyAsync(id, Guid.NewGuid(), "hi");
        using var answered = await RequestSuggestionAsync(id);
        using var unknown = await RequestSuggestionAsync(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NoContent, answered.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    private Task<HttpResponseMessage> RequestSuggestionAsync(Guid id, bool again = false) =>
        Client.PostAsJsonAsync($"/api/conversations/{id}/suggestion", new { again });

    private async Task<JsonElement> SuggestAsync(Guid id, bool again = false)
    {
        using var response = await RequestSuggestionAsync(id, again);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
