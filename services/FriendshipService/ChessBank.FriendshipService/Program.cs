using ChessBank.FriendshipService.Models;
using ChessBank.Shared.Auth;
using ChessBank.Shared.Persistence;
using ChessBank.Shared.Web;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
const string serviceName = "friendship-service";

builder.AddChessBankServiceDefaults(serviceName);
builder.Services.AddSignalR();
builder.Services.AddSingleton<PresenceTracker>();
builder.Services.AddDbContext<FriendshipDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("SocialDb")));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<FriendshipDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    await DatabaseInitializer.ExecuteWithRetryAsync(db, FriendshipDbContext.SchemaSql, logger);

    var seedEnv = (app.Configuration["SEED_ENVIRONMENT"] ?? "local").ToLowerInvariant();
    if (seedEnv is "local" or "dev")
    {
        var u1 = seedEnv == "dev" ? SeedIds.DevUser1Id : SeedIds.LocalUser1Id;
        var u2 = seedEnv == "dev" ? SeedIds.DevUser2Id : SeedIds.LocalUser2Id;
        var exists = await db.Friendships.AnyAsync(f =>
            (f.RequesterId == u1 && f.AddresseeId == u2) || (f.RequesterId == u2 && f.AddresseeId == u1));
        if (!exists)
        {
            db.Friendships.Add(new FriendshipEntity
            {
                RequesterId = u1,
                AddresseeId = u2,
                Status = "Accepted"
            });
            await db.SaveChangesAsync();
        }
    }
}

app.UseChessBankServiceDefaults(serviceName);
app.MapHub<PresenceHub>("/hubs/presence");
app.Run();
