using ChessBank.Shared.Auth;
using ChessBank.UserManagementService.Data;
using ChessBank.UserManagementService.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.UserManagementService.Services;

public static class UserDataSeeder
{
    public static async Task SeedAsync(
        UsersDbContext db,
        IPasswordHasher<UserEntity> hasher,
        IConfiguration configuration,
        ILogger logger)
    {
        var seedEnv = (configuration["SEED_ENVIRONMENT"] ?? configuration["ChessBank:SeedEnvironment"] ?? "local").ToLowerInvariant();
        if (seedEnv is not ("local" or "dev"))
        {
            logger.LogInformation("Skipping default user seeding for environment {SeedEnv}", seedEnv);
            return;
        }

        var prefix = seedEnv == "dev" ? "dev" : "local";
        var user1Id = seedEnv == "dev" ? SeedIds.DevUser1Id : SeedIds.LocalUser1Id;
        var user2Id = seedEnv == "dev" ? SeedIds.DevUser2Id : SeedIds.LocalUser2Id;
        var adminId = seedEnv == "dev" ? SeedIds.DevAdminId : SeedIds.LocalAdminId;

        var seeds = new[]
        {
            new UserEntity
            {
                Id = user1Id,
                Username = $"{prefix}user1",
                Email = $"{prefix}user1@chessbank.local",
                Phone = "+1-555-0101",
                FirstName = "Alice",
                LastName = "Kasparova",
                DateOfBirth = "1995-04-12",
                Address = "101 Grandmaster Ave, New York, NY",
                Role = ChessBankRoles.User,
                IsVerified = true,
                VerificationStatus = "Verified",
                VerificationNotes = "Pre-approved seeded user",
                IsActive = true
            },
            new UserEntity
            {
                Id = user2Id,
                Username = $"{prefix}user2",
                Email = $"{prefix}user2@chessbank.local",
                Phone = "+1-555-0102",
                FirstName = "Bob",
                LastName = "Carlsen",
                DateOfBirth = "1993-11-30",
                Address = "202 Queen Gambit Blvd, Oslo",
                Role = ChessBankRoles.User,
                IsVerified = true,
                VerificationStatus = "Verified",
                VerificationNotes = "Pre-approved seeded user",
                IsActive = true
            },
            new UserEntity
            {
                Id = adminId,
                Username = $"{prefix}admin",
                Email = $"{prefix}admin@chessbank.local",
                Phone = "+1-555-0199",
                FirstName = "System",
                LastName = "Administrator",
                DateOfBirth = "1990-01-01",
                Address = "ChessBank HQ",
                Role = ChessBankRoles.Admin,
                IsVerified = true,
                VerificationStatus = "Verified",
                VerificationNotes = "Seeded platform admin",
                IsActive = true
            }
        };

        foreach (var seed in seeds)
        {
            var exists = await db.Users.AnyAsync(u => u.Id == seed.Id || u.Username == seed.Username);
            if (!exists)
            {
                seed.PasswordHash = hasher.HashPassword(seed, "password");
                db.Users.Add(seed);
                logger.LogInformation("Seeded user {Username} ({Role})", seed.Username, seed.Role);
            }
        }

        await db.SaveChangesAsync();
    }
}
