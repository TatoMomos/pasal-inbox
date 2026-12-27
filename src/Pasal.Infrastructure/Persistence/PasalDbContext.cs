using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Pasal.Application;
using Pasal.Domain.Messaging;

namespace Pasal.Infrastructure.Persistence;

public sealed class PasalDbContext(DbContextOptions<PasalDbContext> options) : DbContext(options), IPasalDb
{
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<WebhookEvent> WebhookEvents => Set<WebhookEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Conversation>(e =>
        {
            e.Property(c => c.Id).ValueGeneratedNever();
            e.Property(c => c.PlatformChatId).HasMaxLength(Conversation.MaxChatIdLength);
            e.Property(c => c.CustomerName).HasMaxLength(Conversation.MaxCustomerNameLength);
            e.Property(c => c.LastMessagePreview).HasMaxLength(Conversation.MaxPreviewLength);
            e.Property(c => c.Version).IsRowVersion();
            e.HasIndex(c => new { c.Channel, c.PlatformChatId }).IsUnique();
            e.HasIndex(c => c.LastMessageAt);
        });

        modelBuilder.Entity<Message>(e =>
        {
            e.Property(m => m.Id).ValueGeneratedNever();
            e.Property(m => m.Sequence).UseIdentityColumn();
            e.Property(m => m.PlatformMessageId).HasMaxLength(ExternalMessageKey.MaxPlatformIdLength);
            e.Property(m => m.Error).HasMaxLength(Message.MaxErrorLength);
            e.HasOne<Conversation>().WithMany().HasForeignKey(m => m.ConversationId);
            // Each platform message is stored once, however often its webhook is delivered.
            e.HasIndex(m => new { m.Channel, m.PlatformMessageId }).IsUnique();
            e.HasIndex(m => new { m.ConversationId, m.Sequence });
            e.HasIndex(m => new { m.Status, m.NextAttemptAt });
        });

        modelBuilder.Entity<WebhookEvent>(e =>
        {
            e.Property(w => w.EventKey).HasMaxLength(WebhookEvent.MaxEventKeyLength);
            e.Property(w => w.Error).HasMaxLength(200);
            e.HasIndex(w => new { w.Channel, w.EventKey }).IsUnique();
            e.HasIndex(w => new { w.Status, w.NextAttemptAt });
        });
    }
}

/// <summary>Lets `dotnet ef` build the model without starting the API or reaching a database.</summary>
internal sealed class PasalDbContextFactory : IDesignTimeDbContextFactory<PasalDbContext>
{
    public PasalDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PasalDbContext>().UseSqlServer("Server=design-time-only").Options);
}
