using Microsoft.AspNetCore.SignalR;
using Pasal.Application.Inbox;

namespace Pasal.Api.Inbox;

/// <summary>Server-to-browser only. Clients get the id of what changed and fetch it over HTTP.</summary>
internal sealed class InboxHub : Hub;

internal sealed class SignalRInboxNotifier(IHubContext<InboxHub> hub) : IInboxNotifier
{
    public Task ConversationChangedAsync(Guid conversationId, CancellationToken cancellationToken) =>
        hub.Clients.All.SendAsync("conversationChanged", conversationId, cancellationToken);
}
