using System.Text.Json;
using Pasal.Domain.Messaging;

namespace Pasal.Channels.Meta;

internal static class MetaErrors
{
    /// <summary>What the agent should know. Meta's own text is kept for errors without a clearer explanation.</summary>
    public static string Describe(ChannelKind channel, JsonElement error) => (error.GetInt("code"), error.GetInt("error_subcode")) switch
    {
        (131047, _) or (10, 2018278 or 2534022 or 2018065) =>
            $"More than 24 hours since the customer's last message, so {channel} refused it. They have to write first.",
        (190, _) => $"The {channel} access token is invalid or has expired.",
        (131030, _) => "This number isn't on the WhatsApp test number's list of allowed recipients.",
        (551, _) or (_, 1545041) => "This person isn't available right now.",
        var (code, _) =>
            (error.Get("error_data")?.GetText("details") ?? error.GetText("message") ?? error.GetText("title") ?? $"{channel} refused the message.")
            + (code is null ? "" : $" (code {code})"),
    };
}

internal static class JsonReading
{
    public static JsonElement? Get(this JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null
            ? value : null;

    public static string? GetText(this JsonElement element, string property) =>
        element.Get(property) is { ValueKind: JsonValueKind.String } value && value.GetString() is { Length: > 0 } text ? text : null;

    public static int? GetInt(this JsonElement element, string property) =>
        element.Get(property) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var number) ? number : null;

    public static bool IsTrue(this JsonElement element, string property) => element.Get(property) is { ValueKind: JsonValueKind.True };

    /// <summary>The items of an array, or nothing when it's missing.</summary>
    public static IEnumerable<JsonElement> Each(this JsonElement element, string property) =>
        element.Get(property) is { ValueKind: JsonValueKind.Array } value ? value.EnumerateArray() : [];
}
