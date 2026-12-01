using System.ComponentModel.DataAnnotations;

namespace ChessBank.VerificationService.Models;

public sealed class VerificationRequestEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    [MaxLength(256)]
    public string UserEmail { get; set; } = string.Empty;
    [MaxLength(100)]
    public string FirstName { get; set; } = string.Empty;
    [MaxLength(100)]
    public string LastName { get; set; } = string.Empty;
    [MaxLength(32)]
    public string DateOfBirth { get; set; } = string.Empty;
    [MaxLength(256)]
    public string DocumentBlobName { get; set; } = string.Empty;
    [MaxLength(64)]
    public string DocumentContentType { get; set; } = "image/png";
    [MaxLength(256)]
    public string? SelfieBlobName { get; set; }
    [MaxLength(64)]
    public string? SelfieContentType { get; set; }
    [MaxLength(32)]
    public string Status { get; set; } = "Pending"; // Pending | Verified | Rejected
    public double ConfidenceScore { get; set; }
    [MaxLength(500)]
    public string ResultNotes { get; set; } = string.Empty;
    public string? AnalysisJson { get; set; }
    [MaxLength(100)]
    public string? ReviewedBy { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record ManualReviewRequest(bool Approved, string? Notes);

public sealed record DocumentAnalysisResult(
    bool Approved,
    string Status,
    double ConfidenceScore,
    string Reason,
    string AnalysisJson);
