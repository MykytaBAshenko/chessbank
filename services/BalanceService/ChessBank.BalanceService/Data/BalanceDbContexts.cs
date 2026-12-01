using ChessBank.BalanceService.Models;
using ChessBank.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.BalanceService.Data;

public sealed class BalancesDbContext : DbContext, IOutboxDbContext
{
    public BalancesDbContext(DbContextOptions<BalancesDbContext> options) : base(options) { }

    public DbSet<BalanceEntity> Balances => Set<BalanceEntity>();
    public DbSet<MoneyRequestEntity> MoneyRequests => Set<MoneyRequestEntity>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BalanceEntity>(e =>
        {
            e.ToTable("balances");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.Currency }).IsUnique();
            e.Property(x => x.Amount).HasPrecision(18, 2);
        });

        modelBuilder.Entity<MoneyRequestEntity>(e =>
        {
            e.ToTable("money_requests");
            e.HasKey(x => x.Id);
            e.Property(x => x.Amount).HasPrecision(18, 2);
        });

        modelBuilder.Entity<OutboxMessage>(e =>
        {
            e.ToTable("balance_outbox_messages");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ProcessedAtUtc);
        });

        modelBuilder.Entity<ProcessedEvent>(e =>
        {
            e.ToTable("balance_processed_events");
            e.HasKey(x => x.EventId);
        });
    }

    public const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS balances (
            "Id" uuid PRIMARY KEY,
            "UserId" uuid NOT NULL,
            "Currency" varchar(10) NOT NULL,
            "Amount" numeric(18,2) NOT NULL DEFAULT 0 CHECK ("Amount" >= 0),
            "OwnerEmail" varchar(256) NULL,
            "UpdatedAtUtc" timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT uq_balances_user_currency UNIQUE ("UserId", "Currency")
        );

        CREATE TABLE IF NOT EXISTS money_requests (
            "Id" uuid PRIMARY KEY,
            "RequesterUserId" uuid NOT NULL,
            "PayerUserId" uuid NOT NULL,
            "Currency" varchar(10) NOT NULL,
            "Amount" numeric(18,2) NOT NULL CHECK ("Amount" > 0),
            "Note" varchar(250) NOT NULL DEFAULT '',
            "Status" varchar(32) NOT NULL DEFAULT 'Pending',
            "CreatedAtUtc" timestamptz NOT NULL DEFAULT now(),
            "UpdatedAtUtc" timestamptz NOT NULL DEFAULT now()
        );

        CREATE TABLE IF NOT EXISTS balance_outbox_messages (
            "Id" uuid PRIMARY KEY,
            "Topic" text NOT NULL,
            "Key" text NOT NULL,
            "PayloadJson" text NOT NULL,
            "CorrelationId" text NOT NULL,
            "CreatedAtUtc" timestamptz NOT NULL DEFAULT now(),
            "ProcessedAtUtc" timestamptz NULL,
            "Error" text NULL
        );

        CREATE INDEX IF NOT EXISTS ix_balance_outbox_processed ON balance_outbox_messages ("ProcessedAtUtc");

        CREATE TABLE IF NOT EXISTS balance_processed_events (
            "EventId" uuid PRIMARY KEY,
            "ConsumerGroup" text NOT NULL,
            "ProcessedAtUtc" timestamptz NOT NULL DEFAULT now()
        );
        """;
}

public sealed class TransactionsDbContext : DbContext
{
    public TransactionsDbContext(DbContextOptions<TransactionsDbContext> options) : base(options) { }

    public DbSet<TransactionEntity> Transactions => Set<TransactionEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TransactionEntity>(e =>
        {
            e.ToTable("transactions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.HasIndex(x => x.CreatedAtUtc);
        });
    }

    public const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS transactions (
            "Id" uuid PRIMARY KEY,
            "RequestId" uuid NULL,
            "CorrelationId" varchar(64) NOT NULL DEFAULT '',
            "FromUserId" uuid NOT NULL,
            "ToUserId" uuid NULL,
            "Currency" varchar(10) NOT NULL,
            "Amount" numeric(18,2) NOT NULL,
            "Type" varchar(32) NOT NULL,
            "Status" varchar(32) NOT NULL,
            "Description" varchar(300) NOT NULL DEFAULT '',
            "CreatedAtUtc" timestamptz NOT NULL DEFAULT now()
        );

        CREATE INDEX IF NOT EXISTS ix_transactions_created ON transactions ("CreatedAtUtc" DESC);
        CREATE INDEX IF NOT EXISTS ix_transactions_from ON transactions ("FromUserId");
        CREATE INDEX IF NOT EXISTS ix_transactions_to ON transactions ("ToUserId");
        """;
}

public sealed class CheatcodesDbContext : DbContext
{
    public CheatcodesDbContext(DbContextOptions<CheatcodesDbContext> options) : base(options) { }

    public DbSet<CheatcodeEntity> Cheatcodes => Set<CheatcodeEntity>();
    public DbSet<CheatcodeRedemptionEntity> Redemptions => Set<CheatcodeRedemptionEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CheatcodeEntity>(e =>
        {
            e.ToTable("cheatcodes");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Amount).HasPrecision(18, 2);
        });

        modelBuilder.Entity<CheatcodeRedemptionEntity>(e =>
        {
            e.ToTable("cheatcode_redemptions");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.CheatcodeId, x.UserId }).IsUnique();
        });
    }

    public const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS cheatcodes (
            "Id" uuid PRIMARY KEY,
            "Code" varchar(64) NOT NULL UNIQUE,
            "Currency" varchar(10) NOT NULL,
            "Amount" numeric(18,2) NOT NULL CHECK ("Amount" > 0),
            "IsActive" boolean NOT NULL DEFAULT true,
            "CreatedAtUtc" timestamptz NOT NULL DEFAULT now()
        );

        CREATE TABLE IF NOT EXISTS cheatcode_redemptions (
            "Id" uuid PRIMARY KEY,
            "CheatcodeId" uuid NOT NULL,
            "UserId" uuid NOT NULL,
            "Code" varchar(64) NOT NULL,
            "RedeemedAtUtc" timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT uq_cheatcode_user UNIQUE ("CheatcodeId", "UserId")
        );
        """;
}
