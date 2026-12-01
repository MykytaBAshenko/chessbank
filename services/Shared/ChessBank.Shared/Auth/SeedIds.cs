namespace ChessBank.Shared.Auth;

public static class ChessBankRoles
{
    public const string Admin = "Admin";
    public const string User = "User";
}

public static class SeedIds
{
    // Deterministic user IDs for local/dev seed data across all services
    public static readonly Guid LocalUser1Id = Guid.Parse("11111111-1111-1111-1111-111111111101");
    public static readonly Guid LocalUser2Id = Guid.Parse("11111111-1111-1111-1111-111111111102");
    public static readonly Guid LocalAdminId = Guid.Parse("11111111-1111-1111-1111-111111111199");

    public static readonly Guid DevUser1Id = Guid.Parse("22222222-2222-2222-2222-222222222201");
    public static readonly Guid DevUser2Id = Guid.Parse("22222222-2222-2222-2222-222222222202");
    public static readonly Guid DevAdminId = Guid.Parse("22222222-2222-2222-2222-222222222299");
}
