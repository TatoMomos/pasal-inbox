using System.Text;

namespace Pasal.Domain.Messaging;

/// <summary>How long a reply may be on each platform.</summary>
public static class ReplyLimit
{
    public const int MessengerCharacters = 2000;

    /// <summary>Instagram counts UTF-8 bytes, and a Devanagari letter takes three.</summary>
    public const int InstagramBytes = 1000;

    public static bool Allows(ChannelKind channel, string text) => channel switch
    {
        ChannelKind.Messenger => text.Length <= MessengerCharacters,
        ChannelKind.Instagram => Encoding.UTF8.GetByteCount(text) <= InstagramBytes,
        _ => text.Length <= Message.MaxOutboundLength,
    };
}
