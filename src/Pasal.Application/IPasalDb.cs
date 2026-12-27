using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Pasal.Domain.Catalog;
using Pasal.Domain.Messaging;

namespace Pasal.Application;

public interface IPasalDb
{
    DbSet<Conversation> Conversations { get; }
    DbSet<Message> Messages { get; }
    DbSet<WebhookEvent> WebhookEvents { get; }
    DbSet<AiSuggestion> Suggestions { get; }
    DbSet<Product> Products { get; }
    DbSet<FaqEntry> FaqEntries { get; }
    ChangeTracker ChangeTracker { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
