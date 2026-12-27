using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Pasal.Application;
using Pasal.Application.Demo;
using Pasal.Domain.Catalog;
using Pasal.Domain.Messaging;
using Pasal.Domain.Sales;
using Pasal.Infrastructure.Accounts;

namespace Pasal.Infrastructure.Persistence;

public sealed class PasalDbContext(DbContextOptions<PasalDbContext> options, ICurrentVisitor visitor)
    : IdentityUserContext<Agent, Guid>(options), IPasalDb, IDataProtectionKeyContext
{
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<WebhookEvent> WebhookEvents => Set<WebhookEvent>();
    public DbSet<AiSuggestion> Suggestions => Set<AiSuggestion>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<FaqEntry> FaqEntries => Set<FaqEntry>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<PaymentProof> PaymentProofs => Set<PaymentProof>();

    /// <summary>Signs the login cookies. Kept here so that a new container doesn't sign everyone out.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<AiUsage> AiUsage => Set<AiUsage>();

    /// <summary>Read by the filters below on every query, so it must stay a member of the context.</summary>
    private Guid? VisitorId => visitor.Id;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<Agent>().ToTable("Agents");
        builder.Entity<AiUsage>(e =>
        {
            e.ToTable("AiUsage");
            e.HasKey(u => u.Day);
        });

        // A demo visitor only ever sees their own conversations, whatever the query. Agents and workers see everything.
        builder.Entity<Conversation>().HasQueryFilter(c => VisitorId == null || c.VisitorId == VisitorId);
        builder.Entity<Message>().HasQueryFilter(
            m => VisitorId == null || Conversations.Any(c => c.Id == m.ConversationId && c.VisitorId == VisitorId));
        builder.Entity<AiSuggestion>().HasQueryFilter(
            s => VisitorId == null || Conversations.Any(c => c.Id == s.ConversationId && c.VisitorId == VisitorId));
        builder.Entity<Attachment>().HasQueryFilter(
            a => VisitorId == null || Conversations.Any(c => c.Id == a.ConversationId && c.VisitorId == VisitorId));
        builder.Entity<Order>().HasQueryFilter(
            o => VisitorId == null || Conversations.Any(c => c.Id == o.ConversationId && c.VisitorId == VisitorId));
        builder.Entity<PaymentProof>().HasQueryFilter(
            p => VisitorId == null || Conversations.Any(c => c.Id == p.ConversationId && c.VisitorId == VisitorId));

        builder.Entity<Conversation>(e =>
        {
            e.Property(c => c.Id).ValueGeneratedNever();
            e.Property(c => c.PlatformChatId).HasMaxLength(Conversation.MaxChatIdLength);
            e.Property(c => c.CustomerName).HasMaxLength(Conversation.MaxCustomerNameLength);
            e.Property(c => c.LastMessagePreview).HasMaxLength(Conversation.MaxPreviewLength);
            e.Property(c => c.Version).IsRowVersion();
            e.HasIndex(c => new { c.Channel, c.PlatformChatId }).IsUnique();
            e.HasIndex(c => c.LastMessageAt);
            e.HasIndex(c => new { c.VisitorId, c.LastMessageAt });
        });

        builder.Entity<Message>(e =>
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
            e.HasIndex(m => new { m.SortState, m.NextSortAt });
        });

        builder.Entity<WebhookEvent>(e =>
        {
            e.Property(w => w.EventKey).HasMaxLength(WebhookEvent.MaxEventKeyLength);
            e.Property(w => w.Error).HasMaxLength(200);
            e.HasIndex(w => new { w.Channel, w.EventKey }).IsUnique();
            e.HasIndex(w => new { w.Status, w.NextAttemptAt });
        });

        builder.Entity<AiSuggestion>(e =>
        {
            e.Property(s => s.Id).ValueGeneratedNever();
            e.PrimitiveCollection(s => s.Sources);
            e.HasOne<Conversation>().WithMany().HasForeignKey(s => s.ConversationId);
            e.HasIndex(s => s.AnswersMessageId);
        });

        builder.Entity<Product>(e =>
        {
            e.Property(p => p.Name).HasMaxLength(200);
            e.Property(p => p.Details).HasMaxLength(2000);
            e.Property(p => p.PriceNpr).HasPrecision(12, 2);
            e.Property(p => p.Version).IsRowVersion();
        });

        builder.Entity<FaqEntry>(e =>
        {
            e.Property(f => f.Question).HasMaxLength(500);
            e.Property(f => f.Answer).HasMaxLength(2000);
            e.Property(f => f.Version).IsRowVersion();
        });

        builder.Entity<Attachment>(e =>
        {
            e.Property(a => a.Id).ValueGeneratedNever();
            e.Property(a => a.PlatformFileId).HasMaxLength(Attachment.MaxFileIdLength);
            e.Property(a => a.ContentType).HasMaxLength(50);
            e.HasOne<Message>().WithOne().HasForeignKey<Attachment>(a => a.MessageId);
            e.HasIndex(a => a.ConversationId);
            e.HasIndex(a => new { a.State, a.NextDownloadAt });
            e.HasIndex(a => new { a.ReadState, a.NextReadAt });
        });

        builder.Entity<Order>(e =>
        {
            e.Property(o => o.Id).ValueGeneratedNever();
            e.Property(o => o.CustomerName).HasMaxLength(Order.MaxTextLength);
            e.Property(o => o.Phone).HasMaxLength(Order.MaxTextLength);
            e.Property(o => o.Address).HasMaxLength(Order.MaxTextLength);
            e.Property(o => o.Notes).HasMaxLength(Order.MaxTextLength);
            e.Property(o => o.DeliveryFee).HasPrecision(12, 2);
            e.Property(o => o.Version).IsRowVersion();
            e.Ignore(o => o.Total);
            e.Ignore(o => o.Missing);
            e.HasOne<Conversation>().WithMany().HasForeignKey(o => o.ConversationId);
            e.HasMany(o => o.Lines).WithOne().HasForeignKey("OrderId").IsRequired();
            // One open draft per conversation, even if two agents start one at once.
            e.HasIndex(o => o.ConversationId, "IX_Orders_OpenDraft").IsUnique().HasFilter("[Status] = 0");
            e.HasIndex(o => new { o.ConversationId, o.CreatedAt });
        });

        builder.Entity<OrderLine>(e =>
        {
            e.ToTable("OrderLines");
            e.Property(l => l.ProductName).HasMaxLength(200);
            e.Property(l => l.Options).HasMaxLength(Order.MaxTextLength);
            e.Property(l => l.UnitPrice).HasPrecision(12, 2);
        });

        builder.Entity<PaymentProof>(e =>
        {
            e.Property(p => p.Id).ValueGeneratedNever();
            e.Property(p => p.AmountNpr).HasPrecision(12, 2);
            e.Property(p => p.TransactionId).HasMaxLength(PaymentProof.MaxTransactionIdLength);
            e.Property(p => p.PaidAt).HasMaxLength(PaymentProof.MaxTransactionIdLength);
            e.Property(p => p.Version).IsRowVersion();
            e.HasOne<Attachment>().WithOne().HasForeignKey<PaymentProof>(p => p.AttachmentId);
            e.HasIndex(p => new { p.ConversationId, p.CreatedAt });
            e.HasIndex(p => p.TransactionId);
        });
    }
}

/// <summary>Lets `dotnet ef` build the model without starting the API or reaching a database.</summary>
internal sealed class PasalDbContextFactory : IDesignTimeDbContextFactory<PasalDbContext>
{
    public PasalDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PasalDbContext>().UseSqlServer("Server=design-time-only").Options, new Nobody());

    private sealed class Nobody : ICurrentVisitor
    {
        public Guid? Id => null;
        public string? Address => null;
    }
}
