using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace ChessBank.Shared.Auth;

public interface IJwtTokenService
{
    string GenerateToken(Guid userId, string username, string email, string role, bool isVerified);
}

public sealed class JwtTokenService : IJwtTokenService
{
    private readonly string _issuer;
    private readonly string _audience;
    private readonly string _signingKey;

    public JwtTokenService(IConfiguration configuration)
    {
        _issuer = configuration["Auth:Issuer"] ?? "https://chessbank.local";
        _audience = configuration["Auth:Audience"] ?? "chessbank-api";
        _signingKey = configuration["Auth:SigningKey"] ?? ChessBankAuthExtensions.DefaultSigningKey;
    }

    public string GenerateToken(Guid userId, string username, string email, string role, bool isVerified)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_signingKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Name, username),
            new(JwtRegisteredClaimNames.UniqueName, username),
            new(ClaimTypes.Email, email),
            new(ClaimTypes.Role, role),
            new("is_verified", isVerified ? "true" : "false")
        };

        var token = new JwtSecurityToken(
            issuer: _issuer,
            audience: _audience,
            claims: claims,
            notBefore: DateTime.UtcNow.AddSeconds(-5),
            expires: DateTime.UtcNow.AddHours(12),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
