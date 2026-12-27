using System.Text;
using Pasal.Application.Ai;
using Pasal.Domain.Sales;

namespace Pasal.Application.Sales;

/// <summary>Turns what the AI read into order contents, keeping only what the catalog and conversation back up.</summary>
public static class OrderReader
{
    public static (List<OrderItem> Items, DeliveryDetails Delivery, string Notes) Check(
        OrderReading reading, ShopKnowledge shop, IReadOnlyList<ChatLine> conversation)
    {
        var products = shop.Products.ToDictionary(ShopKnowledge.IdOf);
        var items = reading.Lines
            .Where(l => products.ContainsKey(l.ProductId))
            .Take(Order.MaxLines)
            .Select(l => new OrderItem(products[l.ProductId], Math.Clamp(l.Quantity, 1, Order.MaxQuantity), l.Options ?? ""))
            .ToList();

        // A wrong phone number loses a delivery, so only accept one the customer actually typed.
        var phone = Digits(reading.Phone);
        var typed = conversation.Where(l => l.FromCustomer).Select(l => Digits(l.Text));
        var isTyped = phone.Length > 0 && typed.Any(t => t.Contains(phone, StringComparison.Ordinal));

        var notes = reading.NotInCatalog.Count == 0 ? "" : $"Asked for, but not in the catalog: {string.Join(", ", reading.NotInCatalog)}";
        return (items, new DeliveryDetails(reading.CustomerName ?? "", isTyped ? phone : "", reading.Address ?? ""), notes);
    }

    /// <summary>ASCII digits, so "९८००" and "98-00" match "9800".</summary>
    private static string Digits(string? text)
    {
        var digits = new StringBuilder();
        foreach (var c in (text ?? "").Where(char.IsDigit))
        {
            digits.Append((int)char.GetNumericValue(c));
        }

        return digits.ToString();
    }
}
