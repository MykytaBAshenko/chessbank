using System.ComponentModel.DataAnnotations;
using ChessBank.Shared.Auth;

namespace ChessBank.UserManagementService.Models;

public sealed class UserEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(64)]
    public string Username { get; set; } = string.Empty;
    [MaxLength(256)]
    public string Email { get; set; } = string.Empty;
    [MaxLength(32)]
    public string Phone { get; set; } = string.Empty;
    [MaxLength(100)]
    public string FirstName { get; set; } = string.Empty;
    [MaxLength(100)]
    public string LastName { get; set; } = string.Empty;
    [MaxLength(32)]
    public string DateOfBirth { get; set; } = string.Empty;
    [MaxLength(256)]
    public string Address { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    [MaxLength(32)]
    public string Role { get; set; } = ChessBankRoles.User;
    public bool IsVerified { get; set; }
    [MaxLength(32)]
    public string VerificationStatus { get; set; } = "Unverified";
    [MaxLength(500)]
    public string? VerificationNotes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record RegisterRequest(
    string Username,
    string Email,
    string Password,
    string FirstName,
    string LastName,
    string Phone,
    string DateOfBirth,
    string Address);

public sealed record LoginRequest(string UsernameOrEmail, string Password);

public sealed record UpdateProfileRequest(
    string FirstName,
    string LastName,
    string Phone,
    string DateOfBirth,
    string Address);

public sealed record UpdateUserStatusRequest(bool IsActive);

public sealed record UpdateVerificationRequest(bool IsVerified, string Status, string? Notes);

public sealed record UserDto(
    Guid Id,
    string Username,
    string Email,
    string Phone,
    string FirstName,
    string LastName,
    string DateOfBirth,
    string Address,
    string Role,
    bool IsVerified,
    string VerificationStatus,
    string? VerificationNotes,
    bool IsActive,
    DateTimeOffset CreatedAtUtc);

public sealed record AuthResponse(string Token, UserDto User);

public static class UserMappings
{
    public static UserDto ToDto(this UserEntity u) => new(
        u.Id,
        u.Username,
        u.Email,
        u.Phone,
        u.FirstName,
        u.LastName,
        u.DateOfBirth,
        u.Address,
        u.Role,
        u.IsVerified,
        u.VerificationStatus,
        u.VerificationNotes,
        u.IsActive,
        u.CreatedAtUtc);
}
