using System.Security.Cryptography;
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
    public const string AdminsGroup = "admins";
    public static string UserGroup(Guid userId) => $"user-{userId}";

    public override async Task OnConnectedAsync()
    {
        if (Context.User?.Identity?.IsAuthenticated == true)
        {
            var userId = Context.User.GetUserId();
            await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));
            if (Context.User.IsInRole(ChessBankRoles.Admin))
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, AdminsGroup);
            }
        }
        await base.OnConnectedAsync();
    }
}

public interface IBalanceNotifier
{
    Task NotifyBalanceUpdatedAsync(BalanceUpdatedEvent evt, CancellationToken ct = default);
    Task NotifyCardUpdatedAsync(CardBalanceUpdatedEvent evt, CancellationToken ct = default);
    Task NotifyTreasuryUpdatedAsync(TreasuryUpdatedEvent evt, CancellationToken ct = default);
    Task NotifyFxRateUpdatedAsync(FxRateDto fxRate, CancellationToken ct = default);
    Task NotifyMoneyRequestUpdatedAsync(MoneyRequestUpdatedEvent evt, CancellationToken ct = default);
}

public sealed class SignalRBalanceNotifier : IBalanceNotifier
{
    private readonly IHubContext<BalanceHub> _hub;
    public SignalRBalanceNotifier(IHubContext<BalanceHub> hub) => _hub = hub;

    public async Task NotifyBalanceUpdatedAsync(BalanceUpdatedEvent evt, CancellationToken ct = default)
    {
        await _hub.Clients.Group(BalanceHub.UserGroup(evt.UserId)).SendAsync("BalanceUpdated", evt, ct);
        await _hub.Clients.Group(BalanceHub.AdminsGroup).SendAsync("AdminBalancesUpdated",
            new AdminBalanceActivityEvent("Wallet", evt.UserId, evt.Currency, evt.Delta, evt.NewBalance, evt.TransactionType, DateTimeOffset.UtcNow), ct);
    }

    public async Task NotifyCardUpdatedAsync(CardBalanceUpdatedEvent evt, CancellationToken ct = default)
    {
        await _hub.Clients.Group(BalanceHub.UserGroup(evt.UserId)).SendAsync("CardUpdated", evt, ct);
        await _hub.Clients.Group(BalanceHub.AdminsGroup).SendAsync("AdminBalancesUpdated",
            new AdminBalanceActivityEvent("Card", evt.UserId, evt.Currency, evt.Delta, evt.NewCardBalance, evt.Action, DateTimeOffset.UtcNow), ct);
    }

    public async Task NotifyTreasuryUpdatedAsync(TreasuryUpdatedEvent evt, CancellationToken ct = default)
    {
        await _hub.Clients.Group(BalanceHub.AdminsGroup).SendAsync("TreasuryUpdated", evt, ct);
        await _hub.Clients.Group(BalanceHub.AdminsGroup).SendAsync("AdminBalancesUpdated",
            new AdminBalanceActivityEvent("Treasury", evt.SourceUserId, evt.Currency, evt.FeeAdded, evt.NewCommissionBalance, evt.Reason, evt.UpdatedAtUtc), ct);
    }

    public async Task NotifyFxRateUpdatedAsync(FxRateDto fxRate, CancellationToken ct = default)
    {
        await _hub.Clients.All.SendAsync("FxRateUpdated", fxRate, ct);
        await _hub.Clients.Group(BalanceHub.AdminsGroup).SendAsync("AdminBalancesUpdated",
            new AdminBalanceActivityEvent("FxRate", null, "EUR/USD", 0m, fxRate.EffectiveEurToUsd, fxRate.Mode, fxRate.UpdatedAtUtc), ct);
    }

    public async Task NotifyMoneyRequestUpdatedAsync(MoneyRequestUpdatedEvent evt, CancellationToken ct = default)
    {
        await _hub.Clients.Group(BalanceHub.UserGroup(evt.RequesterUserId)).SendAsync("MoneyRequestUpdated", evt, ct);
        if (evt.PayerUserId != evt.RequesterUserId)
        {
            await _hub.Clients.Group(BalanceHub.UserGroup(evt.PayerUserId)).SendAsync("MoneyRequestUpdated", evt, ct);
        }
    }
}

public sealed class BalanceProcessor
{
    private readonly BalancesDbContext _balancesDb;
    private readonly TransactionsDbContext _transactionsDb;
    private readonly CheatcodesDbContext _cheatcodesDb;
    private readonly IBalanceNotifier _notifier;
    private readonly IExchangeRateService? _fxService;
    private readonly ILogger<BalanceProcessor> _logger;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public const decimal FixedCommissionAmount = 0.50m;
    public const decimal PercentCommissionRate = 0.01m;

    public static decimal CalculateBankFee(decimal amount) =>
        Math.Round(FixedCommissionAmount + (amount * PercentCommissionRate), 2, MidpointRounding.AwayFromZero);

