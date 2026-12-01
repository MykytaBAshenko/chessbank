using ChessBank.ChessRoomService.Engine;
using ChessBank.ChessRoomService.Models;
using ChessBank.ChessRoomService.Services;
using ChessBank.Shared.Auth;
using ChessBank.Shared.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.ChessRoomService.Controllers;

[ApiController]
[Route("api/chess")]
[Authorize]
public sealed class ChessController : ControllerBase
{
    private readonly ChessDbContext _db;
    private readonly IBalanceEscrowClient _escrow;
    private readonly ChessGameLifecycleService _lifecycle;
    private readonly IHubContext<ChessHub> _hub;

    public ChessController(
        ChessDbContext db,
        IBalanceEscrowClient escrow,
        ChessGameLifecycleService lifecycle,
        IHubContext<ChessHub> hub)
    {
        _db = db;
        _escrow = escrow;
        _lifecycle = lifecycle;
        _hub = hub;
    }

    private string ExtractBearerToken()
    {
        var auth = Request.Headers.Authorization.FirstOrDefault() ?? string.Empty;
        return auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..] : auth;
    }

    [HttpGet("games")]
    public async Task<ActionResult<IEnumerable<ChessGameEntity>>> GetGames([FromQuery] string? status, CancellationToken ct)
    {
        var query = _db.Games.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(g => g.Status == status);
        }
        var games = await query.OrderByDescending(g => g.CreatedAtUtc).Take(100).ToListAsync(ct);
        return Ok(games);
    }

    [HttpGet("games/{id:guid}")]
    public async Task<ActionResult<object>> GetGame(Guid id, CancellationToken ct)
    {
        var game = await _db.Games.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id, ct);
        if (game is null) return NotFound();

        var legalMoves = game.Status == "Active" ? ChessEngine.GetLegalMoves(game.Fen) : new List<LegalMove>();
        return Ok(new { game, legalMoves });
    }

    [HttpPost("games")]
    public async Task<ActionResult<ChessGameEntity>> CreateGame([FromBody] CreateChessGameRequest req, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var username = User.GetUsername();
        var currency = (req.Currency ?? "USD").Trim().ToUpperInvariant();
        if (currency == "EURO") currency = "EUR";
        if (currency is not ("USD" or "EUR")) return BadRequest(new { error = "Currency must be USD or EUR." });
        if (req.StakeAmount < 0) return BadRequest(new { error = "Stake cannot be negative." });
        if (req.InitialTimeSeconds < 30) return BadRequest(new { error = "Minimum initial time is 30 seconds." });

        var game = new ChessGameEntity
        {
            Id = Guid.NewGuid(),
            RoomName = string.IsNullOrWhiteSpace(req.RoomName) ? $"{username}'s Chess Table" : req.RoomName.Trim(),
            WhiteUserId = userId,
            WhiteUsername = username,
            InvitedUserId = req.InvitedUserId,
            Currency = currency,
            StakeAmount = req.StakeAmount,
            Status = "Waiting",
            InitialTimeSeconds = req.InitialTimeSeconds,
            IncrementSeconds = Math.Max(0, req.IncrementSeconds),
            WhiteTimeRemainingSeconds = req.InitialTimeSeconds,
            BlackTimeRemainingSeconds = req.InitialTimeSeconds
        };

        if (req.StakeAmount > 0)
        {
            game.EscrowTxWhiteId = await _escrow.LockStakeAsync(
                userId, game.Id, currency, req.StakeAmount, ExtractBearerToken(), ct);
        }

        _db.Games.Add(game);
        await _db.SaveChangesAsync(ct);
        await _hub.Clients.All.SendAsync("LobbyUpdated", new { gameId = game.Id, status = game.Status }, ct);
        return CreatedAtAction(nameof(GetGame), new { id = game.Id }, game);
    }

    [HttpPost("games/{id:guid}/join")]
    public async Task<ActionResult<ChessGameEntity>> JoinGame(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var username = User.GetUsername();
        var game = await _db.Games.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (game is null) return NotFound();

        if (game.WhiteUserId == userId || game.BlackUserId == userId)
        {
            return Ok(game); // Allow clean reconnect
        }

        if (game.Status != "Waiting" || game.BlackUserId.HasValue)
            return BadRequest(new { error = "Room is not open for joining." });

        if (game.StakeAmount > 0)
        {
            game.EscrowTxBlackId = await _escrow.LockStakeAsync(
                userId, game.Id, game.Currency, game.StakeAmount, ExtractBearerToken(), ct);
        }

        game.BlackUserId = userId;
        game.BlackUsername = username;
        game.Status = "Active";
        game.LastMoveAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        await _hub.Clients.Group($"game-{game.Id}").SendAsync("GameUpdated", game, ct);
        await _hub.Clients.All.SendAsync("LobbyUpdated", new { gameId = game.Id, status = game.Status }, ct);
        return Ok(game);
    }

    [HttpPost("games/{id:guid}/move")]
    public async Task<ActionResult<object>> MakeMove(Guid id, [FromBody] MakeMoveRequest req, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var game = await _db.Games.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (game is null) return NotFound();

        ChessMoveResult result;
        try
        {
            result = ChessGameLifecycleService.ExecuteMove(game, userId, req);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        if (result.IsCheckmate)
        {
            var winnerId = game.CurrentTurn == "Black" ? game.WhiteUserId : game.BlackUserId;
            await _lifecycle.CompleteGameAsync(game, winnerId, false, "Checkmate", HttpContext.GetCorrelationId(), ct);
        }
        else if (result.IsDraw)
        {
            await _lifecycle.CompleteGameAsync(game, null, true, result.GameOverReason ?? "Draw", HttpContext.GetCorrelationId(), ct);
        }
        else
        {
            await _db.SaveChangesAsync(ct);
            await _hub.Clients.Group($"game-{game.Id}").SendAsync("MoveMade", new { game, move = result }, ct);
        }

        var legalMoves = game.Status == "Active" ? ChessEngine.GetLegalMoves(game.Fen) : new List<LegalMove>();
        return Ok(new { game, move = result, legalMoves });
    }

    [HttpPost("games/{id:guid}/pause")]
    public async Task<ActionResult<ChessGameEntity>> Pause(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var game = await _db.Games.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (game is null) return NotFound();
        if (userId != game.WhiteUserId && userId != game.BlackUserId) return Forbid();
        if (game.Status != "Active") return BadRequest(new { error = "Game is not active." });

        ChessGameLifecycleService.DeductElapsedTime(game, DateTimeOffset.UtcNow);
        game.Status = "Paused";
        game.PausedByUserId = userId;
        game.LastMoveAtUtc = null;
        await _db.SaveChangesAsync(ct);

        await _hub.Clients.Group($"game-{game.Id}").SendAsync("GameUpdated", game, ct);
        return Ok(game);
    }

    [HttpPost("games/{id:guid}/resume")]
    public async Task<ActionResult<ChessGameEntity>> Resume(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var game = await _db.Games.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (game is null) return NotFound();
        if (userId != game.WhiteUserId && userId != game.BlackUserId) return Forbid();
        if (game.Status != "Paused") return BadRequest(new { error = "Game is not paused." });

        game.Status = "Active";
        game.PausedByUserId = null;
        game.LastMoveAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        await _hub.Clients.Group($"game-{game.Id}").SendAsync("GameUpdated", game, ct);
        return Ok(game);
    }

    [HttpPost("games/{id:guid}/resign")]
    public async Task<ActionResult<ChessGameEntity>> Resign(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var game = await _db.Games.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (game is null) return NotFound();
        if (userId != game.WhiteUserId && userId != game.BlackUserId) return Forbid();

        if (game.Status == "Waiting" && userId == game.WhiteUserId && !game.BlackUserId.HasValue)
        {
            if (game.StakeAmount > 0)
            {
                await _escrow.RefundStakeAsync(userId, game.Id, game.Currency, game.StakeAmount, ExtractBearerToken(), ct);
            }
            game.Status = "Cancelled";
            game.ResultReason = "CancelledByCreator";
            game.CompletedAtUtc = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            await _hub.Clients.Group($"game-{game.Id}").SendAsync("GameEnded", game, ct);
            return Ok(game);
        }

        if (game.Status is not ("Active" or "Paused"))
            return BadRequest(new { error = "Game is already finished." });

        var winnerId = userId == game.WhiteUserId ? game.BlackUserId : game.WhiteUserId;
        await _lifecycle.CompleteGameAsync(game, winnerId, false, "Resignation", HttpContext.GetCorrelationId(), ct);
        return Ok(game);
    }

    [HttpPost("games/{id:guid}/draw-offer")]
    public async Task<ActionResult<ChessGameEntity>> OfferDraw(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var game = await _db.Games.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (game is null) return NotFound();
        if (userId != game.WhiteUserId && userId != game.BlackUserId) return Forbid();
        if (game.Status is not ("Active" or "Paused")) return BadRequest(new { error = "Game is not active." });

        game.DrawOfferByUserId = userId;
        await _db.SaveChangesAsync(ct);
        await _hub.Clients.Group($"game-{game.Id}").SendAsync("DrawOffered", new { gameId = game.Id, offeredBy = userId }, ct);
        return Ok(game);
    }

    [HttpPost("games/{id:guid}/draw-accept")]
    public async Task<ActionResult<ChessGameEntity>> AcceptDraw(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var game = await _db.Games.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (game is null) return NotFound();
        if (userId != game.WhiteUserId && userId != game.BlackUserId) return Forbid();
        if (game.DrawOfferByUserId is null || game.DrawOfferByUserId == userId)
            return BadRequest(new { error = "No opponent draw offer to accept." });

        await _lifecycle.CompleteGameAsync(game, null, true, "DrawAgreement", HttpContext.GetCorrelationId(), ct);
        return Ok(game);
    }

    [HttpPost("games/{id:guid}/draw-decline")]
    public async Task<ActionResult<ChessGameEntity>> DeclineDraw(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var game = await _db.Games.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (game is null) return NotFound();
        if (userId != game.WhiteUserId && userId != game.BlackUserId) return Forbid();

        game.DrawOfferByUserId = null;
        await _db.SaveChangesAsync(ct);
        await _hub.Clients.Group($"game-{game.Id}").SendAsync("GameUpdated", game, ct);
        return Ok(game);
    }

    [HttpGet("admin/games")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<IEnumerable<ChessGameEntity>>> GetAllAdmin(CancellationToken ct)
    {
        var list = await _db.Games.AsNoTracking().OrderByDescending(g => g.CreatedAtUtc).Take(200).ToListAsync(ct);
        return Ok(list);
    }
}
