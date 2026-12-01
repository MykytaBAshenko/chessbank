namespace ChessBank.Shared.Messaging;

public static class KafkaTopics
{
    public const string UserRegistered = "user.registered";
    public const string VerificationRequested = "verification.requested";
    public const string VerificationCompleted = "verification.completed";
    public const string BalanceTransactionRequested = "balance.transaction.requested";
    public const string BalanceUpdated = "balance.updated";
    public const string ChessGameCompleted = "chess.game.completed";
    public const string NotificationDispatch = "notification.dispatch";

    public static string Dlq(string topic) => $"{topic}.dlq";
}
