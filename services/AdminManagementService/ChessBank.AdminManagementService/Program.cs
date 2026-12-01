using ChessBank.AdminManagementService.Models;
using ChessBank.Shared.Persistence;
using ChessBank.Shared.Web;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
const string serviceName = "admin-management-service";

builder.AddChessBankServiceDefaults(serviceName);
builder.Services.AddSignalR();
builder.Services.AddDbContext<AdminDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("UsersDb")));

void AddServiceClient(string name, string configKey, string defaultUrl)
{
    builder.Services.AddHttpClient(name, c =>
        c.BaseAddress = new Uri(builder.Configuration[configKey] ?? defaultUrl));
}

AddServiceClient("UserService", "Services:UserUrl", "http://user-management-service:8080");
AddServiceClient("BalanceService", "Services:BalanceUrl", "http://balance-service:8080");
AddServiceClient("VerificationService", "Services:VerificationUrl", "http://verification-service:8080");
AddServiceClient("NotificationService", "Services:NotificationUrl", "http://notification-service:8080");
AddServiceClient("ChatService", "Services:ChatUrl", "http://chat-service:8080");
AddServiceClient("ChessService", "Services:ChessUrl", "http://chess-room-service:8080");
AddServiceClient("FriendshipService", "Services:FriendshipUrl", "http://friendship-service:8080");

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    await DatabaseInitializer.ExecuteWithRetryAsync(db, AdminDbContext.SchemaSql, logger);
}

app.UseChessBankServiceDefaults(serviceName);
app.MapHub<AdminHub>("/hubs/admin");
app.Run();
