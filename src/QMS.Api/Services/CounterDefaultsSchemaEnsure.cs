using Microsoft.EntityFrameworkCore;
using QMS.Infrastructure.Persistence;

namespace QMS.Api.Services;

/// <summary>
/// Startup safety net for existing databases (EnsureCreated never adds tables to an existing database): creates the
/// default-counter-schedule tables if missing. Same statements as database/migrations/20261205_counter_defaults.sql.
/// </summary>
public static class CounterDefaultsSchemaEnsure
{
    public static async Task EnsureAsync(QmsDbContext db, ILogger logger, CancellationToken ct = default)
    {
        if (!db.Database.IsRelational()) return;
        try
        {
            await db.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.COUNTER_DEFAULTS', N'U') IS NULL
                    CREATE TABLE dbo.COUNTER_DEFAULTS (
                        CounterId UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
                        StaffId UNIQUEIDENTIFIER NULL,
                        DedicatedServiceTypeId UNIQUEIDENTIFIER NULL,
                        CONSTRAINT FK_COUNTER_DEFAULTS_COUNTERS FOREIGN KEY (CounterId)
                            REFERENCES dbo.COUNTERS (Id) ON DELETE CASCADE,
                        CONSTRAINT FK_COUNTER_DEFAULTS_STAFF FOREIGN KEY (StaffId)
                            REFERENCES dbo.STAFF (Id)
                    );
                IF OBJECT_ID(N'dbo.COUNTER_DEFAULT_SERVICES', N'U') IS NULL
                    CREATE TABLE dbo.COUNTER_DEFAULT_SERVICES (
                        CounterId UNIQUEIDENTIFIER NOT NULL,
                        ServiceTypeId UNIQUEIDENTIFIER NOT NULL,
                        CONSTRAINT PK_COUNTER_DEFAULT_SERVICES PRIMARY KEY (CounterId, ServiceTypeId),
                        CONSTRAINT FK_COUNTER_DEFAULT_SERVICES_DEFAULTS FOREIGN KEY (CounterId)
                            REFERENCES dbo.COUNTER_DEFAULTS (CounterId) ON DELETE CASCADE,
                        CONSTRAINT FK_COUNTER_DEFAULT_SERVICES_SERVICES FOREIGN KEY (ServiceTypeId)
                            REFERENCES dbo.SERVICES (Id)
                    );
                IF OBJECT_ID(N'dbo.BRANCH_COUNTER_DEFAULT_STATE', N'U') IS NULL
                    CREATE TABLE dbo.BRANCH_COUNTER_DEFAULT_STATE (
                        BranchId UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
                        AutoApplyEnabled BIT NOT NULL CONSTRAINT DF_BCDS_AutoApply DEFAULT (1),
                        LastAppliedDate DATE NULL,
                        CONSTRAINT FK_BCDS_BRANCHES FOREIGN KEY (BranchId)
                            REFERENCES dbo.BRANCHES (Id) ON DELETE CASCADE
                    );
                """, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Counter defaults table ensure failed; run database/migrations/20261205_counter_defaults.sql.");
        }
    }
}
