// Runs the AI test set against the real Claude API and reports accuracy per task. Every run costs money.
//   dotnet run --project tests/Pasal.AiEval [-- <model>]
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Anthropic;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pasal.Ai;
using Pasal.Application.Ai;
using Pasal.Application.Catalog;
using Pasal.Domain.Catalog;
using Pasal.Application.Sales;
using Pasal.Domain.Messaging;
using Pasal.Domain.Sales;

#pragma warning disable CA1869 // Used once.
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
#pragma warning restore CA1869
var cases = JsonSerializer.Deserialize<Cases>(
    await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "cases.json")), json)!;
var options = new AiOptions();
if (args.Length > 0)
{
    options.Model = args[0];
}

using var logs = LoggerFactory.Create(b => b.AddSimpleConsole(o => o.SingleLine = true));
var assistant = new ClaudeAssistant(new AnthropicClient(), Options.Create(options), logs.CreateLogger<ClaudeAssistant>());
var shop = new ShopKnowledge(WithIds(DemoCatalog.Products()), WithIds(DemoCatalog.Faq()));
var parallel = new ParallelOptions { MaxDegreeOfParallelism = 4 };
var results = new System.Collections.Concurrent.ConcurrentBag<(string Task, bool Passed, string? Miss)>();

await Parallel.ForEachAsync(cases.Sort, parallel, async (c, ct) =>
{
    try
    {
        var label = await assistant.SortAsync([new ChatLine(true, c.Text)], ct);
        Record("category", label.Category == c.Category, $"{c.Text} => {label.Category}, expected {c.Category}");
        Record("urgent", label.IsUrgent == c.Urgent, $"{c.Text} => urgent {label.IsUrgent}, expected {c.Urgent}");
        Record("language", label.Language == c.Language, $"{c.Text} => {label.Language}, expected {c.Language}");
    }
    catch (AiException ex)
    {
        Record("category", false, $"{c.Text} => {ex.Message}");
    }
});

await Parallel.ForEachAsync(cases.Reply, parallel, async (c, ct) =>
{
    try
    {
        var conversation = new[] { new ChatLine(true, c.Text) };
        var draft = await assistant.DraftReplyAsync(conversation, shop, ct);
        var needsCheck = GroundingCheck.Check(draft, shop, conversation).NeedsCheck;
        var text = draft.Text.Replace(",", "", StringComparison.Ordinal);
        var passed = needsCheck == c.NeedsCheck
            && c.MustContain.All(x => text.Contains(x, StringComparison.OrdinalIgnoreCase))
            && !c.MustNotContain.Any(x => text.Contains(x, StringComparison.OrdinalIgnoreCase));
        Record("reply", passed, $"{c.Text} => {draft.Text} (needs check: {needsCheck}, expected {c.NeedsCheck})");
    }
    catch (AiException ex)
    {
        Record("reply", false, $"{c.Text} => {ex.Message}");
    }
});

await Parallel.ForEachAsync(cases.Order, parallel, async (c, ct) =>
{
    var name = string.Join(" / ", c.Chat);
    try
    {
        var chat = c.Chat.Select(text => new ChatLine(true, text)).ToList();
        var (items, delivery, notes) = OrderReader.Check(await assistant.ReadOrderAsync(chat, shop, ct), shop, chat);
        var found = items.GroupBy(i => i.Product.Name).ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
        var passed = found.Count == c.Items.Count && found.All(f => c.Items.GetValueOrDefault(f.Key) == f.Value)
            && delivery.Phone == c.Phone && notes.Length > 0 == c.NotInCatalog;
        Record("order", passed, $"{name} => {string.Join(", ", found.Select(f => $"{f.Value} x {f.Key}"))}; phone '{delivery.Phone}'; {notes}");
    }
    catch (AiException ex)
    {
        Record("order", false, $"{name} => {ex.Message}");
    }
});

await Parallel.ForEachAsync(cases.Payment, parallel, async (c, ct) =>
{
    try
    {
        var image = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "images", c.Image), ct);
        var r = await assistant.ReadPaymentAsync(image, "image/png", ct);
        var passed = r.IsPayment == c.IsPayment && r.AmountNpr == c.AmountNpr && r.TransactionId == c.TransactionId && r.Outcome == c.Outcome;
        Record("payment", passed, $"{c.Image} => {r}");
    }
    catch (AiException ex)
    {
        Record("payment", false, $"{c.Image} => {ex.Message}");
    }
});

Console.WriteLine($"\nModel: {options.Model}");
foreach (var task in results.GroupBy(r => r.Task).OrderBy(g => g.Key))
{
    Console.WriteLine($"{task.Key,-10} {task.Count(r => r.Passed)}/{task.Count()}");
    foreach (var miss in task.Where(r => !r.Passed))
    {
        Console.WriteLine($"  MISS {miss.Miss}");
    }
}

void Record(string task, bool passed, string miss) => results.Add((task, passed, passed ? null : miss));

// The database normally assigns ids.
static IReadOnlyList<T> WithIds<T>(IReadOnlyList<T> items) where T : class
{
    var id = typeof(T).GetProperty(nameof(Product.Id), BindingFlags.Public | BindingFlags.Instance)!;
    for (var i = 0; i < items.Count; i++)
    {
        id.SetValue(items[i], i + 1);
    }

    return items;
}

internal sealed record Cases(SortCase[] Sort, ReplyCase[] Reply, OrderCase[] Order, PaymentCase[] Payment);

internal sealed record SortCase(string Text, MessageCategory Category, bool Urgent, CustomerLanguage Language);

internal sealed record ReplyCase(string Text, bool NeedsCheck, string[] MustContain, string[] MustNotContain);

internal sealed record OrderCase(string[] Chat, Dictionary<string, int> Items, string Phone, bool NotInCatalog);

internal sealed record PaymentCase(string Image, bool IsPayment, decimal? AmountNpr, string? TransactionId, PaymentOutcome Outcome);
