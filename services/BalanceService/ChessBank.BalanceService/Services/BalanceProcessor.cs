using System.Text.Json;
using ChessBank.BalanceService.Data;
using ChessBank.BalanceService.Models;
using ChessBank.Shared.Auth;
using ChessBank.Shared.Messaging;
using ChessBank.Shared.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.BalanceService.Services;

[Authorize]
public sealed class BalanceHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (Context.User?.Identity?.IsAuthenticated == true)
        {
            var userId = Context.User.GetUserId();
            await Groups.AddToGroupAsync(Context.ConnectionId, $"user-{userId}");
        }
        await base.OnConnectedAsync();
    }
}

public interface IBalanceNotifier
{
    Task NotifyBalanceUpdatedAsync(BalanceUpdatedEvent evt, CancellationToken ct = default);
}

public sealed class SignalRBalanceNotifier : IBalanceNotifier
{
    private readonly IHubContext<BalanceHub> _hub;
    public SignalRBalanceNotifier(IHubContext<BalanceHub> hub) => _hub = hub;

    public Task NotifyBalanceUpdatedAsync(BalanceUpdatedEvent evt, CancellationToken ct = default)
        => _hub.Clients.Group($"user-{evt.UserId}").SendAsync("BalanceUpdated", evt, ct);
}

public sealed class BalanceProcessor
{
    private readonly BalancesDbContext _balancesDb;
    private readonly TransactionsDbContext _transactionsDb;
    private readonly CheatcodesDbContext _cheatcodesDb;
    private readonly IBalanceNotifier _notifier;
    private readonly ILogger<BalanceProcessor> _logger;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public BalanceProcessor(
        BalancesDbContext balancesDb,
        TransactionsDbContext transactionsDb,
        CheatcodesDbContext cheatcodesDb,
        IBalanceNotifier notifier,
        ILogger<BalanceProcessor> logger)
    {
        _balancesDb = balancesDb;
        _transactionsDb = transactionsDb;
        _cheatcodesDb = cheatcodesDb;
        _notifier = notifier;
        _logger = logger;
    }

    public static string NormalizeCurrency(string currency)
    {
        var c = (currency ?? string.Empty).Trim().ToUpperInvariant();
        if (c == "EURO") c = "EUR";
        if (c is not ("USD" or "EUR"))
            throw new ArgumentException("Currency must be USD or EUR.");
        return c;
    }

    public async Task EnsureWalletsExistAsync(Guid userId, string? ownerEmail, CancellationToken ct = default)
    {
        foreach (var currency in new[] { "USD", "EUR" })
        {
            var wallet = await _balancesDb.Balances
                .FirstOrDefaultAsync(b => b.UserId == userId && b.Currency == currency, ct);
            if (wallet is null)
            {
                _balancesDb.Balances.Add(new BalanceEntity
                {
                    UserId = userId,
                    Currency = currency,
                    Amount = 0m,
                    OwnerEmail = ownerEmail,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });
            }
            else if (!string.IsNullOrWhiteSpace(ownerEmail) && string.IsNullOrWhiteSpace(wallet.OwnerEmail))
            {
                wallet.OwnerEmail = ownerEmail;
            }
        }
        await _balancesDb.SaveChangesAsync(ct);
    }

    public async Task<TransactionEntity> ProcessTransactionRequestAsync(
        BalanceTransactionRequestedEvent req,
        string correlationId,
        CancellationToken ct = default)
    {
        var currency = NormalizeCurrency(req.Currency);

        await EnsureWalletsExistAsync(req.FromUserId, null, ct);
        if (req.ToUserId.HasValue)
        {
            await EnsureWalletsExistAsync(req.ToUserId.Value, null, ct);
        }

        if (req.TransactionType == "Transfer")
        {
            return await ExecuteTransferAsync(req, currency, correlationId, ct);
        }
        if (req.TransactionType == "Cheatcode")
        {
            return await ExecuteCheatcodeAsync(req, currency, correlationId, ct);
        }
        if (req.TransactionType == "AdminAdjust")
        {
            return await ExecuteAdminAdjustAsync(req, currency, correlationId, ct);
        }

        throw new InvalidOperationException($"Unsupported transaction type: {req.TransactionType}");
    }

