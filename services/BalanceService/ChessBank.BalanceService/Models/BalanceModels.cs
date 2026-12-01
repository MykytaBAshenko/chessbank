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

public sealed record TransferRequest(Guid ToUserId, string Currency, decimal Amount, string? Description);
public sealed record RedeemCheatcodeRequest(string Code);
public sealed record CreateMoneyRequestDto(Guid PayerUserId, string Currency, decimal Amount, string? Note);
public sealed record EscrowRequest(Guid UserId, Guid GameId, string Currency, decimal Amount, string? Reason);
public sealed record AdminAdjustBalanceRequest(Guid UserId, string Currency, decimal DeltaAmount, string Reason);
public sealed record CreateCheatcodeRequest(string Code, string Currency, decimal Amount);
public sealed record ToggleCheatcodeRequest(bool IsActive);
public sealed record QueuedResponse(Guid RequestId, string CorrelationId, string Status, string Message);

public sealed record BalanceSummaryDto(
    decimal TotalUsd,
    decimal TotalEur,
    int WalletCount,
    int TransactionCount,
    int ActiveCheatcodeCount);
