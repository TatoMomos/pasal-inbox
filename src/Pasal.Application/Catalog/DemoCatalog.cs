using Pasal.Domain.Catalog;

namespace Pasal.Application.Catalog;

/// <summary>A made-up clothes shop, used by the demo and the AI test set.</summary>
public static class DemoCatalog
{
    public static IReadOnlyList<Product> Products() =>
    [
        Product.Create("Cotton Kurta", "Women's kurta. Sizes S, M, L, XL. Colours: red, navy, mustard.", 1500, 24),
        Product.Create("Dhaka Topi", "Handwoven Palpali Dhaka cap. One size.", 650, 40),
        Product.Create("Pashmina Shawl", "Cashmere-silk blend, 200 x 70 cm. Colours: grey, maroon, cream.", 4200, 8),
        Product.Create("Denim Jacket", "Unisex. Sizes M, L, XL. Blue only.", 2800, 5),
        Product.Create("Kids Hoodie", "Fleece. Ages 4 to 10. Colours: yellow, blue.", 1250, 0),
        Product.Create("Haku Patasi Saree", "Black Newari saree with red border, blouse piece included.", 3600, 6),
    ];

    public static IReadOnlyList<FaqEntry> Faq() =>
    [
        FaqEntry.Create("How much is delivery?", "Rs 100 inside Kathmandu Valley, Rs 200 outside the valley. Free for orders of Rs 5000 or more."),
        FaqEntry.Create("How long does delivery take?", "1 to 2 days inside Kathmandu Valley, 3 to 5 days outside the valley."),
        FaqEntry.Create("How can I pay?", "Cash on delivery inside Kathmandu Valley. eSewa, Khalti or bank transfer in advance outside the valley."),
        FaqEntry.Create("Can I exchange or return an item?", "Unused items with tags can be exchanged within 7 days. No cash refunds, except for damaged or wrong items."),
        FaqEntry.Create("Do you have a physical shop?", "No, we sell online only."),
        FaqEntry.Create("What do you need to place an order?", "Item, size, colour, full name, delivery address and phone number."),
    ];
}
