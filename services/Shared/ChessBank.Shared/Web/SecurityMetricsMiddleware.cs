using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Prometheus;

namespace ChessBank.Shared.Web;

/// <summary>
/// Records security-relevant HTTP telemetry (auth failures, rate-limit/validation errors,
/// 5xx server faults, and active auth/environment metadata) as Prometheus metrics.
/// </summary>
public sealed partial class SecurityMetricsMiddleware
{
    private static readonly Counter AuthFailures = Metrics.CreateCounter(
        "chessbank_security_auth_failures_total",
        "Total HTTP 401/403 authentication and authorization failures.",
        new CounterConfiguration { LabelNames = new[] { "service", "status", "path_group" } });

    private static readonly Counter ClientErrors = Metrics.CreateCounter(
        "chessbank_security_client_errors_total",
        "Total HTTP 400/429 validation or rate-limit responses.",
        new CounterConfiguration { LabelNames = new[] { "service", "status", "path_group" } });

    private static readonly Counter ServerErrors = Metrics.CreateCounter(
        "chessbank_security_server_errors_total",
        "Total HTTP 5xx server error responses.",
        new CounterConfiguration { LabelNames = new[] { "service", "status", "path_group" } });

    private static readonly Gauge ServiceInfo = Metrics.CreateGauge(
        "chessbank_service_info",
        "ChessBank microservice identity, auth provider, and environment metadata.",
        new GaugeConfiguration { LabelNames = new[] { "service", "auth_provider", "environment" } });

    private readonly RequestDelegate _next;
    private readonly string _serviceName;

    public SecurityMetricsMiddleware(RequestDelegate next, string serviceName)
    {
        _next = next;
        _serviceName = serviceName;

        // Pre-initialize baseline zero counters so Prometheus/Grafana always have series.
        AuthFailures.WithLabels(serviceName, "401", "/api").Inc(0);
        AuthFailures.WithLabels(serviceName, "403", "/api").Inc(0);
        ServerErrors.WithLabels(serviceName, "500", "/api").Inc(0);
    }

    public static void RegisterServiceInfo(string serviceName, string authProvider, string environment)
    {
        ServiceInfo.WithLabels(serviceName, authProvider, environment).Set(1);
    }

    public async Task InvokeAsync(HttpContext context)
    {
        await _next(context);

        var statusCode = context.Response.StatusCode;
        var path = context.Request.Path.Value ?? "/";

        if (path.Equals("/metrics", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/health", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (statusCode is 401 or 403)
        {
            AuthFailures.WithLabels(_serviceName, statusCode.ToString(), NormalizePathGroup(path)).Inc();
        }
        else if (statusCode is 400 or 429)
        {
            ClientErrors.WithLabels(_serviceName, statusCode.ToString(), NormalizePathGroup(path)).Inc();
        }
        else if (statusCode >= 500)
        {
            ServerErrors.WithLabels(_serviceName, statusCode.ToString(), NormalizePathGroup(path)).Inc();
        }
    }

    private static string NormalizePathGroup(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return "/";
        }

        var normalized = new List<string>(3);
        foreach (var segment in segments.Take(3))
        {
            if (Guid.TryParse(segment, out _) || NumericSegmentRegex().IsMatch(segment))
            {
                normalized.Add(":id");
            }
            else
            {
                normalized.Add(segment.ToLowerInvariant());
            }
        }

        return "/" + string.Join('/', normalized);
    }

    [GeneratedRegex(@"^\d+$")]
    private static partial Regex NumericSegmentRegex();
}
