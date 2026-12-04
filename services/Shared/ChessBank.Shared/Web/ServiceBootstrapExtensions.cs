using ChessBank.Shared.Auth;
using ChessBank.Shared.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi.Models;
using Prometheus;

namespace ChessBank.Shared.Web;

public static class ServiceBootstrapExtensions
{
    public static WebApplicationBuilder AddChessBankServiceDefaults(
        this WebApplicationBuilder builder,
        string serviceName)
    {
        builder.Services.AddControllers();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(c =>
        {
            c.SwaggerDoc("v1", new OpenApiInfo { Title = serviceName, Version = "v1" });
            c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Name = "Authorization",
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                In = ParameterLocation.Header
            });
            c.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecurityScheme
                    {
                        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
                    },
                    Array.Empty<string>()
                }
            });
        });

        builder.Services.AddCors(options =>
        {
            options.AddDefaultPolicy(policy =>
            {
                var origins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
                              ?? new[] { "http://localhost:4200", "http://localhost:4201", "http://localhost:8080" };
                policy.WithOrigins(origins)
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .AllowCredentials();
            });
        });

        builder.Services.AddChessBankAuthentication(builder.Configuration);
        builder.Services.AddSingleton<IKafkaProducer, KafkaProducer>();
        builder.Services.AddHealthChecks();

        return builder;
    }

    public static WebApplication UseChessBankServiceDefaults(this WebApplication app, string serviceName)
    {
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseMiddleware<GlobalExceptionMiddleware>();

        var authProvider = app.Configuration["Auth:Provider"] ?? "LocalJwt";
        var seedEnv = app.Configuration["SEED_ENVIRONMENT"] ?? app.Environment.EnvironmentName;
        SecurityMetricsMiddleware.RegisterServiceInfo(serviceName, authProvider, seedEnv);
        app.UseMiddleware<SecurityMetricsMiddleware>(serviceName);
        app.UseHttpMetrics();

        if (!app.Environment.IsProduction())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.UseCors();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapControllers();
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = async (ctx, _) =>
            {
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync($"{{\"status\":\"alive\",\"service\":\"{serviceName}\"}}");
            }
        });

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            ResponseWriter = async (ctx, report) =>
            {
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync(
                    $"{{\"status\":\"{report.Status}\",\"service\":\"{serviceName}\"}}");
            }
        });

        app.MapMetrics("/metrics");

        return app;
    }
}
