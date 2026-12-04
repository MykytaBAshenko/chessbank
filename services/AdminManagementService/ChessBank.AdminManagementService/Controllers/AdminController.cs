using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ChessBank.AdminManagementService.Models;
using ChessBank.Shared.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.AdminManagementService.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Roles = ChessBankRoles.Admin)]
public sealed class AdminController : ControllerBase
{
    private readonly AdminDbContext _db;
    private readonly IHttpClientFactory _httpFactory;
    private readonly IHubContext<AdminHub> _hub;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public AdminController(AdminDbContext db, IHttpClientFactory httpFactory, IHubContext<AdminHub> hub)
    {
        _db = db;
        _httpFactory = httpFactory;
        _hub = hub;
    }

    private string BearerToken()
    {
        var auth = Request.Headers.Authorization.FirstOrDefault() ?? string.Empty;
        return auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..] : auth;
    }

    private async Task<JsonElement?> GetJsonAsync(string clientName, string path, CancellationToken ct)
    {
        try
        {
            var client = _httpFactory.CreateClient(clientName);
            using var req = new HttpRequestMessage(HttpMethod.Get, path);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", BearerToken());
            var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var str = await resp.Content.ReadAsStringAsync(ct);
            return JsonSerializer.Deserialize<JsonElement>(str, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private async Task<IActionResult> ProxyJsonAsync(
        string clientName,
        HttpMethod method,
        string path,
        object? body,
        CancellationToken ct)
    {
        var client = _httpFactory.CreateClient(clientName);
        using var req = new HttpRequestMessage(method, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", BearerToken());
        if (body is not null)
        {
            req.Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json");
        }
        var resp = await client.SendAsync(req, ct);
        var content = await resp.Content.ReadAsStringAsync(ct);
        return new ContentResult
        {
            StatusCode = (int)resp.StatusCode,
            Content = content,
            ContentType = "application/json"
        };
    }

    private async Task RecordAuditAsync(string action, string targetType, string targetId, string details, CancellationToken ct)
    {
        var entry = new AdminAuditLogEntity
        {
            AdminUserId = User.GetUserId(),
            AdminUsername = User.GetUsername(),
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Details = details,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        _db.AuditLogs.Add(entry);
        await _db.SaveChangesAsync(ct);
        await _hub.Clients.All.SendAsync("AuditEvent", entry, ct);
    }

    [HttpGet("dashboard")]
    public async Task<IActionResult> GetDashboard(CancellationToken ct)
    {
        var usersTask = GetJsonAsync("UserService", "/api/users", ct);
        var onlineTask = GetJsonAsync("FriendshipService", "/api/friends/online", ct);
        var balanceSummaryTask = GetJsonAsync("BalanceService", "/api/balance/admin/summary", ct);
        var verificationsTask = GetJsonAsync("VerificationService", "/api/verification/requests", ct);
        var chessGamesTask = GetJsonAsync("ChessService", "/api/chess/admin/games", ct);
        var notificationsTask = GetJsonAsync("NotificationService", "/api/notifications/admin/all", ct);

        await Task.WhenAll(usersTask, onlineTask, balanceSummaryTask, verificationsTask, chessGamesTask, notificationsTask);

        var users = usersTask.Result;
        var online = onlineTask.Result;
        var verifications = verificationsTask.Result;
        var games = chessGamesTask.Result;
        var notifications = notificationsTask.Result;

        var totalUsers = users?.ValueKind == JsonValueKind.Array ? users.Value.GetArrayLength() : 0;
        var onlineUsers = online?.ValueKind == JsonValueKind.Array ? online.Value.GetArrayLength() : 0;
        var pendingVerifications = verifications?.ValueKind == JsonValueKind.Array
            ? verifications.Value.EnumerateArray().Count(v => v.TryGetProperty("status", out var s) && s.GetString() == "Pending")
            : 0;
        var activeGames = games?.ValueKind == JsonValueKind.Array
            ? games.Value.EnumerateArray().Count(g => g.TryGetProperty("status", out var s) && s.GetString() is "Active" or "Waiting" or "Paused")
            : 0;
        var failedEmails = notifications?.ValueKind == JsonValueKind.Array
            ? notifications.Value.EnumerateArray().Count(n => n.TryGetProperty("emailError", out var e) && e.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(e.GetString()))
            : 0;

        var recentAudit = await _db.AuditLogs.AsNoTracking()
            .OrderByDescending(a => a.CreatedAtUtc)
            .Take(20)
            .ToListAsync(ct);

        return Ok(new
        {
            totalUsers,
            onlineUsers,
            pendingVerifications,
            activeGames,
            failedEmails,
            balanceSummary = balanceSummaryTask.Result,
            recentAudit
        });
    }

    [HttpGet("users")]
    public Task<IActionResult> GetUsers([FromQuery] string? q, CancellationToken ct)
    {
        var qs = string.IsNullOrWhiteSpace(q) ? string.Empty : $"?q={Uri.EscapeDataString(q)}";
        return ProxyJsonAsync("UserService", HttpMethod.Get, $"/api/users{qs}", null, ct);
    }

    [HttpGet("users/{id:guid}/overview")]
    public async Task<IActionResult> GetUserOverview(Guid id, CancellationToken ct)
    {
        var userTask = GetJsonAsync("UserService", $"/api/users/{id}", ct);
        var balancesTask = GetJsonAsync("BalanceService", $"/api/balance/user/{id}", ct);
        var txTask = GetJsonAsync("BalanceService", "/api/balance/admin/transactions", ct);
        var friendsTask = GetJsonAsync("FriendshipService", "/api/friends/admin/all", ct);

        await Task.WhenAll(userTask, balancesTask, txTask, friendsTask);

        var userTxs = txTask.Result?.ValueKind == JsonValueKind.Array
            ? txTask.Result.Value.EnumerateArray()
                .Where(t => (t.TryGetProperty("fromUserId", out var f) && f.GetString() == id.ToString()) ||
                            (t.TryGetProperty("toUserId", out var to) && to.ValueKind == JsonValueKind.String && to.GetString() == id.ToString()))
                .Take(30)
                .ToList()
            : new List<JsonElement>();

        var userFriends = friendsTask.Result?.ValueKind == JsonValueKind.Array
            ? friendsTask.Result.Value.EnumerateArray()
                .Where(f => (f.TryGetProperty("requesterId", out var r) && r.GetString() == id.ToString()) ||
                            (f.TryGetProperty("addresseeId", out var a) && a.GetString() == id.ToString()))
                .ToList()
            : new List<JsonElement>();

        return Ok(new
        {
            user = userTask.Result,
            balances = balancesTask.Result,
            transactions = userTxs,
            friendships = userFriends
        });
    }

    [HttpPatch("users/{id:guid}/status")]
    public async Task<IActionResult> UpdateUserStatus(Guid id, [FromBody] JsonElement body, CancellationToken ct)
    {
        var res = await ProxyJsonAsync("UserService", HttpMethod.Patch, $"/api/users/{id}/status", body, ct);
        await RecordAuditAsync("UserStatusChanged", "User", id.ToString(), body.GetRawText(), ct);
        return res;
    }

    [HttpGet("transactions")]
    public Task<IActionResult> GetTransactions(CancellationToken ct)
        => ProxyJsonAsync("BalanceService", HttpMethod.Get, "/api/balance/admin/transactions", null, ct);

    [HttpGet("treasury")]
    public Task<IActionResult> GetTreasury(CancellationToken ct)
        => ProxyJsonAsync("BalanceService", HttpMethod.Get, "/api/balance/admin/treasury", null, ct);

    [HttpGet("fx-rate")]
    public Task<IActionResult> GetFxRate(CancellationToken ct)
        => ProxyJsonAsync("BalanceService", HttpMethod.Get, "/api/balance/fx-rate", null, ct);

    [HttpPost("fx-rate/refresh")]
    public async Task<IActionResult> RefreshFxRate(CancellationToken ct)
    {
        var res = await ProxyJsonAsync("BalanceService", HttpMethod.Post, "/api/balance/admin/fx-rate/refresh", new { }, ct);
        await RecordAuditAsync("FxRateRefreshed", "FxRate", "EUR/USD", "Refreshed live market FX rate", ct);
        return res;
    }

    [HttpPut("fx-rate")]
    public async Task<IActionResult> UpdateFxRate([FromBody] JsonElement body, CancellationToken ct)
    {
        var res = await ProxyJsonAsync("BalanceService", HttpMethod.Put, "/api/balance/admin/fx-rate", body, ct);
        await RecordAuditAsync("FxRateUpdated", "FxRate", "EUR/USD", body.GetRawText(), ct);
        return res;
    }

    [HttpPost("balances/adjust")]
    public async Task<IActionResult> AdjustBalance([FromBody] JsonElement body, CancellationToken ct)
    {
        var res = await ProxyJsonAsync("BalanceService", HttpMethod.Post, "/api/balance/admin/adjust", body, ct);
        var targetId = body.TryGetProperty("userId", out var u) ? u.ToString() : string.Empty;
        await RecordAuditAsync("BalanceAdjusted", "Balance", targetId, body.GetRawText(), ct);
        return res;
    }

    [HttpGet("cheatcodes")]
    public Task<IActionResult> GetCheatcodes(CancellationToken ct)
        => ProxyJsonAsync("BalanceService", HttpMethod.Get, "/api/balance/cheatcodes", null, ct);

    [HttpPost("cheatcodes")]
    public async Task<IActionResult> CreateCheatcode([FromBody] JsonElement body, CancellationToken ct)
    {
        var res = await ProxyJsonAsync("BalanceService", HttpMethod.Post, "/api/balance/cheatcodes", body, ct);
        var code = body.TryGetProperty("code", out var c) ? c.ToString() : string.Empty;
        await RecordAuditAsync("CheatcodeCreated", "Cheatcode", code, body.GetRawText(), ct);
        return res;
    }

    [HttpPatch("cheatcodes/{id:guid}")]
    public async Task<IActionResult> ToggleCheatcode(Guid id, [FromBody] JsonElement body, CancellationToken ct)
    {
        var res = await ProxyJsonAsync("BalanceService", HttpMethod.Patch, $"/api/balance/cheatcodes/{id}", body, ct);
        await RecordAuditAsync("CheatcodeToggled", "Cheatcode", id.ToString(), body.GetRawText(), ct);
        return res;
    }

    [HttpGet("verifications")]
    public Task<IActionResult> GetVerifications(CancellationToken ct)
        => ProxyJsonAsync("VerificationService", HttpMethod.Get, "/api/verification/requests", null, ct);

    [HttpGet("verifications/{id:guid}/blob/{kind}")]
    public async Task<IActionResult> GetVerificationBlob(Guid id, string kind, CancellationToken ct)
    {
        var client = _httpFactory.CreateClient("VerificationService");
        using var req = new HttpRequestMessage(HttpMethod.Get, $"/api/verification/requests/{id}/blob/{kind}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", BearerToken());
        var resp = await client.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return StatusCode((int)resp.StatusCode);

        var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
        var contentType = resp.Content.Headers.ContentType?.ToString() ?? "image/png";
        return File(bytes, contentType);
    }

    [HttpPost("verifications/{id:guid}/review")]
    public async Task<IActionResult> ReviewVerification(Guid id, [FromBody] JsonElement body, CancellationToken ct)
    {
        var res = await ProxyJsonAsync("VerificationService", HttpMethod.Post, $"/api/verification/requests/{id}/review", body, ct);
        await RecordAuditAsync("VerificationReviewed", "Verification", id.ToString(), body.GetRawText(), ct);
        return res;
    }

    [HttpGet("chats")]
    public Task<IActionResult> GetChats(CancellationToken ct)
        => ProxyJsonAsync("ChatService", HttpMethod.Get, "/api/chat/admin/rooms", null, ct);

    [HttpGet("chats/{roomId:guid}/messages")]
    public Task<IActionResult> GetChatMessages(Guid roomId, CancellationToken ct)
        => ProxyJsonAsync("ChatService", HttpMethod.Get, $"/api/chat/admin/rooms/{roomId}/messages", null, ct);

    [HttpPost("chats/{roomId:guid}/messages")]
    public async Task<IActionResult> SendChatMessage(Guid roomId, [FromBody] JsonElement body, CancellationToken ct)
    {
        var res = await ProxyJsonAsync("ChatService", HttpMethod.Post, $"/api/chat/admin/rooms/{roomId}/messages", body, ct);
        await RecordAuditAsync("AdminChatReply", "ChatRoom", roomId.ToString(), body.GetRawText(), ct);
        return res;
    }

    [HttpGet("chess/games")]
    public Task<IActionResult> GetChessGames(CancellationToken ct)
        => ProxyJsonAsync("ChessService", HttpMethod.Get, "/api/chess/admin/games", null, ct);

    [HttpGet("notifications")]
    public Task<IActionResult> GetNotifications(CancellationToken ct)
        => ProxyJsonAsync("NotificationService", HttpMethod.Get, "/api/notifications/admin/all", null, ct);

    [HttpGet("audit-logs")]
    public async Task<ActionResult<IEnumerable<AdminAuditLogEntity>>> GetAuditLogs(CancellationToken ct)
    {
        var logs = await _db.AuditLogs.AsNoTracking()
            .OrderByDescending(a => a.CreatedAtUtc)
            .Take(250)
            .ToListAsync(ct);
        return Ok(logs);
    }
}
