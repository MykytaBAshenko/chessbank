using ChessBank.ChatService.Models;
using ChessBank.Shared.Auth;
using ChessBank.Shared.Persistence;
using ChessBank.Shared.Web;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
const string serviceName = "chat-service";

builder.AddChessBankServiceDefaults(serviceName);
builder.Services.AddSignalR();
builder.Services.AddDbContext<ChatDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("SocialDb")));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    await DatabaseInitializer.ExecuteWithRetryAsync(db, ChatDbContext.SchemaSql, logger);

    var seedEnv = (app.Configuration["SEED_ENVIRONMENT"] ?? "local").ToLowerInvariant();
    if (seedEnv is "local" or "dev")
    {
        var u1 = seedEnv == "dev" ? SeedIds.DevUser1Id : SeedIds.LocalUser1Id;
        var u2 = seedEnv == "dev" ? SeedIds.DevUser2Id : SeedIds.LocalUser2Id;
        var prefix = seedEnv == "dev" ? "dev" : "local";

        if (!await db.Rooms.AnyAsync(r => r.RoomType == "Direct"))
        {
            var room = new ChatRoomEntity
            {
                RoomType = "Direct",
                Name = $"Direct: {prefix}user1 & {prefix}user2"
            };
            db.Rooms.Add(room);
            db.Members.Add(new ChatRoomMemberEntity { RoomId = room.Id, UserId = u1, Username = $"{prefix}user1" });
            db.Members.Add(new ChatRoomMemberEntity { RoomId = room.Id, UserId = u2, Username = $"{prefix}user2" });
            db.Messages.Add(new ChatMessageEntity
            {
                RoomId = room.Id,
                SenderUserId = u1,
                SenderUsername = $"{prefix}user1",
                Content = "Hey! Ready for a staked chess match?"
            });
            await db.SaveChangesAsync();
        }
    }
}

app.UseChessBankServiceDefaults(serviceName);
app.MapHub<ChatHub>("/hubs/chat");
app.Run();
