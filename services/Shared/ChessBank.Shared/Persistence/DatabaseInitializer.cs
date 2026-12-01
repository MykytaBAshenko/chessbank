using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ChessBank.Shared.Persistence;

public static class DatabaseInitializer
{
    public static async Task ExecuteWithRetryAsync(
        DbContext db,
        string ddlSql,
        ILogger logger,
        CancellationToken ct = default)
    {
        const int maxRetries = 20;
        for (var attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                await db.Database.ExecuteSqlRawAsync(ddlSql, ct);
                return;
            }
            catch (Exception ex) when (attempt < maxRetries)
            {
                logger.LogWarning("Database not ready yet (attempt {Attempt}/{MaxRetries}): {Message}",
                    attempt, maxRetries, ex.Message);
                await Task.Delay(2000, ct);
            }
        }

        await db.Database.ExecuteSqlRawAsync(ddlSql, ct);
    }
}
