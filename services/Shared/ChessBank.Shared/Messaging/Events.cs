namespace ChessBank.Shared.Messaging;

public sealed record UserRegisteredEvent(
    Guid UserId,
    string Username,
    string Email,
    string FirstName,
    string LastName,
    string Role,
    bool IsVerified);

public sealed record VerificationRequestedEvent(
    Guid RequestId,
    Guid UserId,
    string DocumentBlobName,
    string? SelfieBlobName,
    string FirstName,
    string LastName,
    string DateOfBirth);

public sealed record VerificationCompletedEvent(
    Guid RequestId,
    Guid UserId,
    bool Approved,
    string Status,
    string Reason,
    double ConfidenceScore,
    string? ReviewedBy);

public sealed record BalanceTransactionRequestedEvent(
    Guid RequestId,
    string TransactionType, // Transfer | Cheatcode | AdminAdjust
    Guid FromUserId,
    Guid? ToUserId,
    string Currency,        // USD | EUR
    decimal Amount,
    string? Cheatcode,
    string Description,
    string? TargetCurrency = null);

public sealed record BalanceUpdatedEvent(
    Guid UserId,
    string Currency,
    decimal NewBalance,
    Guid TransactionId,
    string TransactionType,
    decimal Delta);

public sealed record ChessGameCompletedEvent(
    Guid GameId,
    Guid WhiteUserId,
    Guid BlackUserId,
    Guid? WinnerUserId,
    bool IsDraw,
    string Currency,
    decimal StakeAmount,
    string ResultReason);

public sealed record NotificationDispatchEvent(
    Guid UserId,
    string? RecipientEmail,
    string Category,
    string Title,
    string Message,
    bool IsCritical,
    string? MetadataJson = null);
