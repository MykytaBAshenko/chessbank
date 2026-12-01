using System.ComponentModel.DataAnnotations;
using ChessBank.Shared.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.AdminManagementService.Models;

public sealed class AdminAuditLogEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AdminUserId { get; set; }
    [MaxLength(64)]
    public string AdminUsername { get; set; } = string.Empty;
    [MaxLength(100)]
    public string Action { get; set; } = string.Empty;
    [MaxLength(100)]
    public string TargetType { get; set; } = string.Empty;
    [MaxLength(100)]
    public string TargetId { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AdminDbContext : DbContext
{
    public AdminDbContext(DbContextOptions<AdminDbContext> options) : base(options) { }
    public DbSet<AdminAuditLogEntity> AuditLogs => Set<AdminAuditLogEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AdminAuditLogEntity>(e =>
        {
            e.ToTable("admin_audit_logs");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.CreatedAtUtc);
        });
    }

    public const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS admin_audit_logs (
            "Id" uuid PRIMARY KEY,
            "AdminUserId" uuid NOT NULL,
            "AdminUsername" varchar(64) NOT NULL DEFAULT '',
            "Action" varchar(100) NOT NULL,
            "TargetType" varchar(100) NOT NULL,
            "TargetId" varchar(100) NOT NULL DEFAULT '',
            "Details" text NOT NULL DEFAULT '',
            "CreatedAtUtc" timestamptz NOT NULL DEFAULT now()
        );

        CREATE INDEX IF NOT EXISTS ix_admin_audit_created ON admin_audit_logs ("CreatedAtUtc" DESC);
        """;
}

[Authorize(Roles = ChessBankRoles.Admin)]
public sealed class AdminHub : Hub
{
}