    private async Task<TransactionEntity> ExecuteTransferAsync(
        BalanceTransactionRequestedEvent req,
        string currency,
        string correlationId,
        CancellationToken ct)
    {
        if (!req.ToUserId.HasValue || req.ToUserId.Value == req.FromUserId)
            throw new ArgumentException("Transfer requires a distinct recipient.");
        if (req.Amount <= 0)
            throw new ArgumentException("Transfer amount must be positive.");

        await using var dbTx = _balancesDb.Database.IsRelational()
            ? await _balancesDb.Database.BeginTransactionAsync(ct)
            : null;

        var fromWallet = await LoadWalletForUpdateAsync(req.FromUserId, currency, ct);
        var toWallet = await LoadWalletForUpdateAsync(req.ToUserId.Value, currency, ct);

        if (fromWallet.Amount < req.Amount)
        {
            var rejected = new TransactionEntity
            {
                RequestId = req.RequestId,
                CorrelationId = correlationId,
                FromUserId = req.FromUserId,
                ToUserId = req.ToUserId,
                Currency = currency,
                Amount = req.Amount,
                Type = "Transfer",
                Status = "Rejected",
                Description = $"Insufficient {currency} funds: {req.Description}"
            };
            _transactionsDb.Transactions.Add(rejected);
            EnqueueNotification(req.FromUserId, fromWallet.OwnerEmail, "Balance",
                "Transfer Rejected", $"Your transfer of {req.Amount:F2} {currency} failed due to insufficient balance.",
                isCritical: true, correlationId);

            await _transactionsDb.SaveChangesAsync(ct);
            await _balancesDb.SaveChangesAsync(ct);
            if (dbTx is not null) await dbTx.CommitAsync(ct);
            return rejected;
        }

        fromWallet.Amount -= req.Amount;
        fromWallet.UpdatedAtUtc = DateTimeOffset.UtcNow;
        toWallet.Amount += req.Amount;
        toWallet.UpdatedAtUtc = DateTimeOffset.UtcNow;

        var tx = new TransactionEntity
        {
            RequestId = req.RequestId,
            CorrelationId = correlationId,
            FromUserId = req.FromUserId,
            ToUserId = req.ToUserId,
            Currency = currency,
            Amount = req.Amount,
            Type = "Transfer",
            Status = "Completed",
            Description = string.IsNullOrWhiteSpace(req.Description) ? "Peer transfer" : req.Description
        };
        _transactionsDb.Transactions.Add(tx);

        var senderEvt = new BalanceUpdatedEvent(req.FromUserId, currency, fromWallet.Amount, tx.Id, "Transfer", -req.Amount);
        var receiverEvt = new BalanceUpdatedEvent(req.ToUserId.Value, currency, toWallet.Amount, tx.Id, "Transfer", req.Amount);

        EnqueueBalanceUpdated(senderEvt, correlationId);
        EnqueueBalanceUpdated(receiverEvt, correlationId);
        EnqueueNotification(req.FromUserId, fromWallet.OwnerEmail, "Balance",
            "Transfer Sent", $"Sent {req.Amount:F2} {currency}. New balance: {fromWallet.Amount:F2} {currency}.",
            isCritical: true, correlationId);
        EnqueueNotification(req.ToUserId.Value, toWallet.OwnerEmail, "Balance",
            "Transfer Received", $"Received {req.Amount:F2} {currency}. New balance: {toWallet.Amount:F2} {currency}.",
            isCritical: true, correlationId);

        await _transactionsDb.SaveChangesAsync(ct);
        await _balancesDb.SaveChangesAsync(ct);
        if (dbTx is not null) await dbTx.CommitAsync(ct);

        await _notifier.NotifyBalanceUpdatedAsync(senderEvt, ct);
        await _notifier.NotifyBalanceUpdatedAsync(receiverEvt, ct);
        return tx;
    }

