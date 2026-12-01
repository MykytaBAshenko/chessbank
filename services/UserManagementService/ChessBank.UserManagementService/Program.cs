using ChessBank.Shared.Auth;
using ChessBank.Shared.Persistence;
using ChessBank.Shared.Web;
using ChessBank.UserManagementService.Data;
using ChessBank.UserManagementService.Models;
using ChessBank.UserManagementService.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
const string serviceName = "user-management-service";

builder.AddChessBankServiceDefaults(serviceName);
builder.Services.AddDbContext<UsersDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("UsersDb")));

builder.Services.AddSingleton<IPasswordHasher<UserEntity>, PasswordHasher<UserEntity>>();
builder.Services.AddSingleton<IJwtTokenService, JwtTokenService>();
builder.Services.AddHostedService<OutboxPublisherWorker<UsersDbContext>>();
builder.Services.AddHostedService<VerificationCompletedConsumer>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<UsersDbContext>();
    var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<UserEntity>>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");

    await DatabaseInitializer.ExecuteWithRetryAsync(db, UsersDbContext.SchemaSql, logger);
    await UserDataSeeder.SeedAsync(db, hasher, app.Configuration, logger);
}

app.UseChessBankServiceDefaults(serviceName);
app.Run();
