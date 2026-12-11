using Microsoft.EntityFrameworkCore;
using QMS.Infrastructure.Persistence;

namespace QMS.Api.Services;

/// <summary>
/// Startup safety net for existing databases (EnsureCreated never alters an existing table):
/// adds CUSTOMERS.ExpoPushToken if missing, same statement as database/add-customer-expo-push-token.sql.
/// </summary>
public static class ExpoPushTokenSchemaEnsure
{
    public static async Task EnsureAsync(QmsDbContext db, ILogger logger, CancellationToken ct = default)
    {
        if (!db.Database.IsRelational()) return;
        try
        {
            await db.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.CUSTOMERS', N'U') IS NOT NULL
                   AND COL_LENGTH(N'dbo.CUSTOMERS', N'ExpoPushToken') IS NULL
                    ALTER TABLE dbo.CUSTOMERS ADD ExpoPushToken NVARCHAR(200) NULL;
                """, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "CUSTOMERS.ExpoPushToken ensure failed; run database/add-customer-expo-push-token.sql.");
        }
    }
}
