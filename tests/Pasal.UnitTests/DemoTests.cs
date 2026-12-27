using Pasal.Application.Ai;
using Pasal.Application.Catalog;
using Pasal.Application.Demo;
using Pasal.Domain.Messaging;
using Pasal.Domain.Sales;

namespace Pasal.UnitTests;

public sealed class DemoTests
{
    private readonly CountingAssistant _ai = new();
    private readonly Budget _budget = new();
    private readonly Visitor _visitor = new();
    private readonly DemoAssistant _demo;

    public DemoTests() => _demo = new DemoAssistant(_ai, _budget, new VisitorLimits(TimeProvider.System), _visitor);

    public static TheoryData<string> Lines => [.. DemoScript.Customers.SelectMany(c => c.Lines).Select(l => l.Text)];

    [Theory]
    [MemberData(nameof(Lines))]
    public void Saved_replies_only_rely_on_the_demo_catalog(string text)
    {
        var line = DemoScript.Find(text)!;
        var titles = DemoCatalog.Products().Select(p => p.Name).Concat(DemoCatalog.Faq().Select(f => f.Question)).ToList();
        Assert.All(line.Sources, source => Assert.Contains(source, titles));
        Assert.InRange(text.Length, 1, WriteAsCustomerCommand.MaxLength);

        // Sources are checked by name above, so this only checks the prices.
        var numbers = string.Join(' ', DemoCatalog.Products().Select(p => $"{p.Details} {p.PriceNpr:0}").Concat(DemoCatalog.Faq().Select(f => f.Answer)));
        Assert.False(GroundingCheck.Check(new DraftReply(line.Reply, [], true), new([], []), [new(true, numbers)]).NeedsCheck);
    }

    [Fact]
    public async Task Saved_messages_never_use_the_budget()
    {
        _budget.Left = 0;
        foreach (var line in DemoScript.Customers.SelectMany(c => c.Lines))
        {
            await _demo.SortAsync([new(true, line.Text)], default);
            await _demo.DraftReplyAsync([new(true, line.Text)], new([], []), default);
            await _demo.ReadOrderAsync([new(true, line.Text)], new([], []), default);
        }

        await _demo.ReadPaymentAsync(DemoScript.Receipt, "image/png", default);
        Assert.Equal(0, _ai.Calls);
    }

    [Fact]
    public async Task Other_messages_use_the_ai_until_the_budget_is_gone()
    {
        _budget.Left = 1;
        await _demo.DraftReplyAsync([new(true, "my own words")], new([], []), default);

        var error = await Assert.ThrowsAsync<AiException>(() => _demo.DraftReplyAsync([new(true, "my own words")], new([], []), default));

        Assert.True(error.LimitReached);
        Assert.False(error.CanRetry);
        Assert.Equal(1, _ai.Calls);
    }

    [Fact]
    public async Task An_order_with_the_visitors_own_words_in_it_is_read_by_the_ai()
    {
        await _demo.ReadOrderAsync([new(true, "make it two"), new(true, DemoScript.Customers[^1].Lines[1].Text)], new([], []), default);

        Assert.Equal(1, _ai.Calls);
    }

    [Fact]
    public async Task One_address_cannot_use_up_the_budget_for_everyone()
    {
        for (var i = 0; i < VisitorLimits.AiAnswers; i++)
        {
            await _demo.DraftReplyAsync([new(true, "hi")], new([], []), default);
        }

        var left = _budget.Left;
        await Assert.ThrowsAsync<AiException>(() => _demo.DraftReplyAsync([new(true, "hi")], new([], []), default));
        Assert.Equal(left, _budget.Left);

        _visitor.Address = "other";
        await _demo.DraftReplyAsync([new(true, "hi")], new([], []), default);
    }

    private sealed class Budget : IAiBudget
    {
        public int Left { get; set; } = 1000;
        public Task<bool> TryTakeAsync(CancellationToken cancellationToken) => Task.FromResult(Left-- > 0);
    }

    private sealed class Visitor : ICurrentVisitor
    {
        public Guid? Id { get; } = Guid.NewGuid();
        public string? Address { get; set; } = "one";
    }

    private sealed class CountingAssistant : IAiAssistant
    {
        public int Calls { get; private set; }
        public bool IsEnabled => true;

        public Task<MessageLabel> SortAsync(IReadOnlyList<ChatLine> conversation, CancellationToken cancellationToken) =>
            Count(new MessageLabel(MessageCategory.Other, false, CustomerLanguage.Other, LabelConfidence.Low));

        public Task<DraftReply> DraftReplyAsync(IReadOnlyList<ChatLine> conversation, ShopKnowledge shop, CancellationToken cancellationToken) =>
            Count(new DraftReply("ok", [], true));

        public Task<OrderReading> ReadOrderAsync(IReadOnlyList<ChatLine> conversation, ShopKnowledge shop, CancellationToken cancellationToken) =>
            Count(new OrderReading([], null, null, null, []));

        public Task<PaymentReading> ReadPaymentAsync(byte[] image, string contentType, CancellationToken cancellationToken) =>
            Count(DemoScript.ReceiptReading);

        private Task<T> Count<T>(T answer)
        {
            Calls++;
            return Task.FromResult(answer);
        }
    }
}
