using System.Text.Json;
using ChessBank.BalanceService.Data;
using ChessBank.BalanceService.Models;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.BalanceService.Services;

public interface IExchangeRateService
{
    Task<FxRateDto> GetCurrentRateAsync(bool forceRefresh = false, CancellationToken ct = default);
    Task<FxRateDto> UpdateAdminRateAsync(UpdateFxRateRequest req, string adminUsername, CancellationToken ct = default);
    Task<(decimal Rate, FxRateDto Snapshot)> GetConversionRateAsync(string fromCurrency, string toCurrency, CancellationToken ct = default);
}

public sealed class ExchangeRateService : IExchangeRateService
{
    private readonly BalancesDbContext _db;
    private readonly IHttpClientFactory _httpFactory;
    private readonly ILogger<ExchangeRateService> _logger;

    public ExchangeRateService(
        BalancesDbContext db,
        IHttpClientFactory httpFactory,
        ILogger<ExchangeRateService> logger)
    {
        _db = db;
        _httpFactory = httpFactory;
        _logger = logger;
    }

    public async Task<FxRateDto> GetCurrentRateAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        var setting = await GetOrCreateSettingAsync(ct);
        var stale = setting.LastFetchedAtUtc is null || (DateTimeOffset.UtcNow - setting.LastFetchedAtUtc.Value) > TimeSpan.FromMinutes(15);

        if (forceRefresh || (string.Equals(setting.Mode, "Live", StringComparison.OrdinalIgnoreCase) && stale))
        {
            var fetched = await TryFetchLiveEurToUsdAsync(ct);
            if (fetched is not null)
            {
                setting.LiveEurToUsd = fetched.Value.Rate;
                setting.LiveSource = fetched.Value.Source;
                setting.LastFetchedAtUtc = DateTimeOffset.UtcNow;
                setting.UpdatedAtUtc = DateTimeOffset.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
        }

        return ToDto(setting);
    }

    public async Task<FxRateDto> UpdateAdminRateAsync(UpdateFxRateRequest req, string adminUsername, CancellationToken ct = default)
    {
        var mode = (req.Mode ?? string.Empty).Trim();
        bool isManual;
        if (string.Equals(mode, "Manual", StringComparison.OrdinalIgnoreCase))
            isManual = true;
        else if (string.Equals(mode, "Live", StringComparison.OrdinalIgnoreCase))
            isManual = false;
        else
            throw new ArgumentException("Mode must be Live or Manual.");

        var setting = await GetOrCreateSettingAsync(ct);
        if (isManual)
        {
            if (!req.ManualEurToUsd.HasValue || req.ManualEurToUsd.Value <= 0.01m || req.ManualEurToUsd.Value >= 100m)
                throw new ArgumentException("Manual EUR to USD rate must be between 0.01 and 100.");

            setting.Mode = "Manual";
            setting.ManualEurToUsd = Math.Round(req.ManualEurToUsd.Value, 6, MidpointRounding.AwayFromZero);
            setting.UpdatedBy = string.IsNullOrWhiteSpace(adminUsername) ? "admin" : adminUsername;
            setting.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            return ToDto(setting);
        }

        setting.Mode = "Live";
        setting.UpdatedBy = string.IsNullOrWhiteSpace(adminUsername) ? "admin" : adminUsername;
        setting.UpdatedAtUtc = DateTimeOffset.UtcNow;
        var fetched = await TryFetchLiveEurToUsdAsync(ct);
        if (fetched is not null)
        {
            setting.LiveEurToUsd = fetched.Value.Rate;
            setting.LiveSource = fetched.Value.Source;
            setting.LastFetchedAtUtc = DateTimeOffset.UtcNow;
        }
        await _db.SaveChangesAsync(ct);
        return ToDto(setting);
    }

    public async Task<(decimal Rate, FxRateDto Snapshot)> GetConversionRateAsync(
        string fromCurrency,
        string toCurrency,
        CancellationToken ct = default)
    {
        var from = BalanceProcessor.NormalizeCurrency(fromCurrency);
        var to = BalanceProcessor.NormalizeCurrency(toCurrency);
        var snapshot = await GetCurrentRateAsync(forceRefresh: false, ct);

        if (from == to)
            return (1m, snapshot);

        var rate = from == "EUR" && to == "USD"
            ? snapshot.EffectiveEurToUsd
            : snapshot.EffectiveUsdToEur;
        return (rate, snapshot);
    }

    private async Task<FxRateSettingEntity> GetOrCreateSettingAsync(CancellationToken ct)
    {
        var setting = await _db.FxRateSettings.FirstOrDefaultAsync(x => x.Id == 1, ct);
        if (setting is not null) return setting;

        setting = new FxRateSettingEntity
        {
            Id = 1,
            Mode = "Live",
            LiveEurToUsd = 1.085000m,
            ManualEurToUsd = 1.085000m,
            LiveSource = "Default",
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };
        _db.FxRateSettings.Add(setting);
        await _db.SaveChangesAsync(ct);
        return setting;
    }

    private async Task<(decimal Rate, string Source)?> TryFetchLiveEurToUsdAsync(CancellationToken ct)
    {
        var sources = new (string Url, string Label)[]
        {
            ("https://api.frankfurter.dev/v1/latest?base=EUR&symbols=USD", "Frankfurter (ECB)"),
            ("https://open.er-api.com/v6/latest/EUR", "Open ExchangeRate API")
        };

        var client = _httpFactory.CreateClient("FxRates");
        foreach (var (url, label) in sources)
        {
            try
            {
                using var resp = await client.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode) continue;

                var json = await resp.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("rates", out var rates) &&
                    rates.TryGetProperty("USD", out var usdProp) &&
                    usdProp.TryGetDecimal(out var usdRate) &&
                    usdRate > 0.01m && usdRate < 100m)
                {
                    return (Math.Round(usdRate, 6, MidpointRounding.AwayFromZero), label);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed fetching live FX rate from {Source}", label);
            }
        }

        return null;
    }

    public static FxRateDto ToDto(FxRateSettingEntity s)
    {
        var eurToUsd = string.Equals(s.Mode, "Manual", StringComparison.OrdinalIgnoreCase) && s.ManualEurToUsd > 0
            ? s.ManualEurToUsd
            : (s.LiveEurToUsd > 0 ? s.LiveEurToUsd : 1.085m);
        var usdToEur = Math.Round(1m / eurToUsd, 6, MidpointRounding.AwayFromZero);

        return new FxRateDto(
            s.Mode,
            eurToUsd,
            usdToEur,
            s.LiveEurToUsd,
            s.ManualEurToUsd,
            s.LiveSource,
            s.LastFetchedAtUtc,
            s.UpdatedBy,
            s.UpdatedAtUtc,
            BalanceProcessor.FixedCommissionAmount,
            BalanceProcessor.PercentCommissionRate);
    }
}