    public BalanceProcessor(
        BalancesDbContext balancesDb,
        TransactionsDbContext transactionsDb,
        CheatcodesDbContext cheatcodesDb,
        IBalanceNotifier notifier,
        ILogger<BalanceProcessor> logger,
        IExchangeRateService? fxService = null)
    {
        _balancesDb = balancesDb;
        _transactionsDb = transactionsDb;
        _cheatcodesDb = cheatcodesDb;
        _notifier = notifier;
        _logger = logger;
        _fxService = fxService;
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

        var targetCurrency = string.IsNullOrWhiteSpace(req.TargetCurrency)
            ? currency
            : NormalizeCurrency(req.TargetCurrency);
        var isCrossCurrency = currency != targetCurrency;
        var fee = isCrossCurrency ? CalculateBankFee(req.Amount) : 0m;
        var totalDebit = req.Amount + fee;
        var rate = isCrossCurrency ? await ResolveConversionRateAsync(currency, targetCurrency, ct) : 1m;
        var convertedAmount = isCrossCurrency
            ? Math.Round(req.Amount * rate, 2, MidpointRounding.AwayFromZero)
            : req.Amount;

        await using var dbTx = _balancesDb.Database.IsRelational()
            ? await _balancesDb.Database.BeginTransactionAsync(ct)
            : null;

        var fromWallet = await LoadWalletForUpdateAsync(req.FromUserId, currency, ct);
        var toWallet = await LoadWalletForUpdateAsync(req.ToUserId.Value, targetCurrency, ct);

        if (fromWallet.Amount < totalDebit)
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
                Description = isCrossCurrency
                    ? $"Insufficient {currency} funds (need {totalDebit:F2} incl. {fee:F2} FX fee): {req.Description}"
                    : $"Insufficient {currency} funds: {req.Description}"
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

        fromWallet.Amount -= totalDebit;
        fromWallet.UpdatedAtUtc = DateTimeOffset.UtcNow;
        toWallet.Amount += convertedAmount;
        toWallet.UpdatedAtUtc = DateTimeOffset.UtcNow;

        TreasuryUpdatedEvent? treasuryEvt = null;
        if (isCrossCurrency)
        {
            treasuryEvt = await CreditBankTreasuryAsync(
                currency,
                fee,
                req.FromUserId,
                $"Cross-currency transfer fee ({currency} → {targetCurrency})",
                correlationId,
                ct);
        }

        var baseDesc = string.IsNullOrWhiteSpace(req.Description) ? "Peer transfer" : req.Description.Trim();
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
            Description = isCrossCurrency
                ? $"{baseDesc} ({req.Amount:F2} {currency} → {convertedAmount:F2} {targetCurrency} @ {rate:F4}, Fee: {fee:F2} {currency})"
                : baseDesc
        };
        _transactionsDb.Transactions.Add(tx);

        var senderEvt = new BalanceUpdatedEvent(req.FromUserId, currency, fromWallet.Amount, tx.Id, "Transfer", -totalDebit);
        var receiverEvt = new BalanceUpdatedEvent(req.ToUserId.Value, targetCurrency, toWallet.Amount, tx.Id, "Transfer", convertedAmount);

        EnqueueBalanceUpdated(senderEvt, correlationId);
        EnqueueBalanceUpdated(receiverEvt, correlationId);
        EnqueueNotification(req.FromUserId, fromWallet.OwnerEmail, "Balance",
            "Transfer Sent",
            isCrossCurrency
                ? $"Sent {req.Amount:F2} {currency} (+ {fee:F2} {currency} fee) as {convertedAmount:F2} {targetCurrency}. New balance: {fromWallet.Amount:F2} {currency}."
                : $"Sent {req.Amount:F2} {currency}. New balance: {fromWallet.Amount:F2} {currency}.",
            isCritical: true, correlationId);
        EnqueueNotification(req.ToUserId.Value, toWallet.OwnerEmail, "Balance",
            "Transfer Received", $"Received {convertedAmount:F2} {targetCurrency}. New balance: {toWallet.Amount:F2} {targetCurrency}.",
            isCritical: true, correlationId);

        await _transactionsDb.SaveChangesAsync(ct);
        await _balancesDb.SaveChangesAsync(ct);
        if (dbTx is not null) await dbTx.CommitAsync(ct);

        await _notifier.NotifyBalanceUpdatedAsync(senderEvt, ct);
        await _notifier.NotifyBalanceUpdatedAsync(receiverEvt, ct);
        if (treasuryEvt is not null)
            await _notifier.NotifyTreasuryUpdatedAsync(treasuryEvt, ct);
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
        var pot = game.StakeAmount * 2m;
        var fee = Math.Min(pot, CalculateBankFee(pot));
        var prize = pot - fee;
        await EnsureWalletsExistAsync(winnerId, null, ct);

        await using var dbTx = _balancesDb.Database.IsRelational()
            ? await _balancesDb.Database.BeginTransactionAsync(ct)
            : null;

        var wallet = await LoadWalletForUpdateAsync(winnerId, currency, ct);
        wallet.Amount += prize;
        wallet.UpdatedAtUtc = DateTimeOffset.UtcNow;

        TreasuryUpdatedEvent? treasuryEvt = null;
        if (fee > 0)
        {
            treasuryEvt = await CreditBankTreasuryAsync(
                currency,
                fee,
                winnerId,
                $"Chess match commission (game {game.GameId})",
                correlationId,
                ct);
        }

        var tx = new TransactionEntity
        {
            CorrelationId = correlationId,
            FromUserId = winnerId == game.WhiteUserId ? game.BlackUserId : game.WhiteUserId,
            ToUserId = winnerId,
            Currency = currency,
            Amount = prize,
            Type = "ChessWin",
            Status = "Completed",
            Description = $"Won chess game {game.GameId} ({game.ResultReason}) - pot {pot:F2} {currency}, bank fee {fee:F2} {currency}"
        };
        _transactionsDb.Transactions.Add(tx);

