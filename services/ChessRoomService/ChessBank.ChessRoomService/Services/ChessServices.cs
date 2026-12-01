using System.Net.Http.Headers;
using System.Text.Json;
using ChessBank.ChessRoomService.Engine;
using ChessBank.ChessRoomService.Models;
using ChessBank.Shared.Messaging;
using ChessBank.Shared.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.ChessRoomService.Services;

[Authorize]
public sealed class ChessHub : Hub
{
    public Task JoinGame(Guid gameId)
        => Groups.AddToGroupAsync(Context.ConnectionId, $"game-{gameId}");

    public Task LeaveGame(Guid gameId)
        => Groups.RemoveFromGroupAsync(Context.ConnectionId, $"game-{gameId}");
}

public interface IBalanceEscrowClient
{
    Task<Guid?> LockStakeAsync(Guid userId, Guid gameId, string currency, decimal amount, string bearerToken, CancellationToken ct = default);
    Task RefundStakeAsync(Guid userId, Guid gameId, string currency, decimal amount, string bearerToken, CancellationToken ct = default);
}

public sealed class HttpBalanceEscrowClient : IBalanceEscrowClient
{
    private readonly HttpClient _http;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public HttpBalanceEscrowClient(HttpClient http) => _http = http;

    public async Task<Guid?> LockStakeAsync(Guid userId, Guid gameId, string currency, decimal amount, string bearerToken, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/balance/internal/escrow");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        req.Content = JsonContent.Create(new { userId, gameId, currency, amount, reason = $"Chess stake lock for {gameId}" });
        var resp = await _http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Failed to lock stake: {err}");
        }
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return doc.RootElement.TryGetProperty("id", out var idProp) ? idProp.GetGuid() : null;
    }

    public async Task RefundStakeAsync(Guid userId, Guid gameId, string currency, decimal amount, string bearerToken, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/balance/internal/refund");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        req.Content = JsonContent.Create(new { userId, gameId, currency, amount, reason = $"Chess stake refund for {gameId}" });
        var resp = await _http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
    }
}

public sealed class ChessGameLifecycleService
{
    private readonly ChessDbContext _db;
    private readonly IHubContext<ChessHub> _hub;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public ChessGameLifecycleService(ChessDbContext db, IHubContext<ChessHub> hub)
    {
        _db = db;
        _hub = hub;
    }

    public async Task CompleteGameAsync(
        ChessGameEntity game,
        Guid? winnerUserId,
        bool isDraw,
        string reason,
        string correlationId,
        CancellationToken ct = default)
    {
        game.Status = "Completed";
        game.WinnerUserId = winnerUserId;
        game.IsDraw = isDraw;
        game.ResultReason = reason;
        game.DrawOfferByUserId = null;
        game.CompletedAtUtc = DateTimeOffset.UtcNow;

        if (game.BlackUserId.HasValue)
        {
            var completedEvt = new KafkaEventEnvelope<ChessGameCompletedEvent>
            {
                CorrelationId = correlationId,
                EventType = nameof(ChessGameCompletedEvent),
                SourceService = "chess-room-service",
                Payload = new ChessGameCompletedEvent(
                    game.Id,
                    game.WhiteUserId,
                    game.BlackUserId.Value,
                    winnerUserId,
                    isDraw,
                    game.Currency,
                    game.StakeAmount,
                    reason)
            };

            _db.OutboxMessages.Add(new OutboxMessage
            {
                Topic = KafkaTopics.ChessGameCompleted,
                Key = game.Id.ToString(),
                CorrelationId = correlationId,
                PayloadJson = JsonSerializer.Serialize(completedEvt, JsonOptions)
            });

            foreach (var playerId in new[] { game.WhiteUserId, game.BlackUserId.Value })
            {
                var summary = isDraw
                    ? $"Chess game ended in a draw ({reason})."
                    : (winnerUserId == playerId
                        ? $"You won chess game ({reason})!"
                        : $"Chess game ended ({reason}).");

                var notifEvt = new KafkaEventEnvelope<NotificationDispatchEvent>
                {
                    CorrelationId = correlationId,
                    EventType = nameof(NotificationDispatchEvent),
                    SourceService = "chess-room-service",
                    Payload = new NotificationDispatchEvent(
                        playerId, null, "Chess", "Chess Match Completed", summary, IsCritical: false)
                };
                _db.OutboxMessages.Add(new OutboxMessage
                {
                    Topic = KafkaTopics.NotificationDispatch,
                    Key = playerId.ToString(),
                    CorrelationId = correlationId,
                    PayloadJson = JsonSerializer.Serialize(notifEvt, JsonOptions)
                });
            }
        }

        await _db.SaveChangesAsync(ct);
        await _hub.Clients.Group($"game-{game.Id}").SendAsync("GameEnded", game, ct);
        await _hub.Clients.All.SendAsync("LobbyUpdated", new { gameId = game.Id, status = game.Status }, ct);
    }

