using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using ChessBank.Shared.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.FriendshipService.Models;

public sealed class FriendshipEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RequesterId { get; set; }
    public Guid AddresseeId { get; set; }
    [MaxLength(32)]
    public string Status { get; set; } = "Pending"; // Pending | Accepted | Declined
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record SendFriendRequestDto(Guid AddresseeId);

public sealed record FriendViewDto(
    Guid FriendshipId,
    Guid FriendUserId,
    string Status,
    bool IsOnline,
    DateTimeOffset CreatedAtUtc);

public sealed class FriendshipDbContext : DbContext
{
    public FriendshipDbContext(DbContextOptions<FriendshipDbContext> options) : base(options) { }
    public DbSet<FriendshipEntity> Friendships => Set<FriendshipEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FriendshipEntity>(e =>
        {
            e.ToTable("friendships");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.RequesterId, x.AddresseeId }).IsUnique();
        });
    }

    public const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS friendships (
            "Id" uuid PRIMARY KEY,
            "RequesterId" uuid NOT NULL,
            "AddresseeId" uuid NOT NULL,
            "Status" varchar(32) NOT NULL DEFAULT 'Pending',
            "CreatedAtUtc" timestamptz NOT NULL DEFAULT now(),
            "UpdatedAtUtc" timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT uq_friendship_pair UNIQUE ("RequesterId", "AddresseeId")
        );
        """;
}

public sealed class PresenceTracker
{
    private readonly ConcurrentDictionary<Guid, HashSet<string>> _connections = new();

    public bool UserConnected(Guid userId, string connectionId)
    {
        var first = false;
        _connections.AddOrUpdate(userId,
            _ => { first = true; return new HashSet<string> { connectionId }; },
            (_, set) => { lock (set) { first = set.Count == 0; set.Add(connectionId); } return set; });
        return first;
    }

    public bool UserDisconnected(Guid userId, string connectionId)
    {
        if (!_connections.TryGetValue(userId, out var set)) return false;
        var wentOffline = false;
        lock (set)
        {
            set.Remove(connectionId);
            if (set.Count == 0)
            {
                _connections.TryRemove(userId, out _);
                wentOffline = true;
            }
        }
        return wentOffline;
    }

    public bool IsOnline(Guid userId) => _connections.ContainsKey(userId);
    public IReadOnlyCollection<Guid> GetOnlineUsers() => _connections.Keys.ToList();
}

[Authorize]
public sealed class PresenceHub : Hub
{
    private readonly PresenceTracker _tracker;

    public PresenceHub(PresenceTracker tracker) => _tracker = tracker;

    public override async Task OnConnectedAsync()
    {
        if (Context.User?.Identity?.IsAuthenticated == true)
        {
            var userId = Context.User.GetUserId();
            var becameOnline = _tracker.UserConnected(userId, Context.ConnectionId);
            if (becameOnline)
            {
                await Clients.All.SendAsync("PresenceChanged", new { userId, isOnline = true });
            }
        }
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.User?.Identity?.IsAuthenticated == true)
        {
            var userId = Context.User.GetUserId();
            var wentOffline = _tracker.UserDisconnected(userId, Context.ConnectionId);
            if (wentOffline)
            {
                await Clients.All.SendAsync("PresenceChanged", new { userId, isOnline = false });
            }
        }
        await base.OnDisconnectedAsync(exception);
    }
}
