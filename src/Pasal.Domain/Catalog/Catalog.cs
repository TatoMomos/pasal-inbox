namespace Pasal.Domain.Catalog;

public sealed class Product
{
    public int Id { get; private set; }
    public string Name { get; private set; } = "";
    public string Details { get; private set; } = "";
    public decimal PriceNpr { get; private set; }
    public int Stock { get; private set; }

    private Product() { }

    public static Product Create(string name, string details, decimal priceNpr, int stock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(priceNpr);
        ArgumentOutOfRangeException.ThrowIfNegative(stock);
        return new Product { Name = name, Details = details, PriceNpr = priceNpr, Stock = stock };
    }
}

/// <summary>A shop policy or common question, with the shop's own answer.</summary>
public sealed class FaqEntry
{
    public int Id { get; private set; }
    public string Question { get; private set; } = "";
    public string Answer { get; private set; } = "";

    private FaqEntry() { }

    public static FaqEntry Create(string question, string answer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        ArgumentException.ThrowIfNullOrWhiteSpace(answer);
        return new FaqEntry { Question = question, Answer = answer };
    }
}
