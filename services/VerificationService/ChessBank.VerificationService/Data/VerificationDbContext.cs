using ChessBank.Shared.Persistence;
using ChessBank.VerificationService.Models;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.VerificationService.Data;

public sealed class VerificationDbContext : DbContext
{
    public VerificationDbContext(DbContextOptions<VerificationDbContext> options) : base(options) { }

    public DbSet<VerificationRequestEntity> VerificationRequests => Set<VerificationRequestEntity>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<VerificationRequestEntity>(e =>
        {
            e.ToTable("verification_requests");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.CreatedAtUtc });
        });

        modelBuilder.Entity<ProcessedEvent>(e =>
        {
            e.ToTable("verification_processed_events");
            e.HasKey(x => x.EventId);
        });
    }

    public const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS verification_requests (
            "Id" uuid PRIMARY KEY,
            "UserId" uuid NOT NULL,
            "UserEmail" varchar(256) NOT NULL DEFAULT '',
            "FirstName" varchar(100) NOT NULL DEFAULT '',
            "LastName" varchar(100) NOT NULL DEFAULT '',
            "DateOfBirth" varchar(32) NOT NULL DEFAULT '',
            "DocumentBlobName" varchar(256) NOT NULL,
            "DocumentContentType" varchar(64) NOT NULL DEFAULT 'image/png',
            "SelfieBlobName" varchar(256) NULL,
            "SelfieContentType" varchar(64) NULL,
            "Status" varchar(32) NOT NULL DEFAULT 'Pending',
            "ConfidenceScore" double precision NOT NULL DEFAULT 0,
            "ResultNotes" varchar(500) NOT NULL DEFAULT '',
            "AnalysisJson" text NULL,
            "ReviewedBy" varchar(100) NULL,
            "CreatedAtUtc" timestamptz NOT NULL DEFAULT now(),
            "UpdatedAtUtc" timestamptz NOT NULL DEFAULT now()
        );

        CREATE INDEX IF NOT EXISTS ix_verification_user_created ON verification_requests ("UserId", "CreatedAtUtc" DESC);

        CREATE TABLE IF NOT EXISTS verification_processed_events (
            "EventId" uuid PRIMARY KEY,
            "ConsumerGroup" text NOT NULL,
            "ProcessedAtUtc" timestamptz NOT NULL DEFAULT now()
        );
        """;
}
