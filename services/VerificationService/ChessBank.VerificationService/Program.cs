using ChessBank.Shared.Persistence;
using ChessBank.Shared.Web;
using ChessBank.VerificationService.Data;
using ChessBank.VerificationService.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
const string serviceName = "verification-service";

builder.AddChessBankServiceDefaults(serviceName);
builder.Services.AddHttpClient("AzureVision");
builder.Services.AddHttpClient("AwsAiVerify", c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddDbContext<VerificationDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("UsersDb")));

builder.Services.AddSingleton<IBlobStorageService, AzureBlobStorageService>();
builder.Services.AddSingleton<AzureAiVisionAnalyzer>();
builder.Services.AddSingleton<IDocumentVerificationAnalyzer, AwsAiVerificationAnalyzer>();
builder.Services.AddHostedService<VerificationRequestedConsumer>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<VerificationDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    await DatabaseInitializer.ExecuteWithRetryAsync(db, VerificationDbContext.SchemaSql, logger);
}

app.UseChessBankServiceDefaults(serviceName);
app.Run();
