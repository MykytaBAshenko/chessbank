using ChessBank.BalanceService.Data;
using ChessBank.BalanceService.Models;
using ChessBank.BalanceService.Services;
using ChessBank.Shared.Auth;
using ChessBank.Shared.Messaging;
using ChessBank.Shared.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.BalanceService.Controllers;

[ApiController]
[Route("api/balance")]
[Authorize]
public sealed class BalanceController : ControllerBase
{
    private readonly BalancesDbContext _balancesDb;
    private readonly TransactionsDbContext _transactionsDb;
    private readonly CheatcodesDbContext _cheatcodesDb;
    private readonly IKafkaProducer _kafka;
    private readonly BalanceProcessor _processor;
    private readonly IExchangeRateService _fx;
    private readonly IBalanceNotifier _notifier;

    public BalanceController(
        BalancesDbContext balancesDb,
        TransactionsDbContext transactionsDb,
        CheatcodesDbContext cheatcodesDb,
        IKafkaProducer kafka,
        BalanceProcessor processor,
        IExchangeRateService fx,
        IBalanceNotifier notifier)
    {
        _balancesDb = balancesDb;
        _transactionsDb = transactionsDb;
        _cheatcodesDb = cheatcodesDb;
        _kafka = kafka;
        _processor = processor;
        _fx = fx;
        _notifier = notifier;
    }

    [HttpGet("me")]
    public async Task<ActionResult<IEnumerable<BalanceEntity>>> GetMyBalances(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var email = User.GetEmail();
        await _processor.EnsureWalletsExistAsync(userId, email, ct);

        var list = await _balancesDb.Balances.AsNoTracking()
            .Where(b => b.UserId == userId)
            .OrderBy(b => b.Currency)
            .ToListAsync(ct);
        return Ok(list);
    }

    [HttpGet("user/{userId:guid}")]
    public async Task<ActionResult<IEnumerable<BalanceEntity>>> GetUserBalances(Guid userId, CancellationToken ct)
    {
        var callerId = User.GetUserId();
        if (callerId != userId && !User.IsInRole(ChessBankRoles.Admin))
            return Forbid();

        var list = await _balancesDb.Balances.AsNoTracking()
            .Where(b => b.UserId == userId)
            .OrderBy(b => b.Currency)
            .ToListAsync(ct);
        return Ok(list);
    }

    [HttpGet("transactions")]
    public async Task<ActionResult<IEnumerable<TransactionEntity>>> GetMyTransactions(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var list = await _transactionsDb.Transactions.AsNoTracking()
            .Where(t => t.FromUserId == userId || t.ToUserId == userId)
            .OrderByDescending(t => t.CreatedAtUtc)
            .Take(100)
            .ToListAsync(ct);
        return Ok(list);
    }

    [HttpGet("cards")]
    public async Task<ActionResult<IEnumerable<CardEntity>>> GetMyCards(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var list = await _balancesDb.Cards.AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderBy(c => c.CreatedAtUtc)
            .ToListAsync(ct);
        return Ok(list);
    }

