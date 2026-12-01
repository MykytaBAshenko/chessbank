using ChessBank.Shared.Persistence;
using ChessBank.UserManagementService.Models;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.UserManagementService.Data;

public sealed class UsersDbContext : DbContext, IOutboxDbContext
{
    public UsersDbContext(DbContextOptions<UsersDbContext> options) : base(options) { }

    public DbSet<UserEntity> Users => Set<UserEntity>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserEntity>(e =>
        {
            e.ToTable("users");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Username).IsUnique();
            e.HasIndex(x => x.Email).IsUnique();
        });

        modelBuilder.Entity<OutboxMessage>(e =>
        {
            e.ToTable("user_outbox_messages");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ProcessedAtUtc);
        });

        modelBuilder.Entity<ProcessedEvent>(e =>
        {
            e.ToTable("user_processed_events");
            e.HasKey(x => x.EventId);
        });
    }

    public const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS users (
            "Id" uuid PRIMARY KEY,
            "Username" varchar(64) NOT NULL UNIQUE,
            "Email" varchar(256) NOT NULL UNIQUE,
            "Phone" varchar(32) NOT NULL DEFAULT '',
            "FirstName" varchar(100) NOT NULL DEFAULT '',
            "LastName" varchar(100) NOT NULL DEFAULT '',
            "DateOfBirth" varchar(32) NOT NULL DEFAULT '',
            "Address" varchar(256) NOT NULL DEFAULT '',
            "PasswordHash" text NOT NULL,
            "Role" varchar(32) NOT NULL DEFAULT 'User',
            "IsVerified" boolean NOT NULL DEFAULT false,
            "VerificationStatus" varchar(32) NOT NULL DEFAULT 'Unverified',
            "VerificationNotes" varchar(500) NULL,
            "IsActive" boolean NOT NULL DEFAULT true,
            "CreatedAtUtc" timestamptz NOT NULL DEFAULT now(),
            "UpdatedAtUtc" timestamptz NOT NULL DEFAULT now()
        );

        CREATE TABLE IF NOT EXISTS user_outbox_messages (
            "Id" uuid PRIMARY KEY,
            "Topic" text NOT NULL,
            "Key" text NOT NULL,
            "PayloadJson" text NOT NULL,
            "CorrelationId" text NOT NULL,
            "CreatedAtUtc" timestamptz NOT NULL DEFAULT now(),
            "ProcessedAtUtc" timestamptz NULL,
            "Error" text NULL
        );

        CREATE INDEX IF NOT EXISTS ix_user_outbox_processed ON user_outbox_messages ("ProcessedAtUtc");

        CREATE TABLE IF NOT EXISTS user_processed_events (
            "EventId" uuid PRIMARY KEY,
            "ConsumerGroup" text NOT NULL,
            "ProcessedAtUtc" timestamptz NOT NULL DEFAULT now()
        );
        """;
}
