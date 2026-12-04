using ChessBank.BalanceService.Data;
using ChessBank.BalanceService.Models;
using ChessBank.Shared.Auth;
using ChessBank.Shared.Messaging;
using ChessBank.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.BalanceService.Services;

public sealed class UserRegisteredBalanceConsumer : KafkaConsumerBase<UserRegisteredEvent>
{
    public const string GroupName = "balance-user-registered-group";

    public UserRegisteredBalanceConsumer(
        IServiceScopeFactory scopeFactory,
        IKafkaProducer dlqProducer,
        IConfiguration configuration,
        ILogger<UserRegisteredBalanceConsumer> logger)
        : base(scopeFactory, dlqProducer, configuration, logger) { }

    protected override string Topic => KafkaTopics.UserRegistered;
    protected override string ConsumerGroup => GroupName;

    protected override async Task HandleEventAsync(
        IServiceProvider services,
        KafkaEventEnvelope<UserRegisteredEvent> envelope,
        CancellationToken ct)
    {
        var db = services.GetRequiredService<BalancesDbContext>();
        if (await db.ProcessedEvents.AnyAsync(e => e.EventId == envelope.EventId, ct))
            return;

        var processor = services.GetRequiredService<BalanceProcessor>();
        await processor.EnsureWalletsExistAsync(envelope.Payload.UserId, envelope.Payload.Email, ct);
        await processor.EnsureStarterCardsIfNoneAsync(
            envelope.Payload.UserId,
            $"{envelope.Payload.FirstName} {envelope.Payload.LastName}".Trim(),
            ct);

        db.ProcessedEvents.Add(new ProcessedEvent { EventId = envelope.EventId, ConsumerGroup = GroupName });
        await db.SaveChangesAsync(ct);
    }
}

public sealed class BalanceTransactionConsumer : KafkaConsumerBase<BalanceTransactionRequestedEvent>
{
    public const string GroupName = "balance-transaction-processor-group";

    public BalanceTransactionConsumer(
        IServiceScopeFactory scopeFactory,
        IKafkaProducer dlqProducer,
        IConfiguration configuration,
        ILogger<BalanceTransactionConsumer> logger)
        : base(scopeFactory, dlqProducer, configuration, logger) { }

    protected override string Topic => KafkaTopics.BalanceTransactionRequested;
    protected override string ConsumerGroup => GroupName;

    protected override async Task HandleEventAsync(
        IServiceProvider services,
        KafkaEventEnvelope<BalanceTransactionRequestedEvent> envelope,
        CancellationToken ct)
    {
        var db = services.GetRequiredService<BalancesDbContext>();
        if (await db.ProcessedEvents.AnyAsync(e => e.EventId == envelope.EventId, ct))
            return;

        var processor = services.GetRequiredService<BalanceProcessor>();
        await processor.ProcessTransactionRequestAsync(envelope.Payload, envelope.CorrelationId, ct);

        db.ProcessedEvents.Add(new ProcessedEvent { EventId = envelope.EventId, ConsumerGroup = GroupName });
        await db.SaveChangesAsync(ct);
    }
}

public sealed class ChessGameCompletedConsumer : KafkaConsumerBase<ChessGameCompletedEvent>
{
    public const string GroupName = "balance-chess-settlement-group";

    public ChessGameCompletedConsumer(
        IServiceScopeFactory scopeFactory,
        IKafkaProducer dlqProducer,
        IConfiguration configuration,
        ILogger<ChessGameCompletedConsumer> logger)
        : base(scopeFactory, dlqProducer, configuration, logger) { }

    protected override string Topic => KafkaTopics.ChessGameCompleted;
    protected override string ConsumerGroup => GroupName;

    protected override async Task HandleEventAsync(
        IServiceProvider services,
        KafkaEventEnvelope<ChessGameCompletedEvent> envelope,
        CancellationToken ct)
    {
        var db = services.GetRequiredService<BalancesDbContext>();
        if (await db.ProcessedEvents.AnyAsync(e => e.EventId == envelope.EventId, ct))
            return;

        var processor = services.GetRequiredService<BalanceProcessor>();
        await processor.SettleChessGameAsync(envelope.Payload, envelope.CorrelationId, ct);

        db.ProcessedEvents.Add(new ProcessedEvent { EventId = envelope.EventId, ConsumerGroup = GroupName });
        await db.SaveChangesAsync(ct);
    }
}

