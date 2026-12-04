using ChessBank.BalanceService.Data;
using ChessBank.BalanceService.Services;
using ChessBank.Shared.Persistence;
using ChessBank.Shared.Web;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
const string serviceName = "balance-service";

builder.AddChessBankServiceDefaults(serviceName);
builder.Services.AddSignalR();

builder.Services.AddDbContext<BalancesDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("BalancesDb")));
builder.Services.AddDbContext<TransactionsDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("TransactionsDb")));
builder.Services.AddDbContext<CheatcodesDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("CheatcodesDb")));

builder.Services.AddHttpClient("FxRates", c => c.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddSingleton<IBalanceNotifier, SignalRBalanceNotifier>();
builder.Services.AddScoped<IExchangeRateService, ExchangeRateService>();
builder.Services.AddScoped<BalanceProcessor>();
builder.Services.AddHostedService<OutboxPublisherWorker<BalancesDbContext>>();
builder.Services.AddHostedService<UserRegisteredBalanceConsumer>();
builder.Services.AddHostedService<BalanceTransactionConsumer>();
builder.Services.AddHostedService<ChessGameCompletedConsumer>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var balancesDb = scope.ServiceProvider.GetRequiredService<BalancesDbContext>();
    var transactionsDb = scope.ServiceProvider.GetRequiredService<TransactionsDbContext>();
    var cheatcodesDb = scope.ServiceProvider.GetRequiredService<CheatcodesDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");

    await DatabaseInitializer.ExecuteWithRetryAsync(balancesDb, BalancesDbContext.SchemaSql, logger);
    await DatabaseInitializer.ExecuteWithRetryAsync(transactionsDb, TransactionsDbContext.SchemaSql, logger);
    await DatabaseInitializer.ExecuteWithRetryAsync(cheatcodesDb, CheatcodesDbContext.SchemaSql, logger);
    await BalanceDataSeeder.SeedAsync(balancesDb, transactionsDb, cheatcodesDb, app.Configuration, logger);
}

app.UseChessBankServiceDefaults(serviceName);
app.MapHub<BalanceHub>("/hubs/balance");
app.Run();
