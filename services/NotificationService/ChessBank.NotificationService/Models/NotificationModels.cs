using System.ComponentModel.DataAnnotations;

namespace ChessBank.NotificationService.Models;

public sealed class NotificationEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    [MaxLength(256)]
    public string? RecipientEmail { get; set; }
    [MaxLength(64)]
    public string Category { get; set; } = "System";
    [MaxLength(200)]
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public bool IsCritical { get; set; }
    public bool IsRead { get; set; }
    public bool EmailSent { get; set; }
    [MaxLength(500)]
    public string? EmailError { get; set; }
    public string? MetadataJson { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record SendNotificationRequest(
    Guid UserId,
    string? RecipientEmail,
    string Category,
    string Title,
    string Message,
    bool IsCritical);
