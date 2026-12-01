using System.Text.Json;
using ChessBank.Shared.Auth;
using ChessBank.Shared.Messaging;
using ChessBank.Shared.Persistence;
using ChessBank.Shared.Web;
using ChessBank.UserManagementService.Data;
using ChessBank.UserManagementService.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.UserManagementService.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly UsersDbContext _db;
    private readonly IPasswordHasher<UserEntity> _hasher;
    private readonly IJwtTokenService _jwt;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public AuthController(UsersDbContext db, IPasswordHasher<UserEntity> hasher, IJwtTokenService jwt)
    {
        _db = db;
        _hasher = hasher;
        _jwt = jwt;
    }

    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> Register([FromBody] RegisterRequest request, CancellationToken ct)
    {
        var username = request.Username.Trim();
        var email = request.Email.Trim().ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { error = "Username, email, and password are required." });
        }

        if (request.Password.Length < 6)
        {
            return BadRequest(new { error = "Password must be at least 6 characters." });
        }

        var conflict = await _db.Users.AnyAsync(
            u => u.Username.ToLower() == username.ToLower() || u.Email.ToLower() == email, ct);
        if (conflict)
        {
            return Conflict(new { error = "Username or email is already registered." });
        }

        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            Username = username,
            Email = email,
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            Phone = request.Phone.Trim(),
            DateOfBirth = request.DateOfBirth.Trim(),
            Address = request.Address.Trim(),
            Role = ChessBankRoles.User,
            IsVerified = false,
            VerificationStatus = "Unverified",
            IsActive = true,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };
        user.PasswordHash = _hasher.HashPassword(user, request.Password);

        var correlationId = HttpContext.GetCorrelationId();
        var registeredEnvelope = new KafkaEventEnvelope<UserRegisteredEvent>
        {
            CorrelationId = correlationId,
            EventType = nameof(UserRegisteredEvent),
            SourceService = "user-management-service",
            Payload = new UserRegisteredEvent(
                user.Id,
                user.Username,
                user.Email,
                user.FirstName,
                user.LastName,
                user.Role,
                user.IsVerified)
        };

        var welcomeEnvelope = new KafkaEventEnvelope<NotificationDispatchEvent>
        {
            CorrelationId = correlationId,
            EventType = nameof(NotificationDispatchEvent),
            SourceService = "user-management-service",
            Payload = new NotificationDispatchEvent(
                user.Id,
                user.Email,
                "Account",
                "Welcome to ChessBank",
                $"Welcome {user.FirstName}! Your ChessBank account (@{user.Username}) is ready. You can verify your identity anytime from your profile.",
                IsCritical: true)
        };

        _db.Users.Add(user);
        _db.OutboxMessages.Add(new OutboxMessage
        {
            Topic = KafkaTopics.UserRegistered,
            Key = user.Id.ToString(),
            CorrelationId = correlationId,
            PayloadJson = JsonSerializer.Serialize(registeredEnvelope, JsonOptions)
        });
        _db.OutboxMessages.Add(new OutboxMessage
        {
            Topic = KafkaTopics.NotificationDispatch,
            Key = user.Id.ToString(),
            CorrelationId = correlationId,
            PayloadJson = JsonSerializer.Serialize(welcomeEnvelope, JsonOptions)
        });

        await _db.SaveChangesAsync(ct);

        var token = _jwt.GenerateToken(user.Id, user.Username, user.Email, user.Role, user.IsVerified);
        return CreatedAtAction(nameof(UsersController.GetMe), "Users", null, new AuthResponse(token, user.ToDto()));
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var key = request.UsernameOrEmail.Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(
            u => u.Username.ToLower() == key || u.Email.ToLower() == key, ct);

        if (user is null)
        {
            return Unauthorized(new { error = "Invalid credentials." });
        }

        if (!user.IsActive)
        {
            return StatusCode(403, new { error = "This account is deactivated." });
        }

        var result = _hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            return Unauthorized(new { error = "Invalid credentials." });
        }

        var token = _jwt.GenerateToken(user.Id, user.Username, user.Email, user.Role, user.IsVerified);
        return Ok(new AuthResponse(token, user.ToDto()));
    }
}

[ApiController]
[Route("api/users")]
[Authorize]
public sealed class UsersController : ControllerBase
{
    private readonly UsersDbContext _db;

    public UsersController(UsersDbContext db) => _db = db;

    [HttpGet("me")]
    public async Task<ActionResult<UserDto>> GetMe(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        return user is null ? NotFound() : Ok(user.ToDto());
    }

    [HttpPut("me")]
    public async Task<ActionResult<UserDto>> UpdateMe([FromBody] UpdateProfileRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return NotFound();

        user.FirstName = request.FirstName.Trim();
        user.LastName = request.LastName.Trim();
        user.Phone = request.Phone.Trim();
        user.DateOfBirth = request.DateOfBirth.Trim();
        user.Address = request.Address.Trim();
        user.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await _db.SaveChangesAsync(ct);
        return Ok(user.ToDto());
    }

    [HttpGet("search")]
    public async Task<ActionResult<IEnumerable<UserDto>>> Search([FromQuery] string? q, CancellationToken ct)
    {
        var term = (q ?? string.Empty).Trim().ToLowerInvariant();
        var query = _db.Users.AsNoTracking().Where(u => u.IsActive);

        if (!string.IsNullOrWhiteSpace(term))
        {
            query = query.Where(u =>
                u.Username.ToLower().Contains(term) ||
                u.FirstName.ToLower().Contains(term) ||
                u.LastName.ToLower().Contains(term) ||
                u.Email.ToLower().Contains(term));
        }

        var list = await query.OrderBy(u => u.Username).Take(50).Select(u => u.ToDto()).ToListAsync(ct);
        return Ok(list);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<UserDto>> GetById(Guid id, CancellationToken ct)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        return user is null ? NotFound() : Ok(user.ToDto());
    }

    [HttpPost("lookup")]
    public async Task<ActionResult<IEnumerable<UserDto>>> Lookup([FromBody] List<Guid> ids, CancellationToken ct)
    {
        var users = await _db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => u.ToDto())
            .ToListAsync(ct);
        return Ok(users);
    }

    [HttpGet]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<IEnumerable<UserDto>>> GetAll([FromQuery] string? q, CancellationToken ct)
    {
        var query = _db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLowerInvariant();
            query = query.Where(u =>
                u.Username.ToLower().Contains(term) ||
                u.Email.ToLower().Contains(term) ||
                u.FirstName.ToLower().Contains(term) ||
                u.LastName.ToLower().Contains(term));
        }

        var users = await query.OrderByDescending(u => u.CreatedAtUtc).Select(u => u.ToDto()).ToListAsync(ct);
        return Ok(users);
    }

    [HttpPatch("{id:guid}/status")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<UserDto>> UpdateStatus(Guid id, [FromBody] UpdateUserStatusRequest request, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return NotFound();

        user.IsActive = request.IsActive;
        user.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Ok(user.ToDto());
    }

    [HttpPatch("{id:guid}/verification")]
    [Authorize(Roles = ChessBankRoles.Admin)]
    public async Task<ActionResult<UserDto>> UpdateVerification(Guid id, [FromBody] UpdateVerificationRequest request, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return NotFound();

        user.IsVerified = request.IsVerified;
        user.VerificationStatus = request.Status;
        user.VerificationNotes = request.Notes;
        user.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Ok(user.ToDto());
    }
}