    private async Task<TransactionEntity> ExecuteCheatcodeAsync(
        BalanceTransactionRequestedEvent req,
        string currency,
        string correlationId,
        CancellationToken ct)
    {
        var codeText = (req.Cheatcode ?? string.Empty).Trim().ToUpperInvariant();
        var cheatcode = await _cheatcodesDb.Cheatcodes.FirstOrDefaultAsync(c => c.Code.ToUpper() == codeText && c.IsActive, ct);

        if (cheatcode is null)
        {
            var rejected = new TransactionEntity
            {
                RequestId = req.RequestId,
                CorrelationId = correlationId,
                FromUserId = req.FromUserId,
                ToUserId = req.FromUserId,
                Currency = currency,
                Amount = 0m,
                Type = "Cheatcode",
                Status = "Rejected",
                Description = $"Invalid or inactive cheatcode: {codeText}"
            };
            _transactionsDb.Transactions.Add(rejected);
            await _transactionsDb.SaveChangesAsync(ct);
            return rejected;
        }

        var alreadyRedeemed = await _cheatcodesDb.Redemptions.AnyAsync(
            r => r.CheatcodeId == cheatcode.Id && r.UserId == req.FromUserId, ct);
        if (alreadyRedeemed)
        {
            var rejected = new TransactionEntity
            {
                RequestId = req.RequestId,
                CorrelationId = correlationId,
                FromUserId = req.FromUserId,
                ToUserId = req.FromUserId,
                Currency = cheatcode.Currency,
                Amount = cheatcode.Amount,
                Type = "Cheatcode",
                Status = "Rejected",
                Description = $"Cheatcode {cheatcode.Code} already redeemed"
            };
            _transactionsDb.Transactions.Add(rejected);
            await _transactionsDb.SaveChangesAsync(ct);
            return rejected;
        }

        await EnsureWalletsExistAsync(req.FromUserId, null, ct);

        await using var dbTx = _balancesDb.Database.IsRelational()
            ? await _balancesDb.Database.BeginTransactionAsync(ct)
            : null;

        var wallet = await LoadWalletForUpdateAsync(req.FromUserId, cheatcode.Currency, ct);
        wallet.Amount += cheatcode.Amount;
        wallet.UpdatedAtUtc = DateTimeOffset.UtcNow;

        _cheatcodesDb.Redemptions.Add(new CheatcodeRedemptionEntity
        {
            CheatcodeId = cheatcode.Id,
            UserId = req.FromUserId,
            Code = cheatcode.Code,
            RedeemedAtUtc = DateTimeOffset.UtcNow
        });

        var tx = new TransactionEntity
        {
            RequestId = req.RequestId,
            CorrelationId = correlationId,
            FromUserId = req.FromUserId,
            ToUserId = req.FromUserId,
            Currency = cheatcode.Currency,
            Amount = cheatcode.Amount,
            Type = "Cheatcode",
            Status = "Completed",
            Description = $"Redeemed cheatcode {cheatcode.Code}"
        };
        _transactionsDb.Transactions.Add(tx);

        var evt = new BalanceUpdatedEvent(req.FromUserId, cheatcode.Currency, wallet.Amount, tx.Id, "Cheatcode", cheatcode.Amount);
        EnqueueBalanceUpdated(evt, correlationId);
        EnqueueNotification(req.FromUserId, wallet.OwnerEmail, "Balance",
            "Cheatcode Redeemed", $"Added {cheatcode.Amount:F2} {cheatcode.Currency} via code {cheatcode.Code}.",
            isCritical: false, correlationId);

        await _cheatcodesDb.SaveChangesAsync(ct);
        await _transactionsDb.SaveChangesAsync(ct);
        await _balancesDb.SaveChangesAsync(ct);
        if (dbTx is not null) await dbTx.CommitAsync(ct);

        await _notifier.NotifyBalanceUpdatedAsync(evt, ct);
        return tx;
    }

    private async Task<TransactionEntity> ExecuteAdminAdjustAsync(
        BalanceTransactionRequestedEvent req,
        string currency,
        string correlationId,
        CancellationToken ct)
    {
        await using var dbTx = _balancesDb.Database.IsRelational()
            ? await _balancesDb.Database.BeginTransactionAsync(ct)
            : null;

        var wallet = await LoadWalletForUpdateAsync(req.FromUserId, currency, ct);
        var nextAmount = wallet.Amount + req.Amount;
        if (nextAmount < 0)
        {
            var rejected = new TransactionEntity
            {
                RequestId = req.RequestId,
                CorrelationId = correlationId,
                FromUserId = req.FromUserId,
                ToUserId = req.FromUserId,
                Currency = currency,
                Amount = Math.Abs(req.Amount),
                Type = "AdminAdjust",
                Status = "Rejected",
                Description = $"Adjustment rejected (would go below 0): {req.Description}"
            };
            _transactionsDb.Transactions.Add(rejected);
            await _transactionsDb.SaveChangesAsync(ct);
            if (dbTx is not null) await dbTx.CommitAsync(ct);
            return rejected;
        }

        wallet.Amount = nextAmount;
        wallet.UpdatedAtUtc = DateTimeOffset.UtcNow;

        var tx = new TransactionEntity
        {
            RequestId = req.RequestId,
            CorrelationId = correlationId,
            FromUserId = req.FromUserId,
            ToUserId = req.FromUserId,
            Currency = currency,
            Amount = Math.Abs(req.Amount),
            Type = "AdminAdjust",
            Status = "Completed",
            Description = $"Admin adjustment ({(req.Amount >= 0 ? "+" : "-")}{Math.Abs(req.Amount):F2}): {req.Description}"
        };
        _transactionsDb.Transactions.Add(tx);

        var evt = new BalanceUpdatedEvent(req.FromUserId, currency, wallet.Amount, tx.Id, "AdminAdjust", req.Amount);
        EnqueueBalanceUpdated(evt, correlationId);
        EnqueueNotification(req.FromUserId, wallet.OwnerEmail, "Balance",
            "Admin Balance Adjustment", tx.Description, isCritical: true, correlationId);

        await _transactionsDb.SaveChangesAsync(ct);
        await _balancesDb.SaveChangesAsync(ct);
        if (dbTx is not null) await dbTx.CommitAsync(ct);

        await _notifier.NotifyBalanceUpdatedAsync(evt, ct);
        return tx;
    }

