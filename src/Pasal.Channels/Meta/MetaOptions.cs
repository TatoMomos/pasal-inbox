using Pasal.Domain.Messaging;

namespace Pasal.Channels.Meta;

/// <summary>One Meta app, connected to up to one WhatsApp number, Facebook Page and Instagram account.</summary>
public sealed class MetaOptions
{
    public const string Section = "Meta";

    /// <summary>Signs every webhook.</summary>
    public string? AppSecret { get; set; }

    /// <summary>A text of our own choosing that Meta repeats when the webhook URL is set up.</summary>
    public string? VerifyToken { get; set; }

    public string ApiVersion { get; set; } = "v27.0";
    public Uri GraphBaseUrl { get; set; } = new("https://graph.facebook.com");
    public Uri InstagramBaseUrl { get; set; } = new("https://graph.instagram.com");

    public MetaAccount WhatsApp { get; set; } = new();
    public MetaAccount Messenger { get; set; } = new();
    public MetaAccount Instagram { get; set; } = new();

    public MetaAccount AccountFor(ChannelKind channel) => channel switch
    {
        ChannelKind.WhatsApp => WhatsApp,
        ChannelKind.Messenger => Messenger,
        ChannelKind.Instagram => Instagram,
        _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, "Not a Meta channel."),
    };
}

public sealed class MetaAccount
{
    /// <summary>The WhatsApp phone number ID, Facebook Page ID or Instagram account ID.</summary>
    public string? Id { get; set; }
    public string? AccessToken { get; set; }

    /// <summary>Only when this channel's webhooks are signed with a different secret than the app's.</summary>
    public string? AppSecret { get; set; }
}
