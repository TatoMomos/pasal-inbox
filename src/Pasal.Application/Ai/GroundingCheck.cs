using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pasal.Application.Ai;

/// <summary>
/// Checks an AI draft against the shop's data without trusting what the AI says about itself.
/// A draft that fails isn't blocked: the agent is told to check it.
/// </summary>
public static partial class GroundingCheck
{
    public static (IReadOnlyList<string> Sources, bool NeedsCheck) Check(
        DraftReply draft, ShopKnowledge shop, IReadOnlyList<ChatLine> conversation)
    {
        var known = shop.Products.Select(p => (Id: ShopKnowledge.IdOf(p), Title: p.Name))
            .Concat(shop.Faq.Select(f => (Id: ShopKnowledge.IdOf(f), Title: f.Question)))
            .ToDictionary(x => x.Id, x => x.Title);
        var ids = draft.SourceIds.Distinct().ToList();

        var knownNumbers = shop.Products
            .SelectMany(p => Numbers($"{p.Name} {p.Details} {p.PriceNpr.ToString("0.##", CultureInfo.InvariantCulture)} {p.Stock}"))
            .Concat(shop.Faq.SelectMany(f => Numbers($"{f.Question} {f.Answer}")))
            .Concat(conversation.SelectMany(line => Numbers(line.Text)))
            .ToHashSet();

        var needsCheck = !draft.FullyAnswered
            || ids.Exists(id => !known.ContainsKey(id))
            || Numbers(draft.Text).Any(n => !knownNumbers.Contains(n));
        return (ids.Where(known.ContainsKey).Select(id => known[id]).ToList(), needsCheck);
    }

    /// <summary>Numbers of 3+ digits (prices, phone numbers), so "1,500", "1500" and "१५००" are the same.</summary>
    private static IEnumerable<string> Numbers(string text)
    {
        foreach (Match match in LongNumber().Matches(text))
        {
            var digits = new StringBuilder();
            foreach (var c in match.Value.Where(char.IsDigit))
            {
                digits.Append((int)char.GetNumericValue(c));
            }

            if (digits.Length >= 3)
            {
                yield return digits.ToString();
            }
        }
    }

    [GeneratedRegex(@"\d[\d,]*\d")]
    private static partial Regex LongNumber();
}
