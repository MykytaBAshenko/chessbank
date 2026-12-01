using System.ComponentModel.DataAnnotations;
using ChessBank.ChessRoomService.Engine;
using ChessBank.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.ChessRoomService.Models;

public sealed class ChessGameEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(120)]
    public string RoomName { get; set; } = string.Empty;
    public Guid WhiteUserId { get; set; }
    [MaxLength(64)]
    public string WhiteUsername { get; set; } = string.Empty;
    public Guid? BlackUserId { get; set; }
    [MaxLength(64)]
    public string? BlackUsername { get; set; }
    public Guid? InvitedUserId { get; set; }
    [MaxLength(10)]
    public string Currency { get; set; } = "USD";
    public decimal StakeAmount { get; set; }
    [MaxLength(32)]
    public string Status { get; set; } = "Waiting"; // Waiting | Active | Paused | Completed | Cancelled
    [MaxLength(16)]
    public string CurrentTurn { get; set; } = "White";
    public string Fen { get; set; } = ChessEngine.InitialFen;
    public string MovesJson { get; set; } = "[]";
    public int InitialTimeSeconds { get; set; } = 300;
    public int IncrementSeconds { get; set; } = 0;
    public double WhiteTimeRemainingSeconds { get; set; } = 300;
    public double BlackTimeRemainingSeconds { get; set; } = 300;
    public Guid? PausedByUserId { get; set; }
    public Guid? DrawOfferByUserId { get; set; }
    public Guid? WinnerUserId { get; set; }
    public bool IsDraw { get; set; }
    [MaxLength(64)]
    public string? ResultReason { get; set; }
    public Guid? EscrowTxWhiteId { get; set; }
    public Guid? EscrowTxBlackId { get; set; }
    public DateTimeOffset? LastMoveAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAtUtc { get; set; }
}

public sealed record CreateChessGameRequest(
    string? RoomName,
    string Currency,
    decimal StakeAmount,
    int InitialTimeSeconds = 300,
    int IncrementSeconds = 0,
    Guid? InvitedUserId = null);

public sealed record MakeMoveRequest(string From, string To, string? Promotion = null);

public sealed class ChessDbContext : DbContext, IOutboxDbContext
{
    public ChessDbContext(DbContextOptions<ChessDbContext> options) : base(options) { }

    public DbSet<ChessGameEntity> Games => Set<ChessGameEntity>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ChessGameEntity>(e =>
        {
            e.ToTable("chess_games");
            e.HasKey(x => x.Id);
            e.Property(x => x.StakeAmount).HasPrecision(18, 2);
            e.HasIndex(x => x.Status);
        });

        modelBuilder.Entity<OutboxMessage>(e =>
        {
            e.ToTable("chess_outbox_messages");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ProcessedAtUtc);
        });
    }

    public const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS chess_games (
            "Id" uuid PRIMARY KEY,
            "RoomName" varchar(120) NOT NULL DEFAULT '',
            "WhiteUserId" uuid NOT NULL,
            "WhiteUsername" varchar(64) NOT NULL DEFAULT '',
            "BlackUserId" uuid NULL,
            "BlackUsername" varchar(64) NULL,
            "InvitedUserId" uuid NULL,
            "Currency" varchar(10) NOT NULL DEFAULT 'USD',
            "StakeAmount" numeric(18,2) NOT NULL DEFAULT 0,
            "Status" varchar(32) NOT NULL DEFAULT 'Waiting',
            "CurrentTurn" varchar(16) NOT NULL DEFAULT 'White',
            "Fen" text NOT NULL,
            "MovesJson" text NOT NULL DEFAULT '[]',
            "InitialTimeSeconds" integer NOT NULL DEFAULT 300,
            "IncrementSeconds" integer NOT NULL DEFAULT 0,
            "WhiteTimeRemainingSeconds" double precision NOT NULL DEFAULT 300,
            "BlackTimeRemainingSeconds" double precision NOT NULL DEFAULT 300,
            "PausedByUserId" uuid NULL,
            "DrawOfferByUserId" uuid NULL,
            "WinnerUserId" uuid NULL,
            "IsDraw" boolean NOT NULL DEFAULT false,
            "ResultReason" varchar(64) NULL,
            "EscrowTxWhiteId" uuid NULL,
            "EscrowTxBlackId" uuid NULL,
            "LastMoveAtUtc" timestamptz NULL,
            "CreatedAtUtc" timestamptz NOT NULL DEFAULT now(),
            "CompletedAtUtc" timestamptz NULL
        );

        CREATE INDEX IF NOT EXISTS ix_chess_games_status ON chess_games ("Status");

        CREATE TABLE IF NOT EXISTS chess_outbox_messages (
            "Id" uuid PRIMARY KEY,
            "Topic" text NOT NULL,
            "Key" text NOT NULL,
            "PayloadJson" text NOT NULL,
            "CorrelationId" text NOT NULL,
            "CreatedAtUtc" timestamptz NOT NULL DEFAULT now(),
            "ProcessedAtUtc" timestamptz NULL,
            "Error" text NULL
        );

        CREATE INDEX IF NOT EXISTS ix_chess_outbox_processed ON chess_outbox_messages ("ProcessedAtUtc");
        """;
}