    public async Task<TransactionEntity> EscrowStakeAsync(EscrowRequest req, string correlationId, CancellationToken ct = default)
    {
        if (req.Amount <= 0) throw new ArgumentException("Escrow stake must be positive.");
        var currency = NormalizeCurrency(req.Currency);
        await EnsureWalletsExistAsync(req.UserId, null, ct);

        await using var dbTx = _balancesDb.Database.IsRelational()
            ? await _balancesDb.Database.BeginTransactionAsync(ct)
            : null;

        var wallet = await LoadWalletForUpdateAsync(req.UserId, currency, ct);
        if (wallet.Amount < req.Amount)
        {
            throw new InvalidOperationException($"Insufficient {currency} balance to stake {req.Amount:F2}.");
        }

        wallet.Amount -= req.Amount;
        wallet.UpdatedAtUtc = DateTimeOffset.UtcNow;

        var tx = new TransactionEntity
        {
            CorrelationId = correlationId,
            FromUserId = req.UserId,
            ToUserId = null,
            Currency = currency,
            Amount = req.Amount,
            Type = "ChessEscrow",
            Status = "Completed",
            Description = $"Chess stake locked for game {req.GameId}"
        };
        _transactionsDb.Transactions.Add(tx);

        var evt = new BalanceUpdatedEvent(req.UserId, currency, wallet.Amount, tx.Id, "ChessEscrow", -req.Amount);
        EnqueueBalanceUpdated(evt, correlationId);

        await _transactionsDb.SaveChangesAsync(ct);
        await _balancesDb.SaveChangesAsync(ct);
        if (dbTx is not null) await dbTx.CommitAsync(ct);

        await _notifier.NotifyBalanceUpdatedAsync(evt, ct);
        return tx;
    }

    public async Task<TransactionEntity> RefundStakeAsync(EscrowRequest req, string correlationId, CancellationToken ct = default)
    {
        if (req.Amount <= 0) throw new ArgumentException("Refund amount must be positive.");
        var currency = NormalizeCurrency(req.Currency);
        await EnsureWalletsExistAsync(req.UserId, null, ct);

        await using var dbTx = _balancesDb.Database.IsRelational()
            ? await _balancesDb.Database.BeginTransactionAsync(ct)
            : null;

        var wallet = await LoadWalletForUpdateAsync(req.UserId, currency, ct);
        wallet.Amount += req.Amount;
        wallet.UpdatedAtUtc = DateTimeOffset.UtcNow;

        var tx = new TransactionEntity
        {
            CorrelationId = correlationId,
            FromUserId = req.UserId,
            ToUserId = req.UserId,
            Currency = currency,
            Amount = req.Amount,
            Type = "ChessRefund",
            Status = "Completed",
            Description = req.Reason ?? $"Chess stake refunded for game {req.GameId}"
        };
        _transactionsDb.Transactions.Add(tx);

        var evt = new BalanceUpdatedEvent(req.UserId, currency, wallet.Amount, tx.Id, "ChessRefund", req.Amount);
        EnqueueBalanceUpdated(evt, correlationId);

        await _transactionsDb.SaveChangesAsync(ct);
        await _balancesDb.SaveChangesAsync(ct);
        if (dbTx is not null) await dbTx.CommitAsync(ct);

        await _notifier.NotifyBalanceUpdatedAsync(evt, ct);
        return tx;
    }

