namespace Pasal.Domain.Catalog;

public sealed class Product
{
    public const int MaxNameLength = 200;
    public const int MaxDetailsLength = 1000;
    public const decimal MaxPrice = 1_000_000;
    public const int MaxStock = 100_000;

    public int Id { get; private set; }
    public string Name { get; private set; } = "";
    public string Details { get; private set; } = "";
    public decimal PriceNpr { get; private set; }
    public int Stock { get; private set; }
    public byte[] Version { get; private set; } = [];

    private Product() { }

    public static Product Create(string name, string details, decimal priceNpr, int stock)
    {
        var product = new Product();
        product.Edit(name, details, priceNpr, stock);
        return product;
    }

    /// <summary>Orders keep their own copy of the name and price, so this never changes an existing order.</summary>
    public void Edit(string name, string details, decimal priceNpr, int stock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(priceNpr);
        ArgumentOutOfRangeException.ThrowIfNegative(stock);
        Name = name.Trim();
        Details = details.Trim();
        PriceNpr = priceNpr;
        Stock = stock;
    }
}

/// <summary>A shop policy or common question, with the shop's own answer.</summary>
public sealed class FaqEntry
{
    public const int MaxQuestionLength = 500;
    public const int MaxAnswerLength = 1000;

    public int Id { get; private set; }
    public string Question { get; private set; } = "";
    public string Answer { get; private set; } = "";
    public byte[] Version { get; private set; } = [];

    private FaqEntry() { }

    public static FaqEntry Create(string question, string answer)
    {
        var entry = new FaqEntry();
        entry.Edit(question, answer);
        return entry;
    }

    public void Edit(string question, string answer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        ArgumentException.ThrowIfNullOrWhiteSpace(answer);
        Question = question.Trim();
        Answer = answer.Trim();
    }
}
