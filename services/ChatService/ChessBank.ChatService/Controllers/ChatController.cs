using ChessBank.ChatService.Models;
using ChessBank.Shared.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.ChatService.Controllers;

[ApiController]
[Route("api/chat")]
[Authorize]
public sealed class ChatController : ControllerBase
{
    private readonly ChatDbContext _db;
    private readonly IHubContext<ChatHub> _hub;

    public ChatController(ChatDbContext db, IHubContext<ChatHub> hub)
    {
        _db = db;
        _hub = hub;
    }

    [HttpGet("rooms")]
    public async Task<ActionResult<IEnumerable<ChatRoomDto>>> GetMyRooms(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var roomIds = await _db.Members.AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => m.RoomId)
            .ToListAsync(ct);

        var rooms = await _db.Rooms.AsNoTracking()
            .Where(r => roomIds.Contains(r.Id))
            .OrderByDescending(r => r.CreatedAtUtc)
            .ToListAsync(ct);

        var allMembers = await _db.Members.AsNoTracking()
            .Where(m => roomIds.Contains(m.RoomId))
            .ToListAsync(ct);

        var result = rooms.Select(r => new ChatRoomDto(
            r.Id, r.RoomType, r.Name, r.GameId, r.CreatedAtUtc,
            allMembers.Where(m => m.RoomId == r.Id).ToList()));