        var evt = new BalanceUpdatedEvent(winnerId, currency, wallet.Amount, tx.Id, "ChessWin", prize);
        EnqueueBalanceUpdated(evt, correlationId);
        EnqueueNotification(winnerId, wallet.OwnerEmail, "Chess",
            "Chess Victory Payout!",
            $"You won {prize:F2} {currency} (pot {pot:F2} {currency} minus {fee:F2} {currency} bank commission) in chess game {game.GameId}.",
            isCritical: true, correlationId);

        await _transactionsDb.SaveChangesAsync(ct);
        await _balancesDb.SaveChangesAsync(ct);
        if (dbTx is not null) await dbTx.CommitAsync(ct);

        await _notifier.NotifyBalanceUpdatedAsync(evt, ct);
        if (treasuryEvt is not null)
            await _notifier.NotifyTreasuryUpdatedAsync(treasuryEvt, ct);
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

    private async Task<CardEntity?> LoadCardForUpdateAsync(Guid userId, Guid cardId, CancellationToken ct)
    {
        if (_balancesDb.Database.IsRelational())
        {
            return await _balancesDb.Cards
                .FromSqlInterpolated($"SELECT * FROM cards WHERE \"Id\" = {cardId} AND \"UserId\" = {userId} FOR UPDATE")
                .FirstOrDefaultAsync(ct);
        }

        return await _balancesDb.Cards
            .FirstOrDefaultAsync(c => c.Id == cardId && c.UserId == userId, ct);
    }

    private async Task<CardEntity?> LoadCardByIdForUpdateAsync(Guid cardId, CancellationToken ct)
    {
        if (_balancesDb.Database.IsRelational())
        {
            return await _balancesDb.Cards
                .FromSqlInterpolated($"SELECT * FROM cards WHERE \"Id\" = {cardId} FOR UPDATE")
                .FirstOrDefaultAsync(ct);
        }

        return await _balancesDb.Cards
            .FirstOrDefaultAsync(c => c.Id == cardId, ct);
    }

    public static string NormalizeNetwork(string network)
    {
        var n = (network ?? string.Empty).Trim();
        if (string.Equals(n, "Visa", StringComparison.OrdinalIgnoreCase)) return "Visa";
        if (string.Equals(n, "Mastercard", StringComparison.OrdinalIgnoreCase)) return "Mastercard";
        throw new ArgumentException("Network must be Visa or Mastercard.");
    }

    public static string NormalizeDesignTheme(string? theme, string network)
    {
        var t = (theme ?? string.Empty).Trim().ToLowerInvariant();
        if (t is "obsidian" or "emerald" or "sapphire" or "gold" or "rose")
            return t;
        return network == "Mastercard" ? "sapphire" : "obsidian";
    }

    public static string GenerateCardNumber(string network)
    {
        var norm = NormalizeNetwork(network);
        Span<char> digits = stackalloc char[15];
        if (norm == "Visa")
        {
            digits[0] = '4';
            for (var i = 1; i < 15; i++)
                digits[i] = (char)('0' + RandomNumberGenerator.GetInt32(0, 10));
        }
        else
        {
            digits[0] = '5';
            digits[1] = (char)('0' + RandomNumberGenerator.GetInt32(1, 6));
            for (var i = 2; i < 15; i++)
                digits[i] = (char)('0' + RandomNumberGenerator.GetInt32(0, 10));
        }

        var prefix = new string(digits);
        return prefix + ComputeLuhnCheckDigit(prefix);
    }

    public static char ComputeLuhnCheckDigit(string first15Digits)
    {
        var sum = 0;
        var doubleNext = true;
        for (var i = first15Digits.Length - 1; i >= 0; i--)
        {
            var d = first15Digits[i] - '0';
            if (doubleNext)
            {
                d *= 2;
                if (d > 9) d -= 9;
            }
            sum += d;
            doubleNext = !doubleNext;
        }
        var check = (10 - (sum % 10)) % 10;
        return (char)('0' + check);
    }

    public static bool IsValidLuhn(string number)
    {
        if (string.IsNullOrWhiteSpace(number) || number.Length != 16 || !number.All(char.IsDigit))
            return false;

        var sum = 0;
        var doubleDigit = false;
        for (var i = number.Length - 1; i >= 0; i--)
        {
            var d = number[i] - '0';
            if (doubleDigit)
            {
                d *= 2;
                if (d > 9) d -= 9;
            }
            sum += d;
            doubleDigit = !doubleDigit;
        }
        return sum % 10 == 0;
    }

    public static string GenerateCvv() =>
        RandomNumberGenerator.GetInt32(0, 1000).ToString("D3");

    public static CardEntity BuildCardEntity(
        Guid userId,
        string network,
        string currency,
        string label,
        string cardholderName,
        string designTheme,
        string cardNumber)
    {
        var now = DateTimeOffset.UtcNow;
        return new CardEntity
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Label = label,
            Network = network,
            Currency = currency,
            CardNumber = cardNumber,
            ExpiryMonth = now.Month,
            ExpiryYear = now.Year + 4,
            Cvv = GenerateCvv(),
            CardholderName = cardholderName,
            Balance = 0m,
            IsFrozen = false,
            DesignTheme = designTheme,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
    }

