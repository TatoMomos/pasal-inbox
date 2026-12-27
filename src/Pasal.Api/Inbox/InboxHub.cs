using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Pasal.Api.Demo;
using Pasal.Application;
using Pasal.Application.Demo;
using Pasal.Application.Inbox;

namespace Pasal.Api.Inbox;

/// <summary>Server-to-browser only. Clients get the id of what changed and fetch it over HTTP.</summary>
internal sealed class InboxHub : Hub
{
    public const string Agents = "agents";

    public static string GroupOf(Guid visitorId) => $"visitor-{visitorId:N}";

    public override Task OnConnectedAsync() => Groups.AddToGroupAsync(
        Context.ConnectionId, CurrentVisitor.IdOf(Context.User) is { } visitor ? GroupOf(visitor) : Agents, Context.ConnectionAborted);
}

internal sealed class SignalRInboxNotifier(IHubContext<InboxHub> hub, IServiceScopeFactory scopes, DemoSettings demo) : IInboxNotifier
{
    public async Task ConversationChangedAsync(Guid conversationId, CancellationToken cancellationToken)
    {
        var groups = new List<string> { InboxHub.Agents };
        if (demo.Enabled && await FindVisitorAsync(conversationId, cancellationToken) is { } visitor)
        {
            groups.Add(InboxHub.GroupOf(visitor));
        }

        await hub.Clients.Groups(groups).SendAsync("conversationChanged", conversationId, cancellationToken);
    }

    private async Task<Guid?> FindVisitorAsync(Guid conversationId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPasalDb>().Conversations
            .Where(c => c.Id == conversationId)
            .Select(c => c.VisitorId)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