    public async Task SettleChessGameAsync(ChessGameCompletedEvent game, string correlationId, CancellationToken ct = default)
    {
        if (game.StakeAmount <= 0) return;

        var currency = NormalizeCurrency(game.Currency);

        if (game.IsDraw)
        {
            await RefundStakeAsync(new EscrowRequest(game.WhiteUserId, game.GameId, currency, game.StakeAmount,
                $"Draw refund for chess game {game.GameId}"), correlationId, ct);
            await RefundStakeAsync(new EscrowRequest(game.BlackUserId, game.GameId, currency, game.StakeAmount,
                $"Draw refund for chess game {game.GameId}"), correlationId, ct);
            return;
        }

        if (!game.WinnerUserId.HasValue) return;

        var winnerId = game.WinnerUserId.Value;
        var prize = game.StakeAmount * 2m;
        await EnsureWalletsExistAsync(winnerId, null, ct);

        await using var dbTx = _balancesDb.Database.IsRelational()
            ? await _balancesDb.Database.BeginTransactionAsync(ct)
            : null;

        var wallet = await LoadWalletForUpdateAsync(winnerId, currency, ct);
        wallet.Amount += prize;
        wallet.UpdatedAtUtc = DateTimeOffset.UtcNow;

        var tx = new TransactionEntity
        {
            CorrelationId = correlationId,
            FromUserId = winnerId == game.WhiteUserId ? game.BlackUserId : game.WhiteUserId,
            ToUserId = winnerId,
            Currency = currency,
            Amount = prize,
            Type = "ChessWin",
            Status = "Completed",
            Description = $"Won chess game {game.GameId} ({game.ResultReason}) - pot {prize:F2} {currency}"
        };
        _transactionsDb.Transactions.Add(tx);

        var evt = new BalanceUpdatedEvent(winnerId, currency, wallet.Amount, tx.Id, "ChessWin", prize);
        EnqueueBalanceUpdated(evt, correlationId);
        EnqueueNotification(winnerId, wallet.OwnerEmail, "Chess",
            "Chess Victory Payout!",
            $"You won {prize:F2} {currency} in chess game {game.GameId} ({game.ResultReason}).",
            isCritical: true, correlationId);

        await _transactionsDb.SaveChangesAsync(ct);
        await _balancesDb.SaveChangesAsync(ct);
        if (dbTx is not null) await dbTx.CommitAsync(ct);

        await _notifier.NotifyBalanceUpdatedAsync(evt, ct);
        _logger.LogInformation("Settled chess game {GameId} winner={WinnerId} prize={Prize} {Currency}",
            game.GameId, winnerId, prize, currency);
    }

    private async Task<BalanceEntity> LoadWalletForUpdateAsync(Guid userId, string currency, CancellationToken ct)
    {
        if (_balancesDb.Database.IsRelational())
        {
            return await _balancesDb.Balances
                .FromSqlInterpolated($"SELECT * FROM balances WHERE \"UserId\" = {userId} AND \"Currency\" = {currency} FOR UPDATE")
                .FirstAsync(ct);
        }

        return await _balancesDb.Balances
            .FirstAsync(b => b.UserId == userId && b.Currency == currency, ct);
    }

    private void EnqueueBalanceUpdated(BalanceUpdatedEvent evt, string correlationId)
    {
        var envelope = new KafkaEventEnvelope<BalanceUpdatedEvent>
        {
            CorrelationId = correlationId,
            EventType = nameof(BalanceUpdatedEvent),
            SourceService = "balance-service",
            Payload = evt
        };
        _balancesDb.OutboxMessages.Add(new OutboxMessage
        {
            Topic = KafkaTopics.BalanceUpdated,
            Key = evt.UserId.ToString(),
            CorrelationId = correlationId,
            PayloadJson = JsonSerializer.Serialize(envelope, JsonOptions)
        });
    }

    private void EnqueueNotification(
        Guid userId,
        string? email,
        string category,
        string title,
        string message,
        bool isCritical,
        string correlationId)
    {
        var envelope = new KafkaEventEnvelope<NotificationDispatchEvent>
        {
            CorrelationId = correlationId,
            EventType = nameof(NotificationDispatchEvent),
            SourceService = "balance-service",
            Payload = new NotificationDispatchEvent(userId, email, category, title, message, isCritical)
        };
        _balancesDb.OutboxMessages.Add(new OutboxMessage
        {
            Topic = KafkaTopics.NotificationDispatch,
            Key = userId.ToString(),
            CorrelationId = correlationId,
            PayloadJson = JsonSerializer.Serialize(envelope, JsonOptions)
        });
    }
}