    public async Task EnsureStarterCardsIfNoneAsync(Guid userId, string cardholderName, CancellationToken ct = default)
    {
        if (await _balancesDb.Cards.AnyAsync(c => c.UserId == userId, ct))
            return;

        var holder = string.IsNullOrWhiteSpace(cardholderName) ? "CHESSBANK MEMBER" : cardholderName.Trim();
        var visaNumber = await GenerateUniqueCardNumberAsync("Visa", ct);
        var mcNumber = await GenerateUniqueCardNumberAsync("Mastercard", ct);

        _balancesDb.Cards.Add(BuildCardEntity(userId, "Visa", "USD", "USD Virtual Card", holder, "emerald", visaNumber));
        _balancesDb.Cards.Add(BuildCardEntity(userId, "Mastercard", "EUR", "EUR Virtual Card", holder, "sapphire", mcNumber));
        await _balancesDb.SaveChangesAsync(ct);
    }

    public async Task<CardEntity> CreateCardAsync(
        Guid userId,
        string defaultCardholder,
        CreateCardRequest req,
        CancellationToken ct = default)
    {
        var network = NormalizeNetwork(req.Network);
        var currency = NormalizeCurrency(req.Currency);
        var count = await _balancesDb.Cards.CountAsync(c => c.UserId == userId, ct);
        if (count >= 10)
            throw new InvalidOperationException("Maximum limit of 10 cards reached. Delete an unused card first.");

        var label = string.IsNullOrWhiteSpace(req.Label)
            ? $"{currency} {network} Card"
            : req.Label.Trim();
        if (label.Length > 64) label = label[..64];

        var holder = string.IsNullOrWhiteSpace(req.CardholderName)
            ? (string.IsNullOrWhiteSpace(defaultCardholder) ? "CHESSBANK MEMBER" : defaultCardholder.Trim())
            : req.CardholderName.Trim();
        if (holder.Length > 120) holder = holder[..120];

        var theme = NormalizeDesignTheme(req.DesignTheme, network);
        var cardNumber = await GenerateUniqueCardNumberAsync(network, ct);
        var card = BuildCardEntity(userId, network, currency, label, holder, theme, cardNumber);

        _balancesDb.Cards.Add(card);
        await _balancesDb.SaveChangesAsync(ct);

        var last4 = card.CardNumber.Length >= 4 ? card.CardNumber[^4..] : card.CardNumber;
        await _notifier.NotifyCardUpdatedAsync(
            new CardBalanceUpdatedEvent(userId, card.Id, card.Currency, card.Balance, card.IsFrozen, "Created", 0m, last4, card.Network, card.Label),
            ct);
        return card;
    }

