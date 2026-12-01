using ChessBank.NotificationService.Data;
using ChessBank.NotificationService.Models;
using ChessBank.NotificationService.Services;
using ChessBank.Shared.Auth;
using ChessBank.Shared.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.NotificationService.Controllers;

[ApiController]
[Route("api/notifications")]
[Authorize]
public sealed class NotificationsController : ControllerBase
{
    private readonly NotificationsDbContext _db;
    private readonly INotificationProcessor _processor;

    public NotificationsController(NotificationsDbContext db, INotificationProcessor processor)
    {
        _db = db;
        _processor = processor;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<NotificationEntity>>> GetMine(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var list = await _db.Notifications.AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAtUtc)
            .Take(100)
            .ToListAsync(ct);
        return Ok(list);
    }

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var item = await _db.Notifications.FirstOrDefaultAsync(n => n.Id == id && n.UserId == userId, ct);
        if (item is null) return NotFound();

        item.IsRead = true;
        await _db.SaveChangesAsync(ct);
        return Ok(item);
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var unread = await _db.Notifications.Where(n => n.UserId == userId && !n.IsRead).ToListAsync(ct);
        foreach (var item in unread)
        {
            item.IsRead = true;
        }
        await _db.SaveChangesAsync(ct);
        return Ok(new { updated = unread.Count });
    }

    [HttpPost("send")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<NotificationEntity>> Send([FromBody] SendNotificationRequest request, CancellationToken ct)
    {
        var entity = await _processor.ProcessAsync(new NotificationDispatchEvent(
            request.UserId,
            request.RecipientEmail,
            request.Category,
            request.Title,
            request.Message,
            request.IsCritical), ct);
        return Ok(entity);
    }

    [HttpGet("admin/all")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<IEnumerable<NotificationEntity>>> GetAllAdmin(CancellationToken ct)
    {
        var list = await _db.Notifications.AsNoTracking()
            .OrderByDescending(n => n.CreatedAtUtc)
            .Take(200)
            .ToListAsync(ct);
        return Ok(list);
    }
}