    public static void DeductElapsedTime(ChessGameEntity game, DateTimeOffset now)
    {
        if (game.LastMoveAtUtc is null || game.Status != "Active") return;
        var elapsed = Math.Max(0, (now - game.LastMoveAtUtc.Value).TotalSeconds);
        if (game.CurrentTurn == "White")
            game.WhiteTimeRemainingSeconds = Math.Max(0, game.WhiteTimeRemainingSeconds - elapsed);
        else
            game.BlackTimeRemainingSeconds = Math.Max(0, game.BlackTimeRemainingSeconds - elapsed);
    }

    public static ChessMoveResult ExecuteMove(ChessGameEntity game, Guid playerUserId, MakeMoveRequest moveReq)
    {
        if (game.Status != "Active")
            throw new InvalidOperationException("Game is not currently active.");

        var isWhiteTurn = game.CurrentTurn == "White";
        if (isWhiteTurn && playerUserId != game.WhiteUserId)
            throw new InvalidOperationException("It is White's turn.");
        if (!isWhiteTurn && playerUserId != game.BlackUserId)
            throw new InvalidOperationException("It is Black's turn.");

        var now = DateTimeOffset.UtcNow;
        DeductElapsedTime(game, now);

        if ((isWhiteTurn && game.WhiteTimeRemainingSeconds <= 0) || (!isWhiteTurn && game.BlackTimeRemainingSeconds <= 0))
        {
            throw new InvalidOperationException("Clock expired.");
        }

        var result = ChessEngine.ApplyMove(game.Fen, moveReq.From, moveReq.To, moveReq.Promotion);

        if (isWhiteTurn) game.WhiteTimeRemainingSeconds += game.IncrementSeconds;
        else game.BlackTimeRemainingSeconds += game.IncrementSeconds;

        var history = JsonSerializer.Deserialize<List<string>>(game.MovesJson) ?? new List<string>();
        history.Add(result.MoveUci);

        game.Fen = result.NewFen;
        game.MovesJson = JsonSerializer.Serialize(history);
        game.CurrentTurn = result.NextTurn;
        game.DrawOfferByUserId = null;
        game.LastMoveAtUtc = now;

        return result;
    }
}

public sealed class ChessTimerWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ChessTimerWorker> _logger;

    public ChessTimerWorker(IServiceScopeFactory scopeFactory, ILogger<ChessTimerWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ChessDbContext>();
                var lifecycle = scope.ServiceProvider.GetRequiredService<ChessGameLifecycleService>();

                var activeGames = await db.Games
                    .Where(g => g.Status == "Active" && g.LastMoveAtUtc != null && g.BlackUserId != null)
                    .ToListAsync(stoppingToken);

                var now = DateTimeOffset.UtcNow;
                foreach (var game in activeGames)
                {
                    var elapsed = (now - game.LastMoveAtUtc!.Value).TotalSeconds;
                    var whiteLeft = game.CurrentTurn == "White" ? game.WhiteTimeRemainingSeconds - elapsed : game.WhiteTimeRemainingSeconds;
                    var blackLeft = game.CurrentTurn == "Black" ? game.BlackTimeRemainingSeconds - elapsed : game.BlackTimeRemainingSeconds;

                    if (whiteLeft <= 0)
                    {
                        game.WhiteTimeRemainingSeconds = 0;
                        await lifecycle.CompleteGameAsync(game, game.BlackUserId, false, "Timeout", Guid.NewGuid().ToString("N"), stoppingToken);
                    }
                    else if (blackLeft <= 0)
                    {
                        game.BlackTimeRemainingSeconds = 0;
                        await lifecycle.CompleteGameAsync(game, game.WhiteUserId, false, "Timeout", Guid.NewGuid().ToString("N"), stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Timer worker cycle error");
            }

            await Task.Delay(1000, stoppingToken);
        }
    }
}
