using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Pasal.Domain.Catalog;
using Pasal.Domain.Messaging;
using Pasal.Domain.Sales;

namespace Pasal.Application;

public interface IPasalDb
{
    DbSet<Conversation> Conversations { get; }
    DbSet<Message> Messages { get; }
    DbSet<WebhookEvent> WebhookEvents { get; }
    DbSet<AiSuggestion> Suggestions { get; }
    DbSet<Product> Products { get; }
    DbSet<FaqEntry> FaqEntries { get; }
    DbSet<Attachment> Attachments { get; }
    DbSet<Order> Orders { get; }
    DbSet<PaymentProof> PaymentProofs { get; }
    ChangeTracker ChangeTracker { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
