using Microsoft.EntityFrameworkCore;

namespace SupportAssistant.Api.Data;

public sealed class SupportDbContext(DbContextOptions<SupportDbContext> options) : DbContext(options)
{
    public DbSet<Conversation> Conversations => Set<Conversation>();

    public DbSet<Message> Messages => Set<Message>();

    public DbSet<KnowledgeArticle> KnowledgeArticles => Set<KnowledgeArticle>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Conversation>(entity =>
        {
            entity.HasKey(c => c.Id);
            entity.Property(c => c.CustomerName).HasMaxLength(200);
            entity.Property(c => c.CustomerEmail).HasMaxLength(320);
            entity.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(c => c.LatestSentiment).HasConversion<string>().HasMaxLength(20);
            entity.Property(c => c.Priority).HasConversion<string>().HasMaxLength(20);
            entity.Property(c => c.Category).HasMaxLength(60);
            entity.Property(c => c.AssignedAgent).HasMaxLength(200);
            entity.HasMany(c => c.Messages).WithOne().HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(c => c.Status);
            entity.HasIndex(c => c.UpdatedAt);
        });

        modelBuilder.Entity<Message>(entity =>
        {
            entity.HasKey(m => m.Id);
            entity.Property(m => m.Sender).HasConversion<string>().HasMaxLength(20);
            entity.Property(m => m.Sentiment).HasConversion<string>().HasMaxLength(20);
            entity.Property(m => m.SenderName).HasMaxLength(200);
            entity.Property(m => m.Category).HasMaxLength(60);
            entity.Property(m => m.Text).HasMaxLength(4000);
            entity.HasIndex(m => new { m.ConversationId, m.SentAt });
        });

        modelBuilder.Entity<KnowledgeArticle>(entity =>
        {
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Title).HasMaxLength(200);
            entity.Property(a => a.Category).HasMaxLength(60);
            entity.HasData(SeedData.KnowledgeArticles);
        });
    }
}
