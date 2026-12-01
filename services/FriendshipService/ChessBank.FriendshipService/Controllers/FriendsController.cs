using ChessBank.FriendshipService.Models;
using ChessBank.Shared.Auth;
using ChessBank.Shared.Messaging;
using ChessBank.Shared.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.FriendshipService.Controllers;

[ApiController]
[Route("api/friends")]
[Authorize]
public sealed class FriendsController : ControllerBase
{
    private readonly FriendshipDbContext _db;
    private readonly PresenceTracker _presence;
    private readonly IKafkaProducer _kafka;

    public FriendsController(FriendshipDbContext db, PresenceTracker presence, IKafkaProducer kafka)
    {
        _db = db;
        _presence = presence;
        _kafka = kafka;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<FriendViewDto>>> GetFriends(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var list = await _db.Friendships.AsNoTracking()
            .Where(f => f.Status == "Accepted" && (f.RequesterId == userId || f.AddresseeId == userId))
            .OrderByDescending(f => f.UpdatedAtUtc)
            .ToListAsync(ct);

        var result = list.Select(f =>
        {
            var friendId = f.RequesterId == userId ? f.AddresseeId : f.RequesterId;
            return new FriendViewDto(f.Id, friendId, f.Status, _presence.IsOnline(friendId), f.CreatedAtUtc);
        });
        return Ok(result);
    }

    [HttpGet("requests")]
    public async Task<ActionResult<IEnumerable<FriendshipEntity>>> GetPendingRequests(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var list = await _db.Friendships.AsNoTracking()
            .Where(f => f.Status == "Pending" && (f.RequesterId == userId || f.AddresseeId == userId))
            .OrderByDescending(f => f.CreatedAtUtc)
            .ToListAsync(ct);
        return Ok(list);
    }

    [HttpPost("request")]
    public async Task<ActionResult<FriendshipEntity>> SendRequest([FromBody] SendFriendRequestDto dto, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (dto.AddresseeId == Guid.Empty || dto.AddresseeId == userId)
            return BadRequest(new { error = "Invalid friend target." });

        var existing = await _db.Friendships.FirstOrDefaultAsync(f =>
            (f.RequesterId == userId && f.AddresseeId == dto.AddresseeId) ||
            (f.RequesterId == dto.AddresseeId && f.AddresseeId == userId), ct);

        if (existing is not null)
        {
            if (existing.Status == "Accepted")
                return Conflict(new { error = "You are already friends." });
            if (existing.Status == "Pending")
                return Conflict(new { error = "A pending friend request already exists." });

            existing.RequesterId = userId;
            existing.AddresseeId = dto.AddresseeId;
            existing.Status = "Pending";
            existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            return Ok(existing);
        }

        var entity = new FriendshipEntity
        {
            RequesterId = userId,
            AddresseeId = dto.AddresseeId,
            Status = "Pending"
        };
        _db.Friendships.Add(entity);
        await _db.SaveChangesAsync(ct);

        await _kafka.PublishAsync(KafkaTopics.NotificationDispatch, dto.AddresseeId.ToString(),
            new KafkaEventEnvelope<NotificationDispatchEvent>
            {
                CorrelationId = HttpContext.GetCorrelationId(),
                EventType = nameof(NotificationDispatchEvent),
                SourceService = "friendship-service",
                Payload = new NotificationDispatchEvent(
                    dto.AddresseeId, null, "Social",
                    "New Friend Request",
                    $"{User.GetUsername()} sent you a friend request.",
                    IsCritical: false)
            }, ct);

        return CreatedAtAction(nameof(GetPendingRequests), null, entity);
    }

    [HttpPost("{id:guid}/accept")]
    public async Task<ActionResult<FriendshipEntity>> Accept(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var entity = await _db.Friendships.FirstOrDefaultAsync(f => f.Id == id && f.AddresseeId == userId, ct);
        if (entity is null) return NotFound();
        if (entity.Status != "Pending") return BadRequest(new { error = "Request is not pending." });

        entity.Status = "Accepted";
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        await _kafka.PublishAsync(KafkaTopics.NotificationDispatch, entity.RequesterId.ToString(),
            new KafkaEventEnvelope<NotificationDispatchEvent>
            {
                CorrelationId = HttpContext.GetCorrelationId(),
                EventType = nameof(NotificationDispatchEvent),
                SourceService = "friendship-service",
                Payload = new NotificationDispatchEvent(
                    entity.RequesterId, null, "Social",
                    "Friend Request Accepted",
                    $"{User.GetUsername()} accepted your friend request.",
                    IsCritical: false)
            }, ct);

        return Ok(entity);
    }

    [HttpPost("{id:guid}/decline")]
    public async Task<ActionResult<FriendshipEntity>> Decline(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var entity = await _db.Friendships.FirstOrDefaultAsync(f => f.Id == id && f.AddresseeId == userId, ct);
        if (entity is null) return NotFound();

        entity.Status = "Declined";
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Ok(entity);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Remove(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var entity = await _db.Friendships.FirstOrDefaultAsync(
            f => f.Id == id && (f.RequesterId == userId || f.AddresseeId == userId), ct);
        if (entity is null) return NotFound();

        _db.Friendships.Remove(entity);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("online")]
    public ActionResult<IEnumerable<Guid>> GetOnline() => Ok(_presence.GetOnlineUsers());

    [HttpGet("admin/all")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<IEnumerable<FriendshipEntity>>> GetAllAdmin(CancellationToken ct)
    {
        var list = await _db.Friendships.AsNoTracking().OrderByDescending(f => f.CreatedAtUtc).ToListAsync(ct);
        return Ok(list);
    }
}
