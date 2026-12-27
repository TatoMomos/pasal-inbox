using Pasal.Domain.Messaging;

namespace Pasal.UnitTests;

public sealed class ConversationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

    private readonly Conversation _conversation = Conversation.Start(ChannelKind.Telegram, "1", "Sita");

    [Fact]
    public void Receiving_counts_as_unread_and_replying_clears_it()
    {
        Receive("1:1", "hello");
        Receive("1:2", "price?");
        Assert.Equal(2, _conversation.UnreadCount);

        _conversation.Reply(Guid.NewGuid(), "  Rs 1500  ", Now);

        Assert.Equal(0, _conversation.UnreadCount);
        Assert.Equal("Rs 1500", _conversation.LastMessagePreview);
    }

    [Fact]
    public void Preview_never_splits_an_emoji()
    {
        Receive("1:1", new string('a', Conversation.MaxPreviewLength - 1) + "😊");

        Assert.Equal(new string('a', Conversation.MaxPreviewLength - 1), _conversation.LastMessagePreview);
    }

    [Fact]
    public void Message_from_another_channel_is_rejected() =>
        Assert.Throws<ArgumentException>(() =>
            _conversation.Receive(ExternalMessageKey.Create(ChannelKind.WhatsApp, "1"), "Sita", "hi", Now));

    [Fact]
    public void Retryable_failure_is_queued_again_with_a_delay_until_attempts_run_out()
    {
        var message = _conversation.Reply(Guid.NewGuid(), "hi", Now);

        for (var attempt = 1; attempt < Message.MaxAttempts; attempt++)
        {
            message.BeginSending(Now);
            message.MarkSendFailed("busy", canRetry: true, Now);
            Assert.Equal(MessageStatus.Queued, message.Status);
            Assert.True(message.NextAttemptAt > Now);
        }

        message.BeginSending(Now);
        message.MarkSendFailed("busy", canRetry: true, Now);
        Assert.Equal(MessageStatus.Failed, message.Status);
    }

    [Fact]
    public void A_message_being_sent_cannot_be_sent_again()
    {
        var message = _conversation.Reply(Guid.NewGuid(), "hi", Now);
        message.BeginSending(Now);

        Assert.Throws<InvalidOperationException>(() => message.BeginSending(Now));
    }

    private void Receive(string id, string text) =>
        _conversation.Receive(ExternalMessageKey.Create(ChannelKind.Telegram, id), "Sita", text, Now);
}
