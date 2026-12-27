using Pasal.Domain.Catalog;

namespace Pasal.Domain.Sales;

public enum OrderStatus
{
    Draft = 0,
    AwaitingPayment = 1,
    ToDispatch = 2,
    Dispatched = 3,
    Cancelled = 4,
}

public enum OrderAction
{
    Confirm = 0,
    ConfirmCashOnDelivery = 1,
    Dispatch = 2,
    Cancel = 3,
}

public enum OrderDetail
{
    Items = 0,
    CustomerName = 1,
    Phone = 2,
    Address = 3,
}

public sealed record OrderItem(Product Product, int Quantity, string Options);

public sealed record DeliveryDetails(string CustomerName, string Phone, string Address);

/// <summary>An order from a conversation. The AI can only fill in a draft; every later step is an agent's action.</summary>
public sealed class Order
{
    public const int MaxQuantity = 999;
    public const int MaxLines = 50;
    public const decimal MaxDeliveryFee = 100_000;
    public const int MaxTextLength = 500;

    private readonly List<OrderLine> _lines = [];

    public Guid Id { get; private set; }
    public Guid ConversationId { get; private set; }
    public OrderStatus Status { get; private set; }
    public IReadOnlyList<OrderLine> Lines => _lines;
    public string CustomerName { get; private set; } = "";
    public string Phone { get; private set; } = "";
    public string Address { get; private set; } = "";
    public decimal DeliveryFee { get; private set; }
    public bool IsCashOnDelivery { get; private set; }
    public bool IsPaid { get; private set; }

    /// <summary>Things the customer asked for that aren't in the catalog.</summary>
    public string Notes { get; private set; } = "";

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Changes on every edit, so editing only the lines still updates <see cref="Version"/>.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }
    public byte[] Version { get; private set; } = [];

    public decimal Total => _lines.Sum(l => l.UnitPrice * l.Quantity) + DeliveryFee;

    public IReadOnlyList<OrderDetail> Missing
    {
        get
        {
            var missing = new List<OrderDetail>();
            if (_lines.Count == 0)
            {
                missing.Add(OrderDetail.Items);
            }

            if (CustomerName.Length == 0)
            {
                missing.Add(OrderDetail.CustomerName);
            }

            if (Phone.Length == 0)
            {
                missing.Add(OrderDetail.Phone);
            }

            if (Address.Length == 0)
            {
                missing.Add(OrderDetail.Address);
            }

            return missing;
        }
    }

    private Order() { }

    public static Order Draft(Guid conversationId, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        ConversationId = conversationId,
        CreatedAt = now,
        UpdatedAt = now,
    };

    /// <summary>Replaces the draft's contents. Prices always come from the catalog.</summary>
    public void Edit(IReadOnlyList<OrderItem> items, DeliveryDetails delivery, decimal deliveryFee, string notes, DateTimeOffset now)
    {
        if (Status != OrderStatus.Draft)
        {
            throw new InvalidOperationException("Only a draft can be edited.");
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(items.Count, MaxLines);
        ArgumentOutOfRangeException.ThrowIfNegative(deliveryFee);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(deliveryFee, MaxDeliveryFee);

        var lines = items.Select(OrderLine.From).ToList();
        _lines.Clear();
        _lines.AddRange(lines);
        CustomerName = Clean(delivery.CustomerName);
        Phone = Clean(delivery.Phone);
        Address = Clean(delivery.Address);
        DeliveryFee = deliveryFee;
        Notes = Clean(notes);
        UpdatedAt = now;
    }

    /// <summary>Returns false when the order isn't in a state that allows the action.</summary>
    public bool TryApply(OrderAction action, DateTimeOffset now)
    {
        OrderStatus? next = action switch
        {
            OrderAction.Confirm when Status == OrderStatus.Draft && Missing.Count == 0 => OrderStatus.AwaitingPayment,
            OrderAction.ConfirmCashOnDelivery when Status == OrderStatus.Draft && Missing.Count == 0 => OrderStatus.ToDispatch,
            OrderAction.Dispatch when Status == OrderStatus.ToDispatch => OrderStatus.Dispatched,
            OrderAction.Cancel when Status is OrderStatus.Draft or OrderStatus.AwaitingPayment or OrderStatus.ToDispatch => OrderStatus.Cancelled,
            _ => null,
        };
        if (next is not { } status)
        {
            return false;
        }

        IsCashOnDelivery |= action == OrderAction.ConfirmCashOnDelivery;
        Status = status;
        UpdatedAt = now;
        return true;
    }

    public bool TryMarkPaid(DateTimeOffset now)
    {
        if (Status != OrderStatus.AwaitingPayment)
        {
            return false;
        }

        IsPaid = true;
        Status = OrderStatus.ToDispatch;
        UpdatedAt = now;
        return true;
    }

    internal static string Clean(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= MaxTextLength ? trimmed : trimmed[..MaxTextLength];
    }
}

/// <summary>The name and price are copies, so later catalog changes don't rewrite old orders.</summary>
public sealed class OrderLine
{
    public int Id { get; private set; }
    public int ProductId { get; private set; }
    public string ProductName { get; private set; } = "";
    public decimal UnitPrice { get; private set; }
    public int Quantity { get; private set; }

    /// <summary>Size, colour and similar choices.</summary>
    public string Options { get; private set; } = "";

    private OrderLine() { }

    internal static OrderLine From(OrderItem item)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(item.Quantity, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(item.Quantity, Order.MaxQuantity);
        return new OrderLine
        {
            ProductId = item.Product.Id,
            ProductName = item.Product.Name,
            UnitPrice = item.Product.PriceNpr,
            Quantity = item.Quantity,
            Options = Order.Clean(item.Options),
        };
    }
}
