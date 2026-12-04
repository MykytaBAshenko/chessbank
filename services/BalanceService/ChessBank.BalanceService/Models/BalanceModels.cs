using System.ComponentModel.DataAnnotations;

namespace ChessBank.BalanceService.Models;

public sealed class BalanceEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    [MaxLength(10)]
    public string Currency { get; set; } = "USD";
    public decimal Amount { get; set; }
    [MaxLength(256)]
    public string? OwnerEmail { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class MoneyRequestEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RequesterUserId { get; set; }
    public Guid PayerUserId { get; set; }
    [MaxLength(10)]
    public string Currency { get; set; } = "USD";
    public decimal Amount { get; set; }
    [MaxLength(250)]
    public string Note { get; set; } = string.Empty;
    [MaxLength(32)]
    public string Status { get; set; } = "Pending"; // Pending | Accepted | Declined
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class TransactionEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? RequestId { get; set; }
    [MaxLength(64)]
    public string CorrelationId { get; set; } = string.Empty;
    public Guid FromUserId { get; set; }
    public Guid? ToUserId { get; set; }
    [MaxLength(10)]
    public string Currency { get; set; } = "USD";
    public decimal Amount { get; set; }
    [MaxLength(32)]
    public string Type { get; set; } = string.Empty; // Seed | Transfer | Cheatcode | AdminAdjust | ChessEscrow | ChessWin | ChessRefund
    [MaxLength(32)]
    public string Status { get; set; } = "Completed"; // Completed | Rejected
    [MaxLength(300)]
    public string Description { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class CheatcodeEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(64)]
    public string Code { get; set; } = string.Empty;
    [MaxLength(10)]
    public string Currency { get; set; } = "USD";
    public decimal Amount { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class CheatcodeRedemptionEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CheatcodeId { get; set; }
    public Guid UserId { get; set; }
    [MaxLength(64)]
    public string Code { get; set; } = string.Empty;
    public DateTimeOffset RedeemedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class CardEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    [MaxLength(64)]
    public string Label { get; set; } = "Virtual Card";
    [MaxLength(16)]
    public string Network { get; set; } = "Visa"; // Visa | Mastercard
    [MaxLength(10)]
    public string Currency { get; set; } = "USD"; // USD | EUR
    [MaxLength(16)]
    public string CardNumber { get; set; } = string.Empty;
    public int ExpiryMonth { get; set; }
    public int ExpiryYear { get; set; }
    [MaxLength(4)]
    public string Cvv { get; set; } = string.Empty;
    [MaxLength(120)]
    public string CardholderName { get; set; } = string.Empty;
    public decimal Balance { get; set; }
    public bool IsFrozen { get; set; }
    [MaxLength(24)]
    public string DesignTheme { get; set; } = "obsidian";
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record TransferRequest(Guid ToUserId, string Currency, decimal Amount, string? Description, string? TargetCurrency = null);
public sealed record RedeemCheatcodeRequest(string Code);
public sealed record CreateMoneyRequestDto(Guid PayerUserId, string Currency, decimal Amount, string? Note);
public sealed record EscrowRequest(Guid UserId, Guid GameId, string Currency, decimal Amount, string? Reason);
public sealed record AdminAdjustBalanceRequest(Guid UserId, string Currency, decimal DeltaAmount, string Reason);
public sealed record CreateCheatcodeRequest(string Code, string Currency, decimal Amount);
public sealed record ToggleCheatcodeRequest(bool IsActive);
public sealed record QueuedResponse(Guid RequestId, string CorrelationId, string Status, string Message);

public sealed record CreateCardRequest(string Network, string Currency, string? Label, string? CardholderName, string? DesignTheme);
public sealed record CardTransferRequest(string Direction, decimal Amount, string? Description);
public sealed record ToggleCardFreezeRequest(bool IsFrozen);
public sealed record CardTransferResult(CardEntity Card, decimal WalletBalance, TransactionEntity Transaction);
public sealed record DeleteCardResult(Guid DeletedCardId, decimal RefundedAmount, string Currency);
public sealed record CardToCardTransferRequest(string TargetCardNumber, decimal Amount, string? Description);
public sealed record CardToCardTransferResult(
    CardEntity SourceCard,
    string TargetCardLast4,
    string TargetNetwork,
    string TargetCurrency,
    decimal ConvertedAmount,
    decimal FeeAmount,
    decimal RateUsed,
    TransactionEntity Transaction);

public sealed record BalanceSummaryDto(
    decimal TotalUsd,
    decimal TotalEur,
    int WalletCount,
    int TransactionCount,
    int ActiveCheatcodeCount,
    decimal TreasuryUsd = 0m,
    decimal TreasuryEur = 0m,
    decimal EffectiveEurToUsd = 1.085m,
    string FxMode = "Live");

public sealed class FxRateSettingEntity
{
    [Key]
    public int Id { get; set; } = 1;
    [MaxLength(16)]
    public string Mode { get; set; } = "Live"; // Live | Manual
    public decimal LiveEurToUsd { get; set; } = 1.085m;
    public decimal ManualEurToUsd { get; set; } = 1.085m;
    [MaxLength(64)]
    public string LiveSource { get; set; } = "Default";
    public DateTimeOffset? LastFetchedAtUtc { get; set; }
    [MaxLength(120)]
    public string? UpdatedBy { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class BankTreasuryEntity
{
    [Key]
    [MaxLength(10)]
    public string Currency { get; set; } = "USD";
    public decimal Balance { get; set; }
    public int TotalFeeTransactions { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record FxRateDto(
    string Mode,
    decimal EffectiveEurToUsd,
    decimal EffectiveUsdToEur,
    decimal LiveEurToUsd,
    decimal ManualEurToUsd,
    string LiveSource,
    DateTimeOffset? LastFetchedAtUtc,
    string? UpdatedBy,
    DateTimeOffset UpdatedAtUtc,
    decimal FixedFeeAmount,
    decimal PercentFeeRate);

public sealed record UpdateFxRateRequest(string Mode, decimal? ManualEurToUsd);
public sealed record ExchangeBalanceRequest(string FromCurrency, string ToCurrency, decimal Amount, string? Description);
public sealed record ExchangeBalanceResult(
    decimal FromWalletBalance,
    decimal ToWalletBalance,
    decimal ConvertedAmount,
    decimal FeeAmount,
    decimal RateUsed,
    TransactionEntity Transaction);

public sealed record BankTreasurySummaryDto(
    decimal UsdCommissionBalance,
    decimal EurCommissionBalance,
    int UsdFeeCount,
    int EurFeeCount,
    DateTimeOffset? LastUpdatedAtUtc,
    IReadOnlyList<TransactionEntity> RecentFees);

public sealed record CardBalanceUpdatedEvent(
    Guid UserId,
    Guid CardId,
    string Currency,
    decimal NewCardBalance,
    bool IsFrozen,
    string Action,
    decimal Delta,
    string? CardLast4,
    string? Network,
    string? Label,
    Guid? TransactionId = null);

public sealed record TreasuryUpdatedEvent(
    string Currency,
    decimal NewCommissionBalance,
    int TotalFeeTransactions,
    decimal FeeAdded,
    string Reason,
    Guid SourceUserId,
    DateTimeOffset UpdatedAtUtc);

public sealed record AdminBalanceActivityEvent(
    string EventKind,
    Guid? UserId,
    string Currency,
    decimal Delta,
    decimal? NewBalance,
    string Reason,
    DateTimeOffset OccurredAtUtc);

public sealed record MoneyRequestUpdatedEvent(
    Guid RequestId,
    Guid RequesterUserId,
    Guid PayerUserId,
    string Currency,
    decimal Amount,
    string Status);

public sealed record DepositBalanceRequest(string Currency, decimal Amount, string? Description);
public sealed record DepositBalanceResult(string Currency, decimal NewBalance, TransactionEntity Transaction);