    [HttpPost("cards")]
    public async Task<ActionResult<CardEntity>> CreateCard([FromBody] CreateCardRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        try
        {
            var card = await _processor.CreateCardAsync(userId, User.GetUsername(), request, ct);
            return CreatedAtAction(nameof(GetMyCards), null, card);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPatch("cards/{id:guid}/freeze")]
    public async Task<ActionResult<CardEntity>> ToggleCardFreeze(
        Guid id,
        [FromBody] ToggleCardFreezeRequest request,
        CancellationToken ct)
    {
        var userId = User.GetUserId();
        try
        {
            var card = await _processor.ToggleCardFreezeAsync(userId, id, request.IsFrozen, ct);
            return Ok(card);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPost("cards/{id:guid}/transfer")]
    public async Task<ActionResult<CardTransferResult>> TransferWithCard(
        Guid id,
        [FromBody] CardTransferRequest request,
        CancellationToken ct)
    {
        var userId = User.GetUserId();
        try
        {
            var result = await _processor.TransferWithCardAsync(userId, id, request, HttpContext.GetCorrelationId(), ct);
            return Ok(result);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpDelete("cards/{id:guid}")]
    public async Task<ActionResult<DeleteCardResult>> DeleteCard(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        try
        {
            var result = await _processor.DeleteCardAsync(userId, id, HttpContext.GetCorrelationId(), ct);
            return Ok(result);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPost("cards/{id:guid}/transfer-to-card")]
    public async Task<ActionResult<CardToCardTransferResult>> TransferCardToCard(
        Guid id,
        [FromBody] CardToCardTransferRequest request,
        CancellationToken ct)
    {
        var userId = User.GetUserId();
        try
        {
            var result = await _processor.TransferCardToCardAsync(userId, id, request, HttpContext.GetCorrelationId(), ct);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("fx-rate")]
    public async Task<ActionResult<FxRateDto>> GetFxRate(CancellationToken ct)
    {
        return Ok(await _fx.GetCurrentRateAsync(forceRefresh: false, ct));
    }

    [HttpPost("exchange")]
    public async Task<ActionResult<ExchangeBalanceResult>> ExchangeOwnBalance(
        [FromBody] ExchangeBalanceRequest request,
        CancellationToken ct)
    {
        var userId = User.GetUserId();
        try
        {
            var result = await _processor.ExchangeOwnBalanceAsync(userId, request, HttpContext.GetCorrelationId(), ct);
            return Ok(result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("deposit")]
    public async Task<ActionResult<DepositBalanceResult>> DepositOwnBalance(
        [FromBody] DepositBalanceRequest request,
        CancellationToken ct)
    {
        var userId = User.GetUserId();
        try
        {
            var result = await _processor.DepositOwnBalanceAsync(userId, request, HttpContext.GetCorrelationId(), ct);
            return Ok(result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("transfer")]
    public async Task<ActionResult<QueuedResponse>> Transfer([FromBody] TransferRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var currency = BalanceProcessor.NormalizeCurrency(request.Currency);
        var targetCurrency = string.IsNullOrWhiteSpace(request.TargetCurrency)
            ? currency
            : BalanceProcessor.NormalizeCurrency(request.TargetCurrency);

        if (request.ToUserId == Guid.Empty || request.ToUserId == userId)
            return BadRequest(new { error = "Select a valid recipient different from yourself." });
        if (request.Amount <= 0)
            return BadRequest(new { error = "Amount must be greater than zero." });

        var requiredDebit = currency == targetCurrency
            ? request.Amount
            : request.Amount + BalanceProcessor.CalculateBankFee(request.Amount);

        var balance = await _balancesDb.Balances.AsNoTracking()
            .FirstOrDefaultAsync(b => b.UserId == userId && b.Currency == currency, ct);
        if (balance is null || balance.Amount < requiredDebit)
            return BadRequest(new { error = currency == targetCurrency
                ? $"Insufficient {currency} balance."
                : $"Insufficient {currency} balance (need {requiredDebit:F2} {currency} incl. FX fee)." });

        var requestId = Guid.NewGuid();
        var correlationId = HttpContext.GetCorrelationId();
        var envelope = new KafkaEventEnvelope<BalanceTransactionRequestedEvent>
        {
            CorrelationId = correlationId,
            EventType = nameof(BalanceTransactionRequestedEvent),
            SourceService = "balance-service",
            Payload = new BalanceTransactionRequestedEvent(
                requestId,
                "Transfer",
                userId,
                request.ToUserId,
                currency,
                request.Amount,
                null,
                request.Description ?? "Peer transfer",
                targetCurrency)
        };

        await _kafka.PublishAsync(KafkaTopics.BalanceTransactionRequested, userId.ToString(), envelope, ct);
        return Accepted(new QueuedResponse(requestId, correlationId, "Queued", "Transfer queued for processing."));
    }

    [HttpPost("cheatcode")]
    public async Task<ActionResult<QueuedResponse>> RedeemCheatcode([FromBody] RedeemCheatcodeRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code))
            return BadRequest(new { error = "Cheatcode is required." });

        var entity = await _cheatcodesDb.Cheatcodes.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Code.ToUpper() == code && c.IsActive, ct);
        if (entity is null)
            return NotFound(new { error = "Cheatcode not found or inactive." });

        var already = await _cheatcodesDb.Redemptions.AsNoTracking()
            .AnyAsync(r => r.CheatcodeId == entity.Id && r.UserId == userId, ct);
        if (already)
            return Conflict(new { error = $"You have already redeemed {entity.Code}." });

        var requestId = Guid.NewGuid();
        var correlationId = HttpContext.GetCorrelationId();
        var envelope = new KafkaEventEnvelope<BalanceTransactionRequestedEvent>
        {
            CorrelationId = correlationId,
            EventType = nameof(BalanceTransactionRequestedEvent),
            SourceService = "balance-service",
            Payload = new BalanceTransactionRequestedEvent(
                requestId,
                "Cheatcode",
                userId,
                userId,
                entity.Currency,
                entity.Amount,
                entity.Code,
                $"Redeem {entity.Code}")
        };

        await _kafka.PublishAsync(KafkaTopics.BalanceTransactionRequested, userId.ToString(), envelope, ct);
        return Accepted(new QueuedResponse(requestId, correlationId, "Queued", $"Cheatcode {entity.Code} queued."));
    }

    [HttpGet("money-requests")]
    public async Task<ActionResult<IEnumerable<MoneyRequestEntity>>> GetMoneyRequests(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var list = await _balancesDb.MoneyRequests.AsNoTracking()
            .Where(m => m.RequesterUserId == userId || m.PayerUserId == userId)
            .OrderByDescending(m => m.CreatedAtUtc)
            .ToListAsync(ct);
        return Ok(list);
    }

    [HttpPost("money-requests")]
    public async Task<ActionResult<MoneyRequestEntity>> CreateMoneyRequest([FromBody] CreateMoneyRequestDto dto, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var currency = BalanceProcessor.NormalizeCurrency(dto.Currency);
        if (dto.PayerUserId == Guid.Empty || dto.PayerUserId == userId)
            return BadRequest(new { error = "Payer must be another user." });
        if (dto.Amount <= 0)
            return BadRequest(new { error = "Amount must be positive." });

        var entity = new MoneyRequestEntity
        {
            RequesterUserId = userId,
            PayerUserId = dto.PayerUserId,
            Currency = currency,
            Amount = dto.Amount,
            Note = dto.Note ?? string.Empty,
            Status = "Pending"
        };
        _balancesDb.MoneyRequests.Add(entity);
        await _balancesDb.SaveChangesAsync(ct);
        await _notifier.NotifyMoneyRequestUpdatedAsync(
            new MoneyRequestUpdatedEvent(entity.Id, entity.RequesterUserId, entity.PayerUserId, entity.Currency, entity.Amount, entity.Status), ct);

        await _kafka.PublishAsync(KafkaTopics.NotificationDispatch, dto.PayerUserId.ToString(),
            new KafkaEventEnvelope<NotificationDispatchEvent>
            {
                CorrelationId = HttpContext.GetCorrelationId(),
                EventType = nameof(NotificationDispatchEvent),
                SourceService = "balance-service",
                Payload = new NotificationDispatchEvent(
                    dto.PayerUserId, null, "Balance",
                    "New Money Request",
                    $"You received a money request for {dto.Amount:F2} {currency}.",
                    IsCritical: false)
            }, ct);

        return CreatedAtAction(nameof(GetMoneyRequests), null, entity);
    }

    [HttpPost("money-requests/{id:guid}/accept")]
    public async Task<ActionResult<QueuedResponse>> AcceptMoneyRequest(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var mr = await _balancesDb.MoneyRequests.FirstOrDefaultAsync(m => m.Id == id && m.PayerUserId == userId, ct);
        if (mr is null) return NotFound();
        if (mr.Status != "Pending") return BadRequest(new { error = "Money request already resolved." });

        var balance = await _balancesDb.Balances.AsNoTracking()
            .FirstOrDefaultAsync(b => b.UserId == userId && b.Currency == mr.Currency, ct);
        if (balance is null || balance.Amount < mr.Amount)
            return BadRequest(new { error = $"Insufficient {mr.Currency} balance." });

        mr.Status = "Accepted";
        mr.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _balancesDb.SaveChangesAsync(ct);
        await _notifier.NotifyMoneyRequestUpdatedAsync(
            new MoneyRequestUpdatedEvent(mr.Id, mr.RequesterUserId, mr.PayerUserId, mr.Currency, mr.Amount, mr.Status), ct);

        var requestId = Guid.NewGuid();
        var correlationId = HttpContext.GetCorrelationId();
        await _kafka.PublishAsync(KafkaTopics.BalanceTransactionRequested, userId.ToString(),
            new KafkaEventEnvelope<BalanceTransactionRequestedEvent>
            {
                CorrelationId = correlationId,
                EventType = nameof(BalanceTransactionRequestedEvent),
                SourceService = "balance-service",
                Payload = new BalanceTransactionRequestedEvent(
                    requestId, "Transfer", userId, mr.RequesterUserId, mr.Currency, mr.Amount,
                    null, $"Money request payment: {mr.Note}")
            }, ct);

        return Accepted(new QueuedResponse(requestId, correlationId, "Queued", "Money request accepted and transfer queued."));
    }

    [HttpPost("money-requests/{id:guid}/decline")]
    public async Task<IActionResult> DeclineMoneyRequest(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var mr = await _balancesDb.MoneyRequests.FirstOrDefaultAsync(m => m.Id == id && m.PayerUserId == userId, ct);
        if (mr is null) return NotFound();
        if (mr.Status != "Pending") return BadRequest(new { error = "Money request already resolved." });

        mr.Status = "Declined";
        mr.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _balancesDb.SaveChangesAsync(ct);
        await _notifier.NotifyMoneyRequestUpdatedAsync(
            new MoneyRequestUpdatedEvent(mr.Id, mr.RequesterUserId, mr.PayerUserId, mr.Currency, mr.Amount, mr.Status), ct);
        return Ok(mr);
    }

    [HttpPost("internal/escrow")]
    public async Task<ActionResult<TransactionEntity>> Escrow([FromBody] EscrowRequest request, CancellationToken ct)
    {
        var callerId = User.GetUserId();
        if (callerId != request.UserId && !User.IsInRole(ChessBankRoles.Admin))
            return Forbid();

        var tx = await _processor.EscrowStakeAsync(request, HttpContext.GetCorrelationId(), ct);
        return Ok(tx);
    }

    [HttpPost("internal/refund")]
    public async Task<ActionResult<TransactionEntity>> Refund([FromBody] EscrowRequest request, CancellationToken ct)
    {
        var callerId = User.GetUserId();
        if (callerId != request.UserId && !User.IsInRole(ChessBankRoles.Admin))
            return Forbid();

        var tx = await _processor.RefundStakeAsync(request, HttpContext.GetCorrelationId(), ct);
        return Ok(tx);
    }

    [HttpGet("admin/summary")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<BalanceSummaryDto>> GetAdminSummary(CancellationToken ct)
    {
        var totalUsd = await _balancesDb.Balances.Where(b => b.Currency == "USD").SumAsync(b => b.Amount, ct);
        var totalEur = await _balancesDb.Balances.Where(b => b.Currency == "EUR").SumAsync(b => b.Amount, ct);
        var walletCount = await _balancesDb.Balances.CountAsync(ct);
        var txCount = await _transactionsDb.Transactions.CountAsync(ct);
        var activeCheatcodes = await _cheatcodesDb.Cheatcodes.CountAsync(c => c.IsActive, ct);
        var treasury = await _processor.GetTreasurySummaryAsync(ct);
        var fx = await _fx.GetCurrentRateAsync(false, ct);

        return Ok(new BalanceSummaryDto(
            totalUsd,
            totalEur,
            walletCount,
            txCount,
            activeCheatcodes,
            treasury.UsdCommissionBalance,
            treasury.EurCommissionBalance,
            fx.EffectiveEurToUsd,
            fx.Mode));
    }

    [HttpGet("admin/treasury")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<BankTreasurySummaryDto>> GetAdminTreasury(CancellationToken ct)
    {
        return Ok(await _processor.GetTreasurySummaryAsync(ct));
    }

    [HttpPost("admin/fx-rate/refresh")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<FxRateDto>> RefreshAdminFxRate(CancellationToken ct)
    {
        var fx = await _fx.GetCurrentRateAsync(forceRefresh: true, ct);
        await _notifier.NotifyFxRateUpdatedAsync(fx, ct);
        return Ok(fx);
    }

    [HttpPut("admin/fx-rate")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<FxRateDto>> UpdateAdminFxRate([FromBody] UpdateFxRateRequest request, CancellationToken ct)
    {
        try
        {
            var fx = await _fx.UpdateAdminRateAsync(request, User.GetUsername(), ct);
            await _notifier.NotifyFxRateUpdatedAsync(fx, ct);
            return Ok(fx);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("admin/transactions")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<IEnumerable<TransactionEntity>>> GetAllTransactions(CancellationToken ct)
    {
        var list = await _transactionsDb.Transactions.AsNoTracking()
            .OrderByDescending(t => t.CreatedAtUtc)
            .Take(200)
            .ToListAsync(ct);
        return Ok(list);
    }

    [HttpPost("admin/adjust")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<QueuedResponse>> AdminAdjust([FromBody] AdminAdjustBalanceRequest request, CancellationToken ct)
    {
        var currency = BalanceProcessor.NormalizeCurrency(request.Currency);
        var requestId = Guid.NewGuid();
        var correlationId = HttpContext.GetCorrelationId();

        await _kafka.PublishAsync(KafkaTopics.BalanceTransactionRequested, request.UserId.ToString(),
            new KafkaEventEnvelope<BalanceTransactionRequestedEvent>
            {
                CorrelationId = correlationId,
                EventType = nameof(BalanceTransactionRequestedEvent),
                SourceService = "balance-service",
                Payload = new BalanceTransactionRequestedEvent(
                    requestId, "AdminAdjust", request.UserId, request.UserId, currency, request.DeltaAmount,
                    null, request.Reason)
            }, ct);

        return Accepted(new QueuedResponse(requestId, correlationId, "Queued", "Admin adjustment queued."));
    }

    [HttpGet("cheatcodes")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<IEnumerable<CheatcodeEntity>>> GetCheatcodes(CancellationToken ct)
    {
        var list = await _cheatcodesDb.Cheatcodes.AsNoTracking().OrderBy(c => c.Currency).ThenBy(c => c.Amount).ToListAsync(ct);
        return Ok(list);
    }

    [HttpPost("cheatcodes")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<CheatcodeEntity>> CreateCheatcode([FromBody] CreateCheatcodeRequest request, CancellationToken ct)
    {
        var code = request.Code.Trim().ToUpperInvariant();
        var currency = BalanceProcessor.NormalizeCurrency(request.Currency);
        if (string.IsNullOrWhiteSpace(code) || request.Amount <= 0)
            return BadRequest(new { error = "Valid code and positive amount required." });

        if (await _cheatcodesDb.Cheatcodes.AnyAsync(c => c.Code.ToUpper() == code, ct))
            return Conflict(new { error = "Cheatcode already exists." });

        var entity = new CheatcodeEntity
        {
            Code = code,
            Currency = currency,
            Amount = request.Amount,
            IsActive = true
        };
        _cheatcodesDb.Cheatcodes.Add(entity);
        await _cheatcodesDb.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(GetCheatcodes), null, entity);
    }

    [HttpPatch("cheatcodes/{id:guid}")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<CheatcodeEntity>> ToggleCheatcode(Guid id, [FromBody] ToggleCheatcodeRequest request, CancellationToken ct)
    {
        var entity = await _cheatcodesDb.Cheatcodes.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (entity is null) return NotFound();

        entity.IsActive = request.IsActive;
        await _cheatcodesDb.SaveChangesAsync(ct);
        return Ok(entity);
    }
}