public static class BalanceDataSeeder
{
    public static async Task SeedAsync(
        BalancesDbContext balancesDb,
        TransactionsDbContext transactionsDb,
        CheatcodesDbContext cheatcodesDb,
        IConfiguration configuration,
        ILogger logger)
    {
        var seedEnv = (configuration["SEED_ENVIRONMENT"] ?? configuration["ChessBank:SeedEnvironment"] ?? "local").ToLowerInvariant();
        if (seedEnv is not ("local" or "dev"))
        {
            logger.LogInformation("Skipping balance/cheatcode seeding for environment {SeedEnv}", seedEnv);
            return;
        }

        var prefix = seedEnv == "dev" ? "dev" : "local";
        var user1Id = seedEnv == "dev" ? SeedIds.DevUser1Id : SeedIds.LocalUser1Id;
        var user2Id = seedEnv == "dev" ? SeedIds.DevUser2Id : SeedIds.LocalUser2Id;
        var adminId = seedEnv == "dev" ? SeedIds.DevAdminId : SeedIds.LocalAdminId;

        var users = new[]
        {
            (Id: user1Id, Email: $"{prefix}user1@chessbank.local", Initial: 100000m),
            (Id: user2Id, Email: $"{prefix}user2@chessbank.local", Initial: 100000m),
            (Id: adminId, Email: $"{prefix}admin@chessbank.local", Initial: 0m)
        };

        foreach (var u in users)
        {
            foreach (var currency in new[] { "USD", "EUR" })
            {
                if (!await balancesDb.Balances.AnyAsync(b => b.UserId == u.Id && b.Currency == currency))
                {
                    balancesDb.Balances.Add(new BalanceEntity
                    {
                        UserId = u.Id,
                        Currency = currency,
                        Amount = u.Initial,
                        OwnerEmail = u.Email,
                        UpdatedAtUtc = DateTimeOffset.UtcNow
                    });

                    if (u.Initial > 0)
                    {
                        transactionsDb.Transactions.Add(new TransactionEntity
                        {
                            CorrelationId = $"seed-{prefix}-{u.Id:N}-{currency}",
                            FromUserId = u.Id,
                            ToUserId = u.Id,
                            Currency = currency,
                            Amount = u.Initial,
                            Type = "Seed",
                            Status = "Completed",
                            Description = $"Initial {seedEnv} seed deposit ({u.Initial:F0} {currency})"
                        });
                    }
                }
            }
        }

        var cheatcodes = new[]
        {
            ("100USD", "USD", 100m),
            ("1000USD", "USD", 1000m),
            ("10000USD", "USD", 10000m),
            ("100EURO", "EUR", 100m),
            ("1000EURO", "EUR", 1000m),
            ("10000EURO", "EUR", 10000m)
        };

        foreach (var (code, currency, amount) in cheatcodes)
        {
            if (!await cheatcodesDb.Cheatcodes.AnyAsync(c => c.Code == code))
            {
                cheatcodesDb.Cheatcodes.Add(new CheatcodeEntity
                {
                    Code = code,
                    Currency = currency,
                    Amount = amount,
                    IsActive = true
                });
            }
        }

        foreach (var u in new[]
        {
            (Id: user1Id, Name: $"{prefix}user1"),
            (Id: user2Id, Name: $"{prefix}user2")
        })
        {
            if (!await balancesDb.Cards.AnyAsync(c => c.UserId == u.Id))
            {
                balancesDb.Cards.Add(BalanceProcessor.BuildCardEntity(
                    u.Id, "Visa", "USD", "USD Virtual Card", u.Name, "emerald",
                    BalanceProcessor.GenerateCardNumber("Visa")));
                balancesDb.Cards.Add(BalanceProcessor.BuildCardEntity(
                    u.Id, "Mastercard", "EUR", "EUR Virtual Card", u.Name, "sapphire",
                    BalanceProcessor.GenerateCardNumber("Mastercard")));
            }
        }

        await balancesDb.SaveChangesAsync();
        await transactionsDb.SaveChangesAsync();
        await cheatcodesDb.SaveChangesAsync();
        logger.LogInformation("Seeded balances, transactions, and cheatcodes for {SeedEnv}", seedEnv);
    }
}
