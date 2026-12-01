using ChessBank.Shared.Auth;
using ChessBank.Shared.Messaging;
using ChessBank.Shared.Web;
using ChessBank.VerificationService.Data;
using ChessBank.VerificationService.Models;
using ChessBank.VerificationService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.VerificationService.Controllers;

[ApiController]
[Route("api/verification")]
[Authorize]
public sealed class VerificationController : ControllerBase
{
    private readonly VerificationDbContext _db;
    private readonly IBlobStorageService _storage;
    private readonly IKafkaProducer _kafka;

    public VerificationController(
        VerificationDbContext db,
        IBlobStorageService storage,
        IKafkaProducer kafka)
    {
        _db = db;
        _storage = storage;
        _kafka = kafka;
    }

    [HttpPost("submit")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> Submit(
        [FromForm] IFormFile documentImage,
        [FromForm] IFormFile? selfieImage,
        [FromForm] string? firstName,
        [FromForm] string? lastName,
        [FromForm] string? dateOfBirth,
        CancellationToken ct)
    {
        if (documentImage is null || documentImage.Length == 0)
            return BadRequest(new { error = "Document image is required." });

        var userId = User.GetUserId();
        var email = User.GetEmail();
        var requestId = Guid.NewGuid();
        var correlationId = HttpContext.GetCorrelationId();

        byte[] docBytes;
        await using (var ms = new MemoryStream())
        {
            await documentImage.CopyToAsync(ms, ct);
            docBytes = ms.ToArray();
        }

        var docExt = Path.GetExtension(documentImage.FileName);
        if (string.IsNullOrWhiteSpace(docExt)) docExt = ".png";
        var docBlob = $"{userId}/{requestId}/document{docExt}";
        await _storage.UploadAsync(docBlob, docBytes, documentImage.ContentType ?? "image/png", ct);

        string? selfieBlob = null;
        string? selfieContentType = null;
        if (selfieImage is not null && selfieImage.Length > 0)
        {
            await using var ms = new MemoryStream();
            await selfieImage.CopyToAsync(ms, ct);
            var selfieExt = Path.GetExtension(selfieImage.FileName);
            if (string.IsNullOrWhiteSpace(selfieExt)) selfieExt = ".png";
            selfieBlob = $"{userId}/{requestId}/selfie{selfieExt}";
            selfieContentType = selfieImage.ContentType ?? "image/png";
            await _storage.UploadAsync(selfieBlob, ms.ToArray(), selfieContentType, ct);
        }

        var entity = new VerificationRequestEntity
        {
            Id = requestId,
            UserId = userId,
            UserEmail = email,
            FirstName = firstName ?? User.GetUsername(),
            LastName = lastName ?? string.Empty,
            DateOfBirth = dateOfBirth ?? string.Empty,
            DocumentBlobName = docBlob,
            DocumentContentType = documentImage.ContentType ?? "image/png",
            SelfieBlobName = selfieBlob,
            SelfieContentType = selfieContentType,
            Status = "Pending",
            ResultNotes = "Queued for AI document verification."
        };

        _db.VerificationRequests.Add(entity);
        await _db.SaveChangesAsync(ct);

        await _kafka.PublishAsync(KafkaTopics.VerificationRequested, userId.ToString(),
            new KafkaEventEnvelope<VerificationRequestedEvent>
            {
                CorrelationId = correlationId,
                EventType = nameof(VerificationRequestedEvent),
                SourceService = "verification-service",
                Payload = new VerificationRequestedEvent(
                    requestId, userId, docBlob, selfieBlob,
                    entity.FirstName, entity.LastName, entity.DateOfBirth)
            }, ct);

        return Accepted(new { requestId, correlationId, status = "Pending", request = entity });
    }

    [HttpGet("me")]
    public async Task<ActionResult<IEnumerable<VerificationRequestEntity>>> GetMine(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var list = await _db.VerificationRequests.AsNoTracking()
            .Where(r => r.UserId == userId)
            .OrderByDescending(r => r.CreatedAtUtc)
            .ToListAsync(ct);
        return Ok(list);
    }

    [HttpGet("requests")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<IEnumerable<VerificationRequestEntity>>> GetAll(CancellationToken ct)
    {
        var list = await _db.VerificationRequests.AsNoTracking()
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(200)
            .ToListAsync(ct);
        return Ok(list);
    }

    [HttpGet("requests/{id:guid}/blob/{kind}")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<IActionResult> GetBlob(Guid id, string kind, CancellationToken ct)
    {
        var entity = await _db.VerificationRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
        if (entity is null) return NotFound();

        var blobName = string.Equals(kind, "selfie", StringComparison.OrdinalIgnoreCase)
            ? entity.SelfieBlobName
            : entity.DocumentBlobName;
        var contentType = string.Equals(kind, "selfie", StringComparison.OrdinalIgnoreCase)
            ? (entity.SelfieContentType ?? "image/png")
            : entity.DocumentContentType;

        if (string.IsNullOrWhiteSpace(blobName)) return NotFound();

        var bytes = await _storage.DownloadAsync(blobName, ct);
        return File(bytes, contentType);
    }

    [HttpPost("requests/{id:guid}/review")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<VerificationRequestEntity>> Review(
        Guid id,
        [FromBody] ManualReviewRequest review,
        CancellationToken ct)
    {
        var entity = await _db.VerificationRequests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (entity is null) return NotFound();

        var reviewer = User.GetUsername();
        entity.Status = review.Approved ? "Verified" : "Rejected";
        entity.ResultNotes = string.IsNullOrWhiteSpace(review.Notes)
            ? (review.Approved ? "Manually approved by admin." : "Manually rejected by admin.")
            : review.Notes;
        entity.ReviewedBy = reviewer;
        entity.ConfidenceScore = review.Approved ? 1.0 : 0.0;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await _db.SaveChangesAsync(ct);

        var correlationId = HttpContext.GetCorrelationId();
        await _kafka.PublishAsync(KafkaTopics.VerificationCompleted, entity.UserId.ToString(),
            new KafkaEventEnvelope<VerificationCompletedEvent>
            {
                CorrelationId = correlationId,
                EventType = nameof(VerificationCompletedEvent),
                SourceService = "verification-service",
                Payload = new VerificationCompletedEvent(
                    entity.Id, entity.UserId, review.Approved, entity.Status, entity.ResultNotes, entity.ConfidenceScore, reviewer)
            }, ct);

        await _kafka.PublishAsync(KafkaTopics.NotificationDispatch, entity.UserId.ToString(),
            new KafkaEventEnvelope<NotificationDispatchEvent>
            {
                CorrelationId = correlationId,
                EventType = nameof(NotificationDispatchEvent),
                SourceService = "verification-service",
                Payload = new NotificationDispatchEvent(
                    entity.UserId, entity.UserEmail, "Verification",
                    $"Identity Verification {entity.Status}", entity.ResultNotes, IsCritical: true)
            }, ct);

        return Ok(entity);
    }
}
