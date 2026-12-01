using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace ChessBank.Shared.Auth;

public static class ChessBankAuthExtensions
{
    public const string DefaultSigningKey = "ChessBankLocalDevSuperSecretSigningKey_ChangeInProd_2026!";

    public static IServiceCollection AddChessBankAuthentication(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var provider = configuration["Auth:Provider"] ?? "LocalJwt";
        var issuer = configuration["Auth:Issuer"] ?? "https://chessbank.local";
        var audience = configuration["Auth:Audience"] ?? "chessbank-api";
        var signingKey = configuration["Auth:SigningKey"] ?? DefaultSigningKey;

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                if (string.Equals(provider, "Okta", StringComparison.OrdinalIgnoreCase))
                {
                    options.Authority = configuration["Auth:Authority"]
                        ?? throw new InvalidOperationException("Auth:Authority is required when Auth:Provider=Okta");
                    options.Audience = audience;
                    options.RequireHttpsMetadata = true;
                }
                else
                {
                    options.RequireHttpsMetadata = false;
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuer = issuer,
                        ValidateAudience = true,
                        ValidAudience = audience,
                        ValidateLifetime = true,
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
                        RoleClaimType = ClaimTypes.Role,
                        NameClaimType = ClaimTypes.Name,
                        ClockSkew = TimeSpan.FromMinutes(1)
                    };
                }

                // Allow SignalR WebSocket/SSE clients to send JWT via query string
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        var accessToken = context.Request.Query["access_token"];
                        var path = context.HttpContext.Request.Path;
                        if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
                        {
                            context.Token = accessToken;
                        }
                        return Task.CompletedTask;
                    }
                };
            });

        services.AddAuthorization(options =>
        {
            options.AddPolicy("AdminOnly", policy => policy.RequireRole(ChessBankRoles.Admin));
        });

        return services;
    }

    public static Guid GetUserId(this ClaimsPrincipal principal)
    {
        var sub = principal.FindFirstValue(ClaimTypes.NameIdentifier)
                  ?? principal.FindFirstValue("sub")
                  ?? throw new UnauthorizedAccessException("Missing user ID claim.");
        return Guid.Parse(sub);
    }

    public static string GetUsername(this ClaimsPrincipal principal)
    {
        return principal.FindFirstValue(ClaimTypes.Name)
               ?? principal.FindFirstValue("unique_name")
               ?? principal.FindFirstValue("preferred_username")
               ?? string.Empty;
    }

    public static string GetEmail(this ClaimsPrincipal principal)
    {
        return principal.FindFirstValue(ClaimTypes.Email)
               ?? principal.FindFirstValue("email")
               ?? string.Empty;
    }

    public static string GetRole(this ClaimsPrincipal principal)
    {
        return principal.FindFirstValue(ClaimTypes.Role) ?? ChessBankRoles.User;
    }
}
