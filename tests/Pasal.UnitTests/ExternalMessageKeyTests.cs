using Pasal.Domain.Messaging;

namespace Pasal.UnitTests;

public sealed class ExternalMessageKeyTests
{
    [Fact]
    public void Same_channel_and_id_are_equal_so_redelivered_webhooks_dedupe()
    {
        var first = ExternalMessageKey.Create(ChannelKind.Telegram, "12345");
        var redelivered = ExternalMessageKey.Create(ChannelKind.Telegram, " 12345 ");

        Assert.Equal(first, redelivered);
    }

    [Fact]
    public void Same_id_on_different_channels_is_not_equal()
    {
        var telegram = ExternalMessageKey.Create(ChannelKind.Telegram, "1");
        var whatsApp = ExternalMessageKey.Create(ChannelKind.WhatsApp, "1");

        Assert.NotEqual(telegram, whatsApp);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_platform_id_is_rejected(string? id) =>
        Assert.Throws<ArgumentException>(() => ExternalMessageKey.Create(ChannelKind.Messenger, id));

    [Fact]
    public void Overlong_platform_id_is_rejected() =>
        Assert.Throws<ArgumentException>(() =>
            ExternalMessageKey.Create(ChannelKind.Instagram, new string('x', ExternalMessageKey.MaxPlatformIdLength + 1)));

    [Fact]
    public void Unknown_channel_is_rejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ExternalMessageKey.Create((ChannelKind)99, "1"));
}
