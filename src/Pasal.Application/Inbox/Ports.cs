namespace Pasal.Application.Inbox;

/// <summary>Tells open inboxes that a conversation changed.</summary>
public interface IInboxNotifier
{
    Task ConversationChangedAsync(Guid conversationId, CancellationToken cancellationToken);
}

/// <summary>Wakes the background workers early. They also poll, so a lost signal only adds delay.</summary>
public interface IWorkSignal
{
    void InboundReady();
    void OutboundReady();
    void SortingReady();
    void DownloadsReady();
    void ReadingReady();
}
