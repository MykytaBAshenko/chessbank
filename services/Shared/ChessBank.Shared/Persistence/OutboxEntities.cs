using System.ComponentModel.DataAnnotations;

namespace ChessBank.Shared.Persistence;

public sealed class OutboxMessage
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Topic { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ProcessedAtUtc { get; set; }
    public string? Error { get; set; }
}

public sealed class ProcessedEvent
{
    [Key]
    public Guid EventId { get; set; }
    public string ConsumerGroup { get; set; } = string.Empty;
    public DateTimeOffset ProcessedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