        return Ok(result);
    }

    [HttpPost("rooms/direct")]
    public async Task<ActionResult<ChatRoomDto>> GetOrCreateDirectRoom(
        [FromBody] CreateDirectRoomRequest req,
        CancellationToken ct)
    {
        var userId = User.GetUserId();
        var username = User.GetUsername();
        if (req.TargetUserId == Guid.Empty || req.TargetUserId == userId)
            return BadRequest(new { error = "Valid target user required." });

        var myRoomIds = await _db.Members.Where(m => m.UserId == userId).Select(m => m.RoomId).ToListAsync(ct);
        var sharedRoomId = await _db.Members
            .Where(m => myRoomIds.Contains(m.RoomId) && m.UserId == req.TargetUserId)
            .Join(_db.Rooms.Where(r => r.RoomType == "Direct"), m => m.RoomId, r => r.Id, (m, r) => r.Id)
            .FirstOrDefaultAsync(ct);

        if (sharedRoomId != Guid.Empty)
        {
            return Ok(await LoadRoomDtoAsync(sharedRoomId, ct));
        }

        var room = new ChatRoomEntity
        {
            RoomType = "Direct",
            Name = $"Direct: {username} & {req.TargetUsername ?? req.TargetUserId.ToString()[..8]}"
        };
        _db.Rooms.Add(room);
        _db.Members.Add(new ChatRoomMemberEntity { RoomId = room.Id, UserId = userId, Username = username });
        _db.Members.Add(new ChatRoomMemberEntity
        {
            RoomId = room.Id,
            UserId = req.TargetUserId,
            Username = req.TargetUsername ?? req.TargetUserId.ToString()[..8]
        });
        await _db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(GetMyRooms), null, await LoadRoomDtoAsync(room.Id, ct));
    }

    [HttpPost("rooms/support")]
    public async Task<ActionResult<ChatRoomDto>> GetOrCreateSupportRoom(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var username = User.GetUsername();

        var existingId = await _db.Members
            .Where(m => m.UserId == userId)
            .Join(_db.Rooms.Where(r => r.RoomType == "Support"), m => m.RoomId, r => r.Id, (m, r) => r.Id)
            .FirstOrDefaultAsync(ct);

        if (existingId != Guid.Empty)
        {
            return Ok(await LoadRoomDtoAsync(existingId, ct));
        }

        var room = new ChatRoomEntity
        {
            RoomType = "Support",
            Name = $"Support: {username}"
        };
        _db.Rooms.Add(room);
        _db.Members.Add(new ChatRoomMemberEntity { RoomId = room.Id, UserId = userId, Username = username });
        await _db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(GetMyRooms), null, await LoadRoomDtoAsync(room.Id, ct));
    }

    [HttpPost("rooms/game/{gameId:guid}")]
    public async Task<ActionResult<ChatRoomDto>> GetOrCreateGameRoom(Guid gameId, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var username = User.GetUsername();

        var room = await _db.Rooms.FirstOrDefaultAsync(r => r.RoomType == "Game" && r.GameId == gameId, ct);
        if (room is null)
        {
            room = new ChatRoomEntity
            {
                RoomType = "Game",
                GameId = gameId,
                Name = $"Game #{gameId.ToString()[..8]}"
            };
            _db.Rooms.Add(room);
            await _db.SaveChangesAsync(ct);
        }

        if (!await _db.Members.AnyAsync(m => m.RoomId == room.Id && m.UserId == userId, ct))
        {
            _db.Members.Add(new ChatRoomMemberEntity { RoomId = room.Id, UserId = userId, Username = username });
            await _db.SaveChangesAsync(ct);
        }

        return Ok(await LoadRoomDtoAsync(room.Id, ct));
    }

    [HttpGet("rooms/{roomId:guid}/messages")]
    public async Task<ActionResult<IEnumerable<ChatMessageEntity>>> GetMessages(Guid roomId, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var isAdmin = User.IsInRole(ChessBankRoles.Admin);
        var room = await _db.Rooms.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roomId, ct);
        if (room is null) return NotFound();

        var isMember = await _db.Members.AnyAsync(m => m.RoomId == roomId && m.UserId == userId, ct);
        if (!isMember && !isAdmin && room.RoomType != "Game")
            return Forbid();

        var messages = await _db.Messages.AsNoTracking()
            .Where(m => m.RoomId == roomId)
            .OrderBy(m => m.SentAtUtc)
            .Take(200)
            .ToListAsync(ct);
        return Ok(messages);
    }

    [HttpPost("rooms/{roomId:guid}/messages")]
    public async Task<ActionResult<ChatMessageEntity>> PostMessage(
        Guid roomId,
        [FromBody] SendChatMessageRequest req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Content))
            return BadRequest(new { error = "Message cannot be empty." });

        var userId = User.GetUserId();
        var username = User.GetUsername();
        var isAdmin = User.IsInRole(ChessBankRoles.Admin);

        var room = await _db.Rooms.FirstOrDefaultAsync(r => r.Id == roomId, ct);
        if (room is null) return NotFound();

        var isMember = await _db.Members.AnyAsync(m => m.RoomId == roomId && m.UserId == userId, ct);
        if (!isMember && !isAdmin)
        {
            if (room.RoomType == "Game")
            {
                _db.Members.Add(new ChatRoomMemberEntity { RoomId = roomId, UserId = userId, Username = username });
            }
            else
            {
                return Forbid();
            }
        }

        var msg = new ChatMessageEntity
        {
            RoomId = roomId,
            SenderUserId = userId,
            SenderUsername = username,
            Content = req.Content.Trim(),
            SentAtUtc = DateTimeOffset.UtcNow
        };
        _db.Messages.Add(msg);
        await _db.SaveChangesAsync(ct);

        await _hub.Clients.Group($"room-{roomId}").SendAsync("ReceiveMessage", msg, ct);
        return CreatedAtAction(nameof(GetMessages), new { roomId }, msg);
    }

    [HttpGet("admin/rooms")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<IEnumerable<ChatRoomDto>>> GetAllRoomsAdmin(CancellationToken ct)
    {
        var rooms = await _db.Rooms.AsNoTracking().OrderByDescending(r => r.CreatedAtUtc).ToListAsync(ct);
        var members = await _db.Members.AsNoTracking().ToListAsync(ct);
        var result = rooms.Select(r => new ChatRoomDto(
            r.Id, r.RoomType, r.Name, r.GameId, r.CreatedAtUtc,
            members.Where(m => m.RoomId == r.Id).ToList()));
        return Ok(result);
    }

    [HttpGet("admin/rooms/{roomId:guid}/messages")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<IEnumerable<ChatMessageEntity>>> GetRoomMessagesAdmin(Guid roomId, CancellationToken ct)
    {
        var messages = await _db.Messages.AsNoTracking()
            .Where(m => m.RoomId == roomId)
            .OrderBy(m => m.SentAtUtc)
            .Take(300)
            .ToListAsync(ct);
        return Ok(messages);
    }

    [HttpPost("admin/rooms/{roomId:guid}/messages")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public Task<ActionResult<ChatMessageEntity>> PostAdminMessage(
        Guid roomId,
        [FromBody] SendChatMessageRequest req,
        CancellationToken ct)
        => PostMessage(roomId, req, ct);

    private async Task<ChatRoomDto> LoadRoomDtoAsync(Guid roomId, CancellationToken ct)
    {
        var r = await _db.Rooms.AsNoTracking().FirstAsync(x => x.Id == roomId, ct);
        var members = await _db.Members.AsNoTracking().Where(m => m.RoomId == roomId).ToListAsync(ct);
        return new ChatRoomDto(r.Id, r.RoomType, r.Name, r.GameId, r.CreatedAtUtc, members);
    }
}
