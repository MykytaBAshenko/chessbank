using ChessBank.ChessRoomService.Models;
using ChessBank.ChessRoomService.Services;
using ChessBank.Shared.Persistence;
using ChessBank.Shared.Web;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
const string serviceName = "chess-room-service";

builder.AddChessBankServiceDefaults(serviceName);
builder.Services.AddSignalR();
builder.Services.AddDbContext<ChessDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("SocialDb")));

builder.Services.AddHttpClient<IBalanceEscrowClient, HttpBalanceEscrowClient>(c =>
{
    c.BaseAddress = new Uri(builder.Configuration["Services:BalanceUrl"] ?? "http://balance-service:8080");
});

builder.Services.AddScoped<ChessGameLifecycleService>();
builder.Services.AddHostedService<OutboxPublisherWorker<ChessDbContext>>();
builder.Services.AddHostedService<ChessTimerWorker>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ChessDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    await DatabaseInitializer.ExecuteWithRetryAsync(db, ChessDbContext.SchemaSql, logger);
}

app.UseChessBankServiceDefaults(serviceName);
app.MapHub<ChessHub>("/hubs/chess");
app.Run();
