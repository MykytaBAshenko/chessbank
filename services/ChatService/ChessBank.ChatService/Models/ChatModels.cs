using System.ComponentModel.DataAnnotations;
using ChessBank.Shared.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.ChatService.Models;

public sealed class ChatRoomEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(32)]
    public string RoomType { get; set; } = "Direct"; // Direct | Game | Support
    [MaxLength(120)]
    public string Name { get; set; } = string.Empty;
    public Guid? GameId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ChatRoomMemberEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RoomId { get; set; }
    public Guid UserId { get; set; }
    [MaxLength(64)]
    public string Username { get; set; } = string.Empty;
    public DateTimeOffset JoinedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ChatMessageEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RoomId { get; set; }
    public Guid SenderUserId { get; set; }
    [MaxLength(64)]
    public string SenderUsername { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public DateTimeOffset SentAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record CreateDirectRoomRequest(Guid TargetUserId, string? TargetUsername);
public sealed record SendChatMessageRequest(string Content);
public sealed record ChatRoomDto(
    Guid Id,
    string RoomType,
    string Name,
    Guid? GameId,
    DateTimeOffset CreatedAtUtc,
    List<ChatRoomMemberEntity> Members);

public sealed class ChatDbContext : DbContext
{
    public ChatDbContext(DbContextOptions<ChatDbContext> options) : base(options) { }

    public DbSet<ChatRoomEntity> Rooms => Set<ChatRoomEntity>();
    public DbSet<ChatRoomMemberEntity> Members => Set<ChatRoomMemberEntity>();
    public DbSet<ChatMessageEntity> Messages => Set<ChatMessageEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ChatRoomEntity>(e =>
        {
            e.ToTable("chat_rooms");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<ChatRoomMemberEntity>(e =>
        {
            e.ToTable("chat_room_members");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.RoomId, x.UserId }).IsUnique();
        });

        modelBuilder.Entity<ChatMessageEntity>(e =>
        {
            e.ToTable("chat_messages");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.RoomId, x.SentAtUtc });
        });
    }

    public const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS chat_rooms (
            "Id" uuid PRIMARY KEY,
            "RoomType" varchar(32) NOT NULL,
            "Name" varchar(120) NOT NULL DEFAULT '',
            "GameId" uuid NULL,
            "CreatedAtUtc" timestamptz NOT NULL DEFAULT now()
        );

        CREATE TABLE IF NOT EXISTS chat_room_members (
            "Id" uuid PRIMARY KEY,
            "RoomId" uuid NOT NULL,
            "UserId" uuid NOT NULL,
            "Username" varchar(64) NOT NULL DEFAULT '',
            "JoinedAtUtc" timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT uq_chat_room_member UNIQUE ("RoomId", "UserId")
        );

        CREATE TABLE IF NOT EXISTS chat_messages (
            "Id" uuid PRIMARY KEY,
            "RoomId" uuid NOT NULL,
            "SenderUserId" uuid NOT NULL,
            "SenderUsername" varchar(64) NOT NULL DEFAULT '',
            "Content" text NOT NULL,
            "SentAtUtc" timestamptz NOT NULL DEFAULT now()
        );

        CREATE INDEX IF NOT EXISTS ix_chat_messages_room_sent ON chat_messages ("RoomId", "SentAtUtc");
        """;
}

[Authorize]
public sealed class ChatHub : Hub
{
    private readonly ChatDbContext _db;

    public ChatHub(ChatDbContext db) => _db = db;

    public async Task JoinRoom(Guid roomId)
    {
        var userId = Context.User!.GetUserId();
        var isAdmin = Context.User!.IsInRole(ChessBankRoles.Admin);
        var isMember = await _db.Members.AnyAsync(m => m.RoomId == roomId && m.UserId == userId);
        if (!isMember && !isAdmin)
        {
            var room = await _db.Rooms.FirstOrDefaultAsync(r => r.Id == roomId);
            if (room?.RoomType == "Game")
            {
                _db.Members.Add(new ChatRoomMemberEntity
                {
                    RoomId = roomId,
                    UserId = userId,
                    Username = Context.User!.GetUsername()
                });
                await _db.SaveChangesAsync();
            }
            else
            {
                throw new HubException("Not a member of this chat room.");
            }
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, $"room-{roomId}");
    }

    public Task LeaveRoom(Guid roomId)
        => Groups.RemoveFromGroupAsync(Context.ConnectionId, $"room-{roomId}");

    public async Task SendMessage(Guid roomId, string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return;
        var userId = Context.User!.GetUserId();
        var username = Context.User!.GetUsername();
        var isAdmin = Context.User!.IsInRole(ChessBankRoles.Admin);

        var isMember = await _db.Members.AnyAsync(m => m.RoomId == roomId && m.UserId == userId);
        if (!isMember && !isAdmin)
            throw new HubException("Access denied to room.");

        var msg = new ChatMessageEntity
        {
            RoomId = roomId,
            SenderUserId = userId,
            SenderUsername = username,
            Content = content.Trim(),
            SentAtUtc = DateTimeOffset.UtcNow
        };
        _db.Messages.Add(msg);
        await _db.SaveChangesAsync();

        await Clients.Group($"room-{roomId}").SendAsync("ReceiveMessage", msg);
    }
}
