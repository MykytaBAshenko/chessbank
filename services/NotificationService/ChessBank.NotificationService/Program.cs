using ChessBank.NotificationService.Data;
using ChessBank.NotificationService.Services;
using ChessBank.Shared.Persistence;
using ChessBank.Shared.Web;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
const string serviceName = "notification-service";

builder.AddChessBankServiceDefaults(serviceName);
builder.Services.AddSignalR();
builder.Services.AddDbContext<NotificationsDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("NotificationsDb")));

builder.Services.AddSingleton<IEmailSender, MailKitEmailSender>();
builder.Services.AddScoped<INotificationProcessor, NotificationProcessor>();
builder.Services.AddHostedService<NotificationDispatchConsumer>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    await DatabaseInitializer.ExecuteWithRetryAsync(db, NotificationsDbContext.SchemaSql, logger);
}

app.UseChessBankServiceDefaults(serviceName);
app.MapHub<NotificationsHub>("/hubs/notifications");
app.Run();
