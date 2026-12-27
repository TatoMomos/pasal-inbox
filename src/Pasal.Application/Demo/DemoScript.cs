using Pasal.Application.Ai;
using Pasal.Domain.Messaging;
using Pasal.Domain.Sales;

namespace Pasal.Application.Demo;

/// <summary>A message a made-up customer can send, with the answers saved for it.</summary>
/// <param name="Sources">Names of the products or questions the reply is based on.</param>
/// <param name="Order">What the chat orders once this message is in it.</param>
public sealed record DemoLine(string Text, MessageLabel Label, string Reply, string[] Sources, DemoOrder? Order = null, bool IsReceipt = false);

public sealed record DemoOrder(string Product, string Options, string? Name = null, string? Phone = null, string? Address = null);

public sealed record DemoCustomer(string Name, IReadOnlyList<DemoLine> Lines);

/// <summary>
/// The demo's customers. The saved answers match <see cref="Catalog.DemoCatalog"/>, cost nothing, and
/// keep the demo working when the AI budget is used up or there's no AI at all.
/// </summary>
public static class DemoScript
{
    public const string ReceiptText = "[photo]";
    public const string ReceiptFileId = "receipt";

    private const string Kurta = "Cotton Kurta";
    private const string Jacket = "Denim Jacket";
    private const string Fee = "How much is delivery?";
    private const string Time = "How long does delivery take?";
    private const string Pay = "How can I pay?";
    private const string Exchange = "Can I exchange or return an item?";

    private static readonly DemoOrder SitasOrder = new(Kurta, "L, navy", "Sita Rai", "9800000000", "Baneshwor, Kathmandu");

    /// <summary>A made-up receipt that says so. Visitors can't upload images.</summary>
    public static byte[] Receipt { get; } = LoadReceipt();

    public static PaymentReading ReceiptReading { get; } =
        new(true, Wallet.Esewa, 1600, "0TEST7A1", "2083-09-12 10:42 AM", PaymentOutcome.Completed, LabelConfidence.High);

    public static IReadOnlyList<DemoCustomer> Customers { get; } =
    [
        new("Anita Shrestha",
        [
            new("हिजो आएको ढाका टोपी च्यातिएको रहेछ। भोलि बिहे छ, के गर्ने?",
                Label(MessageCategory.Complaint, CustomerLanguage.Nepali, isUrgent: true),
                "माफ गर्नुहोला! बिग्रिएको सामान हामी साट्छौं वा पैसा फिर्ता गर्छौं। कृपया टोपीको फोटो पठाउनुहोस्, हामी तुरुन्तै हेर्छौं।",
                [Exchange]),
            new("धन्यवाद। साटिदिनुहोस् न।",
                Label(MessageCategory.Complaint, CustomerLanguage.Nepali),
                "हुन्छ, हामी साट्ने व्यवस्था मिलाउँछौं। कृपया तपाईंको ठेगाना र फोन नम्बर पठाउनुहोस्।",
                [Exchange]),
        ]),
        new("Bikash Gurung",
        [
            new("Hi, do you deliver to Pokhara? How long does it take?",
                Label(MessageCategory.DeliveryQuestion, CustomerLanguage.English),
                "Hi! Yes, we deliver to Pokhara. It takes 3 to 5 days and costs Rs 200, or it's free for orders of Rs 5000 or more.",
                [Fee, Time]),
            new("Great. Can I pay cash on delivery?",
                Label(MessageCategory.DeliveryQuestion, CustomerLanguage.English),
                "For Pokhara we need the payment in advance, by eSewa, Khalti or bank transfer. Cash on delivery is only for Kathmandu Valley.",
                [Pay]),
            new("OK, one denim jacket in M please. Bikash Gurung, Lakeside, Pokhara, 9800000000",
                Label(MessageCategory.Order, CustomerLanguage.English),
                "Thank you, Bikash! The Denim Jacket in M is available for Rs 2800, plus Rs 200 for delivery. Please send the payment and share a screenshot here.",
                [Jacket, Fee, Pay],
                new DemoOrder(Jacket, "M", "Bikash Gurung", "9800000000", "Lakeside, Pokhara")),
        ]),
        new("Sita Rai",
        [
            new("Namaste! Cotton kurta ko price kati ho?",
                Label(MessageCategory.PriceQuestion, CustomerLanguage.RomanizedNepali),
                "Namaste! Cotton Kurta Rs 1500 ho. S, M, L ra XL size cha, red, navy ra mustard colour ma. Kun chahinu huncha?",
                [Kurta]),
            new("L size navy colour dinu na. Baneshwor ma delivery kati lagcha?",
                Label(MessageCategory.Order, CustomerLanguage.RomanizedNepali),
                "Huncha! Kathmandu Valley bhitra delivery Rs 100 ho. Order ko lagi full name, address ra phone number pathaunu hola.",
                [Kurta, Fee],
                new DemoOrder(Kurta, "L, navy")),
            new("Sita Rai, Baneshwor Kathmandu, 9800000000. eSewa bata pay garchu.",
                Label(MessageCategory.Order, CustomerLanguage.RomanizedNepali),
                "Dhanyabad Sita ji! Kurta Rs 1500 ra delivery Rs 100 ho. eSewa ma pay garera screenshot pathaunu hola.",
                [Kurta, Fee, Pay],
                SitasOrder),
            new(ReceiptText,
                Label(MessageCategory.Order, CustomerLanguage.RomanizedNepali),
                "Dhanyabad! Screenshot aayo. Hami payment check garera khabar garchau.",
                [],
                SitasOrder, IsReceipt: true),
        ]),
    ];

    private static readonly Dictionary<string, DemoLine> ByText = Customers.SelectMany(c => c.Lines).ToDictionary(l => l.Text);

    public static DemoLine? Find(string text) => ByText.GetValueOrDefault(text);

    private static MessageLabel Label(MessageCategory category, CustomerLanguage language, bool isUrgent = false) =>
        new(category, isUrgent, language, LabelConfidence.High);

    private static byte[] LoadReceipt()
    {
        using var stream = typeof(DemoScript).Assembly.GetManifestResourceStream("demo-receipt.png")!;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
