using Pasal.Application.Ai;
using Pasal.Application.Catalog;
using Pasal.Application.Sales;
using Pasal.Domain.Messaging;
using Pasal.Domain.Sales;

namespace Pasal.UnitTests;

public sealed class SalesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);
    private static readonly DeliveryDetails Delivery = new("Sita Rai", "9800000000", "Patan");
    private static readonly Conversation Chat = Conversation.Start(ChannelKind.Telegram, "1", "Sita");

    [Fact]
    public void Total_uses_catalog_prices_and_the_delivery_fee() => Assert.Equal(3100, Filled(quantity: 2, fee: 100).Total);

    [Fact]
    public void Order_cannot_be_confirmed_until_every_detail_is_there()
    {
        var order = Order.Draft(Chat.Id, Now);
        order.Edit([], Delivery with { Phone = " " }, 0, "", Now);

        Assert.Equal([OrderDetail.Items, OrderDetail.Phone], order.Missing);
        Assert.False(order.TryApply(OrderAction.Confirm, Now));
        Assert.False(order.TryApply(OrderAction.ConfirmCashOnDelivery, Now));
    }

    [Fact]
    public void Prepaid_order_is_dispatched_only_after_payment()
    {
        var order = Filled();
        Assert.True(order.TryApply(OrderAction.Confirm, Now));
        Assert.False(order.TryApply(OrderAction.Dispatch, Now));
        Assert.True(order.TryMarkPaid(Now));
        Assert.False(order.TryMarkPaid(Now));
        Assert.True(order.TryApply(OrderAction.Dispatch, Now));
        Assert.False(order.TryApply(OrderAction.Cancel, Now));
    }

    [Fact]
    public void Cash_on_delivery_goes_straight_to_dispatch_without_being_paid()
    {
        var order = Filled();
        Assert.True(order.TryApply(OrderAction.ConfirmCashOnDelivery, Now));
        Assert.Equal(OrderStatus.ToDispatch, order.Status);
        Assert.False(order.IsPaid);
    }

    [Fact]
    public void Confirmed_order_cannot_be_edited()
    {
        var order = Filled();
        order.TryApply(OrderAction.Confirm, Now);
        Assert.Throws<InvalidOperationException>(() => order.Edit([], Delivery, 0, "", Now));
    }

    [Fact]
    public void Payment_goes_to_the_order_with_the_same_total_before_the_newest_one()
    {
        var older = Confirmed(quantity: 1);
        var newer = Confirmed(quantity: 2, now: Now.AddHours(1));

        Assert.Same(older, Proof(1500).FindOrder([newer, older]));
        Assert.Same(newer, Proof(999).FindOrder([newer, older]));
        Assert.Null(Proof(1500).FindOrder([Filled()]));
    }

    [Fact]
    public void Good_payment_has_no_issues() => Assert.Empty(Proof(1500).Check(Confirmed(), transactionSeenBefore: false));

    [Fact]
    public void Every_doubt_about_a_payment_is_listed()
    {
        Assert.Equal([PaymentIssue.AmountMismatch, PaymentIssue.DuplicateTransaction, PaymentIssue.NotCompleted, PaymentIssue.HardToRead],
            Proof(150, outcome: PaymentOutcome.Pending, confidence: LabelConfidence.Low).Check(Confirmed(), true));
        Assert.Equal([PaymentIssue.NoOrder, PaymentIssue.AmountMissing, PaymentIssue.TransactionIdMissing],
            Proof(null, transactionId: " - ").Check(null, false));
    }

    [Fact]
    public void Transaction_ids_are_compared_without_spaces_or_case() =>
        Assert.Equal(Proof(1, transactionId: "0ab-12 C").TransactionId, Proof(1, transactionId: "0AB12c").TransactionId);

    [Fact]
    public void Ai_order_keeps_only_catalog_items_and_a_phone_number_the_customer_typed()
    {
        var shop = new ShopKnowledge([DemoCatalog.Products()[0]], []);
        ChatLine[] chat = [new(true, "Euta kurta, phone ९८००-०००००० "), new(false, "9811111111 ma call garnus")];

        var (items, delivery, notes) = OrderReader.Check(new OrderReading(
            [new("product-0", 0, "L"), new("product-77", 1, null)], "Sita", "9800000000", null, ["shoes"]), shop, chat);
        var (_, wrongPhone, _) = OrderReader.Check(new OrderReading([], null, "9811111111", null, []), shop, chat);

        var item = Assert.Single(items);
        Assert.Equal((1, "L", 1500m), (item.Quantity, item.Options, item.Product.PriceNpr));
        Assert.Equal(new DeliveryDetails("Sita", "9800000000", ""), delivery);
        Assert.Contains("shoes", notes, StringComparison.Ordinal);
        Assert.Equal("", wrongPhone.Phone);
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, "image/jpeg")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, "image/png")]
    [InlineData(new byte[] { 0x3C, 0x73, 0x76, 0x67 }, null)]
    [InlineData(new byte[0], null)]
    public void Image_type_comes_from_the_bytes(byte[] bytes, string? expected) =>
        Assert.Equal(expected, Attachment.DetectImageType(bytes));

    private static Order Filled(int quantity = 1, decimal fee = 0, DateTimeOffset? now = null)
    {
        var order = Order.Draft(Chat.Id, now ?? Now);
        order.Edit([new OrderItem(DemoCatalog.Products()[0], quantity, "L")], Delivery, fee, "", now ?? Now);
        return order;
    }

    private static Order Confirmed(int quantity = 1, DateTimeOffset? now = null)
    {
        var order = Filled(quantity, now: now);
        Assert.True(order.TryApply(OrderAction.Confirm, now ?? Now));
        return order;
    }

    private static PaymentProof Proof(
        decimal? amount, string? transactionId = "TX1", PaymentOutcome outcome = PaymentOutcome.Completed,
        LabelConfidence confidence = LabelConfidence.High)
    {
        var message = Chat.Receive(ExternalMessageKey.Create(ChannelKind.Telegram, "1:1"), "Sita", "[photo]", Now);
        return PaymentProof.Create(Attachment.For(message, "file", Now),
            new PaymentReading(true, Wallet.Esewa, amount, transactionId, null, outcome, confidence), Now);
    }
}