    private async Task<string> GenerateUniqueCardNumberAsync(string network, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var candidate = GenerateCardNumber(network);
            if (!await _balancesDb.Cards.AnyAsync(c => c.CardNumber == candidate, ct))
                return candidate;
        }
        throw new InvalidOperationException("Unable to generate a unique card number. Please try again.");
    }

    public async Task<CardEntity> ToggleCardFreezeAsync(Guid userId, Guid cardId, bool isFrozen, CancellationToken ct = default)
    {
        var card = await _balancesDb.Cards.FirstOrDefaultAsync(c => c.Id == cardId && c.UserId == userId, ct);
        if (card is null)
            throw new KeyNotFoundException("Card not found.");

        card.IsFrozen = isFrozen;
        card.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _balancesDb.SaveChangesAsync(ct);

        var last4 = card.CardNumber.Length >= 4 ? card.CardNumber[^4..] : card.CardNumber;
        await _notifier.NotifyCardUpdatedAsync(
            new CardBalanceUpdatedEvent(userId, card.Id, card.Currency, card.Balance, card.IsFrozen, card.IsFrozen ? "Frozen" : "Unfrozen", 0m, last4, card.Network, card.Label),
            ct);
        return card;
    }

    public async Task<CardTransferResult> TransferWithCardAsync(
        Guid userId,
        Guid cardId,
        CardTransferRequest req,
        string correlationId,
        CancellationToken ct = default)
    {
        if (req.Amount <= 0)
            throw new ArgumentException("Amount must be greater than zero.");

        var dir = (req.Direction ?? string.Empty).Trim();
        bool toCard;
        if (string.Equals(dir, "ToCard", StringComparison.OrdinalIgnoreCase))
            toCard = true;
        else if (string.Equals(dir, "ToBalance", StringComparison.OrdinalIgnoreCase))
            toCard = false;
        else
            throw new ArgumentException("Direction must be ToCard or ToBalance.");

        await EnsureWalletsExistAsync(userId, null, ct);

        await using var dbTx = _balancesDb.Database.IsRelational()
            ? await _balancesDb.Database.BeginTransactionAsync(ct)
            : null;

        var card = await LoadCardForUpdateAsync(userId, cardId, ct);
        if (card is null)
            throw new KeyNotFoundException("Card not found.");

        if (card.IsFrozen)
            throw new InvalidOperationException("Card is frozen. Unfreeze it before moving funds.");

        var wallet = await LoadWalletForUpdateAsync(userId, card.Currency, ct);
        var last4 = card.CardNumber.Length >= 4 ? card.CardNumber[^4..] : card.CardNumber;
        var now = DateTimeOffset.UtcNow;

        TransactionEntity tx;
        BalanceUpdatedEvent evt;

        if (toCard)
        {
            if (wallet.Amount < req.Amount)
                throw new InvalidOperationException($"Insufficient {card.Currency} wallet balance.");

            wallet.Amount -= req.Amount;
            wallet.UpdatedAtUtc = now;
            card.Balance += req.Amount;
            card.UpdatedAtUtc = now;

            tx = new TransactionEntity
            {
                CorrelationId = correlationId,
                FromUserId = userId,
                ToUserId = userId,
                Currency = card.Currency,
                Amount = req.Amount,
                Type = "CardTopUp",
                Status = "Completed",
                Description = string.IsNullOrWhiteSpace(req.Description)
                    ? $"Top up {card.Network} •••• {last4} ({card.Label})"
                    : $"{req.Description.Trim()} ({card.Network} •••• {last4})"
            };
            evt = new BalanceUpdatedEvent(userId, card.Currency, wallet.Amount, tx.Id, "CardTopUp", -req.Amount);
        }
        else
        {
            if (card.Balance < req.Amount)
                throw new InvalidOperationException($"Insufficient {card.Currency} card balance.");

            card.Balance -= req.Amount;
            card.UpdatedAtUtc = now;
            wallet.Amount += req.Amount;
            wallet.UpdatedAtUtc = now;

            tx = new TransactionEntity
            {
                CorrelationId = correlationId,
                FromUserId = userId,
                ToUserId = userId,
                Currency = card.Currency,
                Amount = req.Amount,
                Type = "CardWithdraw",
                Status = "Completed",
                Description = string.IsNullOrWhiteSpace(req.Description)
                    ? $"Withdraw from {card.Network} •••• {last4} to {card.Currency} balance"
                    : $"{req.Description.Trim()} ({card.Network} •••• {last4})"
            };
            evt = new BalanceUpdatedEvent(userId, card.Currency, wallet.Amount, tx.Id, "CardWithdraw", req.Amount);
        }

        _transactionsDb.Transactions.Add(tx);
        EnqueueBalanceUpdated(evt, correlationId);

        await _transactionsDb.SaveChangesAsync(ct);
        await _balancesDb.SaveChangesAsync(ct);
        if (dbTx is not null) await dbTx.CommitAsync(ct);

        await _notifier.NotifyBalanceUpdatedAsync(evt, ct);
        await _notifier.NotifyCardUpdatedAsync(
            new CardBalanceUpdatedEvent(
                userId,
                card.Id,
                card.Currency,
                card.Balance,
                card.IsFrozen,
                toCard ? "TopUp" : "Withdraw",
                toCard ? req.Amount : -req.Amount,
                last4,
                card.Network,
                card.Label,
                tx.Id),
            ct);
        return new CardTransferResult(card, wallet.Amount, tx);
    }

    public async Task<DeleteCardResult> DeleteCardAsync(
        Guid userId,
        Guid cardId,
        string correlationId,
        CancellationToken ct = default)
    {
        await EnsureWalletsExistAsync(userId, null, ct);

        await using var dbTx = _balancesDb.Database.IsRelational()
            ? await _balancesDb.Database.BeginTransactionAsync(ct)
            : null;

        var card = await LoadCardForUpdateAsync(userId, cardId, ct);
        if (card is null)
            throw new KeyNotFoundException("Card not found.");

        var refunded = card.Balance;
        var currency = card.Currency;
        var last4 = card.CardNumber.Length >= 4 ? card.CardNumber[^4..] : card.CardNumber;
        BalanceUpdatedEvent? evt = null;

        if (refunded > 0)
        {
            var wallet = await LoadWalletForUpdateAsync(userId, currency, ct);
            wallet.Amount += refunded;
            wallet.UpdatedAtUtc = DateTimeOffset.UtcNow;

            var tx = new TransactionEntity
            {
                CorrelationId = correlationId,
                FromUserId = userId,
                ToUserId = userId,
                Currency = currency,
                Amount = refunded,
                Type = "CardWithdraw",
                Status = "Completed",
                Description = $"Card closed — returned {refunded:F2} {currency} from {card.Network} •••• {last4}"
            };
            _transactionsDb.Transactions.Add(tx);
            evt = new BalanceUpdatedEvent(userId, currency, wallet.Amount, tx.Id, "CardWithdraw", refunded);
            EnqueueBalanceUpdated(evt, correlationId);
        }

        _balancesDb.Cards.Remove(card);

        if (refunded > 0)
            await _transactionsDb.SaveChangesAsync(ct);
        await _balancesDb.SaveChangesAsync(ct);
        if (dbTx is not null) await dbTx.CommitAsync(ct);

        if (evt is not null)
            await _notifier.NotifyBalanceUpdatedAsync(evt, ct);

        await _notifier.NotifyCardUpdatedAsync(
            new CardBalanceUpdatedEvent(userId, cardId, currency, 0m, false, "Deleted", -refunded, last4, card.Network, card.Label),
            ct);

        return new DeleteCardResult(cardId, refunded, currency);
    }

    public async Task<CardToCardTransferResult> TransferCardToCardAsync(
        Guid userId,
        Guid sourceCardId,
        CardToCardTransferRequest req,
        string correlationId,
        CancellationToken ct = default)
    {
        if (req.Amount <= 0)
            throw new ArgumentException("Amount must be greater than zero.");

        var targetDigits = new string((req.TargetCardNumber ?? string.Empty).Where(char.IsDigit).ToArray());
        if (targetDigits.Length != 16)
            throw new ArgumentException("Enter a valid 16-digit destination card number.");

        var targetMeta = await _balancesDb.Cards
            .AsNoTracking()
            .Where(c => c.CardNumber == targetDigits)
            .Select(c => new { c.Id })
            .FirstOrDefaultAsync(ct);

        if (targetMeta is null)
            throw new KeyNotFoundException("Destination card not found.");

        var targetCardId = targetMeta.Id;
        if (sourceCardId == targetCardId)
            throw new ArgumentException("Cannot transfer to the same card.");

        await using var dbTx = _balancesDb.Database.IsRelational()
            ? await _balancesDb.Database.BeginTransactionAsync(ct)
            : null;

        // Lock cards in deterministic Guid order to avoid deadlocks on concurrent transfers
        CardEntity? sourceCard;
        CardEntity? targetCard;
        if (sourceCardId.CompareTo(targetCardId) < 0)
        {
            sourceCard = await LoadCardByIdForUpdateAsync(sourceCardId, ct);
            targetCard = await LoadCardByIdForUpdateAsync(targetCardId, ct);
        }
        else
        {
            targetCard = await LoadCardByIdForUpdateAsync(targetCardId, ct);
            sourceCard = await LoadCardByIdForUpdateAsync(sourceCardId, ct);
        }

        if (sourceCard is null || sourceCard.UserId != userId)
            throw new KeyNotFoundException("Card not found.");
        if (targetCard is null)
            throw new KeyNotFoundException("Destination card not found.");

        if (sourceCard.IsFrozen)
            throw new InvalidOperationException("Your card is frozen. Unfreeze it before transferring.");
        if (targetCard.IsFrozen)
            throw new InvalidOperationException("Destination card is frozen and cannot receive funds.");

        var isCrossCurrency = sourceCard.Currency != targetCard.Currency;
        var fee = isCrossCurrency ? CalculateBankFee(req.Amount) : 0m;
        var totalDebit = req.Amount + fee;
        if (sourceCard.Balance < totalDebit)
            throw new InvalidOperationException(isCrossCurrency
                ? $"Insufficient {sourceCard.Currency} card balance (need {totalDebit:F2} {sourceCard.Currency} including {fee:F2} FX fee)."
                : $"Insufficient {sourceCard.Currency} card balance.");

        var rate = isCrossCurrency
            ? await ResolveConversionRateAsync(sourceCard.Currency, targetCard.Currency, ct)
            : 1m;
        var convertedAmount = isCrossCurrency
            ? Math.Round(req.Amount * rate, 2, MidpointRounding.AwayFromZero)
            : req.Amount;

        var now = DateTimeOffset.UtcNow;
        sourceCard.Balance -= totalDebit;
        sourceCard.UpdatedAtUtc = now;
        targetCard.Balance += convertedAmount;
        targetCard.UpdatedAtUtc = now;

        var srcLast4 = sourceCard.CardNumber.Length >= 4 ? sourceCard.CardNumber[^4..] : sourceCard.CardNumber;
        var dstLast4 = targetCard.CardNumber.Length >= 4 ? targetCard.CardNumber[^4..] : targetCard.CardNumber;

        TreasuryUpdatedEvent? treasuryEvt = null;
        if (isCrossCurrency)
        {
            treasuryEvt = await CreditBankTreasuryAsync(
                sourceCard.Currency,
                fee,
                userId,
                $"Card-to-card FX fee ({sourceCard.Currency} → {targetCard.Currency}, •••• {srcLast4} → •••• {dstLast4})",
                correlationId,
                ct);
        }

        var defaultDesc = isCrossCurrency
            ? $"Card FX transfer {sourceCard.Network} •••• {srcLast4} ({req.Amount:F2} {sourceCard.Currency}) → {targetCard.Network} •••• {dstLast4} ({convertedAmount:F2} {targetCard.Currency} @ {rate:F4}, Fee: {fee:F2} {sourceCard.Currency})"
            : $"Card transfer {sourceCard.Network} •••• {srcLast4} → {targetCard.Network} •••• {dstLast4}";

        var tx = new TransactionEntity
        {
            CorrelationId = correlationId,
            FromUserId = sourceCard.UserId,
            ToUserId = targetCard.UserId,
            Currency = sourceCard.Currency,
            Amount = req.Amount,
            Type = "CardToCard",
            Status = "Completed",
            Description = string.IsNullOrWhiteSpace(req.Description)
                ? defaultDesc
                : $"{req.Description.Trim()} ({(isCrossCurrency ? $"{req.Amount:F2} {sourceCard.Currency} → {convertedAmount:F2} {targetCard.Currency}, Fee: {fee:F2}" : $"•••• {srcLast4} → •••• {dstLast4}")})"
        };
        _transactionsDb.Transactions.Add(tx);

        if (targetCard.UserId != userId)
        {
            var targetWallet = await _balancesDb.Balances
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.UserId == targetCard.UserId && b.Currency == targetCard.Currency, ct);

            EnqueueNotification(
                targetCard.UserId,
                targetWallet?.OwnerEmail,
                "Balance",
                "Card Transfer Received",
                $"Received {convertedAmount:F2} {targetCard.Currency} on your {targetCard.Network} •••• {dstLast4}.",
                isCritical: false,
                correlationId);
        }

        await _transactionsDb.SaveChangesAsync(ct);
        await _balancesDb.SaveChangesAsync(ct);
        if (dbTx is not null) await dbTx.CommitAsync(ct);

        await _notifier.NotifyCardUpdatedAsync(
            new CardBalanceUpdatedEvent(
                sourceCard.UserId,
                sourceCard.Id,
                sourceCard.Currency,
                sourceCard.Balance,
                sourceCard.IsFrozen,
                "CardToCardSent",
                -totalDebit,
                srcLast4,
                sourceCard.Network,
                sourceCard.Label,
                tx.Id),
            ct);

        await _notifier.NotifyCardUpdatedAsync(
            new CardBalanceUpdatedEvent(
                targetCard.UserId,
                targetCard.Id,
                targetCard.Currency,
                targetCard.Balance,
                targetCard.IsFrozen,
                "CardToCardReceived",
                convertedAmount,
                dstLast4,
                targetCard.Network,
                targetCard.Label,
                tx.Id),
            ct);

        if (treasuryEvt is not null)
            await _notifier.NotifyTreasuryUpdatedAsync(treasuryEvt, ct);

        return new CardToCardTransferResult(
            sourceCard,
            dstLast4,
            targetCard.Network,
            targetCard.Currency,
            convertedAmount,
            fee,
            rate,
            tx);
    }

    public async Task<ExchangeBalanceResult> ExchangeOwnBalanceAsync(
        Guid userId,
        ExchangeBalanceRequest req,
        string correlationId,
        CancellationToken ct = default)
    {
        var fromCurrency = NormalizeCurrency(req.FromCurrency);
        var toCurrency = NormalizeCurrency(req.ToCurrency);
        if (fromCurrency == toCurrency)
            throw new ArgumentException("Source and target currencies must be different.");
        if (req.Amount <= 0)
            throw new ArgumentException("Exchange amount must be greater than zero.");

        var fee = CalculateBankFee(req.Amount);
        var totalDebit = req.Amount + fee;
        var rate = await ResolveConversionRateAsync(fromCurrency, toCurrency, ct);
        var convertedAmount = Math.Round(req.Amount * rate, 2, MidpointRounding.AwayFromZero);

        await EnsureWalletsExistAsync(userId, null, ct);

        await using var dbTx = _balancesDb.Database.IsRelational()
            ? await _balancesDb.Database.BeginTransactionAsync(ct)
            : null;

        // Lock wallets in alphabetical currency order ("EUR" then "USD") to avoid deadlocks
        var eurWallet = await LoadWalletForUpdateAsync(userId, "EUR", ct);
        var usdWallet = await LoadWalletForUpdateAsync(userId, "USD", ct);
        var fromWallet = fromCurrency == "EUR" ? eurWallet : usdWallet;
        var toWallet = toCurrency == "EUR" ? eurWallet : usdWallet;

        if (fromWallet.Amount < totalDebit)
            throw new InvalidOperationException(
                $"Insufficient {fromCurrency} balance (need {totalDebit:F2} {fromCurrency} including {fee:F2} {fromCurrency} bank fee).");

        var now = DateTimeOffset.UtcNow;
        fromWallet.Amount -= totalDebit;
        fromWallet.UpdatedAtUtc = now;
        toWallet.Amount += convertedAmount;
        toWallet.UpdatedAtUtc = now;

        var treasuryEvt = await CreditBankTreasuryAsync(
            fromCurrency,
            fee,
            userId,
            $"FX balance exchange fee ({fromCurrency} → {toCurrency})",
            correlationId,
            ct);

        var tx = new TransactionEntity
        {
            CorrelationId = correlationId,
            FromUserId = userId,
            ToUserId = userId,
            Currency = fromCurrency,
            Amount = req.Amount,
            Type = "CurrencyExchange",
            Status = "Completed",
            Description = string.IsNullOrWhiteSpace(req.Description)
                ? $"Exchanged {req.Amount:F2} {fromCurrency} → {convertedAmount:F2} {toCurrency} @ {rate:F4} (Fee: {fee:F2} {fromCurrency})"
                : $"{req.Description.Trim()} ({req.Amount:F2} {fromCurrency} → {convertedAmount:F2} {toCurrency}, Fee: {fee:F2} {fromCurrency})"
        };
        _transactionsDb.Transactions.Add(tx);

        var fromEvt = new BalanceUpdatedEvent(userId, fromCurrency, fromWallet.Amount, tx.Id, "CurrencyExchange", -totalDebit);
        var toEvt = new BalanceUpdatedEvent(userId, toCurrency, toWallet.Amount, tx.Id, "CurrencyExchange", convertedAmount);
        EnqueueBalanceUpdated(fromEvt, correlationId);
        EnqueueBalanceUpdated(toEvt, correlationId);

        await _transactionsDb.SaveChangesAsync(ct);
        await _balancesDb.SaveChangesAsync(ct);
        if (dbTx is not null) await dbTx.CommitAsync(ct);

        await _notifier.NotifyBalanceUpdatedAsync(fromEvt, ct);
        await _notifier.NotifyBalanceUpdatedAsync(toEvt, ct);
        if (treasuryEvt is not null)
            await _notifier.NotifyTreasuryUpdatedAsync(treasuryEvt, ct);

        return new ExchangeBalanceResult(fromWallet.Amount, toWallet.Amount, convertedAmount, fee, rate, tx);
    }

    public async Task<DepositBalanceResult> DepositOwnBalanceAsync(
        Guid userId,
        DepositBalanceRequest req,
        string correlationId,
        CancellationToken ct = default)
    {
        var currency = NormalizeCurrency(req.Currency);
        if (req.Amount <= 0 || req.Amount > 1_000_000m)
            throw new ArgumentException("Deposit amount must be between 0.01 and 1,000,000.00.");

        var amount = Math.Round(req.Amount, 2, MidpointRounding.AwayFromZero);
        if (amount <= 0)
            throw new ArgumentException("Deposit amount must be at least 0.01.");

        await EnsureWalletsExistAsync(userId, null, ct);

        await using var dbTx = _balancesDb.Database.IsRelational()
            ? await _balancesDb.Database.BeginTransactionAsync(ct)
            : null;

        var wallet = await LoadWalletForUpdateAsync(userId, currency, ct);
        wallet.Amount += amount;
        wallet.UpdatedAtUtc = DateTimeOffset.UtcNow;

        var tx = new TransactionEntity
        {
            CorrelationId = correlationId,
            FromUserId = userId,
            ToUserId = userId,
            Currency = currency,
            Amount = amount,
            Type = "Deposit",
            Status = "Completed",
            Description = string.IsNullOrWhiteSpace(req.Description)
                ? $"Instant demo top-up (+{amount:F2} {currency})"
                : $"{req.Description.Trim()} (+{amount:F2} {currency})"
        };
        _transactionsDb.Transactions.Add(tx);

        var evt = new BalanceUpdatedEvent(userId, currency, wallet.Amount, tx.Id, "Deposit", amount);
        EnqueueBalanceUpdated(evt, correlationId);

        await _transactionsDb.SaveChangesAsync(ct);
        await _balancesDb.SaveChangesAsync(ct);
        if (dbTx is not null) await dbTx.CommitAsync(ct);

        await _notifier.NotifyBalanceUpdatedAsync(evt, ct);
        return new DepositBalanceResult(currency, wallet.Amount, tx);
    }

    public async Task<BankTreasurySummaryDto> GetTreasurySummaryAsync(CancellationToken ct = default)
    {
        var treasuries = await _balancesDb.BankTreasuries.AsNoTracking().ToListAsync(ct);
        var usd = treasuries.FirstOrDefault(t => t.Currency == "USD");
        var eur = treasuries.FirstOrDefault(t => t.Currency == "EUR");
        var recentFees = await _transactionsDb.Transactions.AsNoTracking()
            .Where(t => t.Type == "BankFee")
            .OrderByDescending(t => t.CreatedAtUtc)
            .Take(30)
            .ToListAsync(ct);

        var lastUpdated = new[] { usd?.UpdatedAtUtc, eur?.UpdatedAtUtc }
            .Where(d => d.HasValue)
            .OrderByDescending(d => d)
            .FirstOrDefault();

        return new BankTreasurySummaryDto(
            usd?.Balance ?? 0m,
            eur?.Balance ?? 0m,
            usd?.TotalFeeTransactions ?? 0,
            eur?.TotalFeeTransactions ?? 0,
            lastUpdated,
            recentFees);
    }

    private async Task<decimal> ResolveConversionRateAsync(string fromCurrency, string toCurrency, CancellationToken ct)
    {
        if (fromCurrency == toCurrency) return 1m;
        if (_fxService is not null)
        {
            var (rate, _) = await _fxService.GetConversionRateAsync(fromCurrency, toCurrency, ct);
            return rate;
        }

        var setting = await _balancesDb.FxRateSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct);
        var eurToUsd = setting is null
            ? 1.085m
            : ExchangeRateService.ToDto(setting).EffectiveEurToUsd;

        return fromCurrency == "EUR" && toCurrency == "USD"
            ? eurToUsd
            : Math.Round(1m / eurToUsd, 6, MidpointRounding.AwayFromZero);
    }

    private async Task<TreasuryUpdatedEvent?> CreditBankTreasuryAsync(
        string currency,
        decimal feeAmount,
        Guid sourceUserId,
        string reason,
        string correlationId,
        CancellationToken ct)
    {
        if (feeAmount <= 0) return null;

        var now = DateTimeOffset.UtcNow;
        BankTreasuryEntity? treasury;

        if (_balancesDb.Database.IsRelational())
        {
            treasury = await _balancesDb.BankTreasuries
                .FromSqlInterpolated($"SELECT * FROM bank_treasury WHERE \"Currency\" = {currency} FOR UPDATE")
                .FirstOrDefaultAsync(ct);
        }
        else
        {
            treasury = _balancesDb.BankTreasuries.Local.FirstOrDefault(t => t.Currency == currency)
                ?? await _balancesDb.BankTreasuries.FirstOrDefaultAsync(t => t.Currency == currency, ct);
        }

        if (treasury is null)
        {
            treasury = new BankTreasuryEntity
            {
                Currency = currency,
                Balance = feeAmount,
                TotalFeeTransactions = 1,
                UpdatedAtUtc = now
            };
            _balancesDb.BankTreasuries.Add(treasury);
        }
        else
        {
            treasury.Balance += feeAmount;
            treasury.TotalFeeTransactions += 1;
            treasury.UpdatedAtUtc = now;
        }

        _transactionsDb.Transactions.Add(new TransactionEntity
        {
            CorrelationId = correlationId,
            FromUserId = sourceUserId,
            ToUserId = null,
            Currency = currency,
            Amount = feeAmount,
            Type = "BankFee",
            Status = "Completed",
            Description = reason
        });

        return new TreasuryUpdatedEvent(
            currency,
            treasury.Balance,
            treasury.TotalFeeTransactions,
            feeAmount,
            reason,
            sourceUserId,
            now);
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
