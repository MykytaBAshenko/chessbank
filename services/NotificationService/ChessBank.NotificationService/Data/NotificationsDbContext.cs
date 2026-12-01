using ChessBank.NotificationService.Models;
using ChessBank.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.NotificationService.Data;

public sealed class NotificationsDbContext : DbContext
{
    public NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : base(options) { }

    public DbSet<NotificationEntity> Notifications => Set<NotificationEntity>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<NotificationEntity>(e =>
        {
            e.ToTable("notifications");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.CreatedAtUtc });
        });

        modelBuilder.Entity<ProcessedEvent>(e =>
        {
            e.ToTable("notification_processed_events");
            e.HasKey(x => x.EventId);
        });
    }

    public const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS notifications (
            "Id" uuid PRIMARY KEY,
            "UserId" uuid NOT NULL,
            "RecipientEmail" varchar(256) NULL,
            "Category" varchar(64) NOT NULL DEFAULT 'System',
            "Title" varchar(200) NOT NULL,
            "Message" text NOT NULL,
            "IsCritical" boolean NOT NULL DEFAULT false,
            "IsRead" boolean NOT NULL DEFAULT false,
            "EmailSent" boolean NOT NULL DEFAULT false,
            "EmailError" varchar(500) NULL,
            "MetadataJson" text NULL,
            "CreatedAtUtc" timestamptz NOT NULL DEFAULT now()
        );

        CREATE INDEX IF NOT EXISTS ix_notifications_user_created ON notifications ("UserId", "CreatedAtUtc" DESC);

        CREATE TABLE IF NOT EXISTS notification_processed_events (
            "EventId" uuid PRIMARY KEY,
            "ConsumerGroup" text NOT NULL,
            "ProcessedAtUtc" timestamptz NOT NULL DEFAULT now()
        );
        """;
}
