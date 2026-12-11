/*
  Demo data for TODAY at one branch (UAT only), so the analytics dashboard has something to show.

  Generates finished tickets (Completed, Missed, Cancelled, No-show) and their service logs between the branch
  opening (09:30) and @EndMin (270 = 14:00, never later than the current time). It never creates Waiting or
  Called tickets, so the live queue is not touched.

  Safe by design (same as database/seed-history-demo-data.sql):
    - Every row has an Id starting with the bytes 0xDEADBEEF and WalkInDeviceId = 'seed-history', so it can be
      removed with database/remove-history-demo-data.sql (that script removes all demo rows, any day, any branch).
    - It does NOT write dbo.ML_TRAINING_DATA, the only table the wait-time model trains on.
    - Re-running first removes this branch's earlier demo rows for today only.
    - Ticket numbers continue after any real ticket already issued today.
    - Service times are centred on each service's DefaultAvgServiceMinutes.

  Note: the live wait estimate uses the last 30 completed services of a lane (SERVICE_LOGS). Until real services
  push these out, those averages come from this demo data.

  Parameters: @BranchName (exact name), @Volume (tickets per full day, about 160 gives a busy branch).
*/

USE QMS;
GO

SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @BranchName NVARCHAR(200) = N'Taman Cheras';
DECLARE @Volume FLOAT = 160;
DECLARE @Tag BINARY(4) = 0xDEADBEEF;
DECLARE @NowMyt DATETIME2 = DATEADD(HOUR, 8, SYSUTCDATETIME());
DECLARE @Today DATE = CAST(@NowMyt AS DATE);
DECLARE @MinutesSinceOpen FLOAT = DATEDIFF(MINUTE, DATEADD(MINUTE, 570, CAST(@Today AS DATETIME2)), @NowMyt);
DECLARE @EndMin FLOAT = CASE WHEN @MinutesSinceOpen < 270 THEN @MinutesSinceOpen ELSE 270 END;

IF @EndMin < 60
BEGIN
    RAISERROR('Too early today: less than an hour since the branch opened.', 16, 1);
    RETURN;
END

BEGIN TRANSACTION;

SELECT Id AS BranchId INTO #branches FROM dbo.BRANCHES WHERE Name = @BranchName;
IF (SELECT COUNT(*) FROM #branches) <> 1
BEGIN
    ROLLBACK TRANSACTION;
    RAISERROR('Branch name must match exactly one branch.', 16, 1);
    RETURN;
END

DELETE l FROM dbo.SERVICE_LOGS l
JOIN dbo.QUEUE_TICKETS t ON t.TicketNumber = l.TicketNumber AND t.ServiceTypeId = l.ServiceTypeId
WHERE SUBSTRING(CAST(l.Id AS BINARY(16)), 1, 4) = @Tag AND SUBSTRING(CAST(t.Id AS BINARY(16)), 1, 4) = @Tag
  AND t.ServiceDay = @Today AND t.BranchId IN (SELECT BranchId FROM #branches);
DELETE FROM dbo.QUEUE_TICKETS
WHERE SUBSTRING(CAST(Id AS BINARY(16)), 1, 4) = @Tag AND ServiceDay = @Today AND BranchId IN (SELECT BranchId FROM #branches);

SELECT s.Id AS ServiceId, s.BranchId, s.QueueId, q.TicketPrefix,
       CAST(CASE WHEN s.DefaultAvgServiceMinutes > 0 THEN s.DefaultAvgServiceMinutes ELSE 5 END AS FLOAT) AS AvgMin,
       CAST(12.0 / CASE WHEN s.DefaultAvgServiceMinutes > 0 THEN s.DefaultAvgServiceMinutes ELSE 5 END AS FLOAT) AS W
INTO #svc
FROM dbo.SERVICES s
JOIN dbo.SERVICE_QUEUES q ON q.Id = s.QueueId
JOIN #branches b ON b.BranchId = s.BranchId;

ALTER TABLE #svc ADD SumW FLOAT NULL;
UPDATE x SET x.SumW = t.SumW FROM #svc x CROSS JOIN (SELECT SUM(W) AS SumW FROM #svc) t;

-- Counters that can serve each service (to attribute tickets to counters).
SELECT a.ServiceTypeId AS ServiceId, c.Id AS CounterId,
       ROW_NUMBER() OVER (PARTITION BY a.ServiceTypeId ORDER BY c.Number) AS Rn,
       COUNT(*) OVER (PARTITION BY a.ServiceTypeId) AS Cnt
INTO #sc
FROM dbo.COUNTER_ALLOWED_SERVICES a
JOIN dbo.COUNTERS c ON c.Id = a.CounterId
JOIN #branches b ON b.BranchId = c.BranchId;

-- Tickets per lane in proportion to the lane's share, scaled to the part of the day that has passed.
SELECT sv.ServiceId, sv.QueueId, sv.TicketPrefix, sv.AvgMin, n.n AS Seq,
       (ABS(CHECKSUM(NEWID())) % 999999 + 1) / 1000000.0 AS a,
       (ABS(CHECKSUM(NEWID())) % 999999 + 1) / 1000000.0 AS b,
       (ABS(CHECKSUM(NEWID())) % 999999 + 1) / 1000000.0 AS c,
       (ABS(CHECKSUM(NEWID())) % 999999 + 1) / 1000000.0 AS e,
       (ABS(CHECKSUM(NEWID())) % 999999 + 1) / 1000000.0 AS f,
       (ABS(CHECKSUM(NEWID())) % 999999 + 1) / 1000000.0 AS g,
       (ABS(CHECKSUM(NEWID())) % 999999 + 1) / 1000000.0 AS h,
       (ABS(CHECKSUM(NEWID())) % 999999 + 1) / 1000000.0 AS i,
       ABS(CHECKSUM(NEWID())) AS pick
INTO #raw
FROM #svc sv
CROSS APPLY (
    SELECT CAST(ROUND(@Volume * (@EndMin / 390.0) * sv.W / sv.SumW
                      * (0.8 + 0.4 * ((ABS(CHECKSUM(NEWID(), sv.ServiceId)) % 1000) / 1000.0)), 0) AS INT) AS N
) cnt
JOIN (SELECT TOP (120) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) AS n FROM sys.all_objects a1 CROSS JOIN sys.all_objects a2) n
  ON n.n <= cnt.N;

-- Arrival offset (minutes after opening) with the usual mid-morning peak, kept inside the window.
SELECT r.*,
       CAST(CASE WHEN r.a < 0.35 THEN 1 ELSE 0 END AS BIT) AS IsOnline,
       x.OffMin
INTO #t1
FROM #raw r
CROSS APPLY (
    SELECT CASE
        WHEN r.a < 0.45 THEN 60  + 38 * SQRT(-2 * LOG(r.b)) * COS(2 * PI() * r.c)
        WHEN r.a < 0.85 THEN 215 + 50 * SQRT(-2 * LOG(r.b)) * COS(2 * PI() * r.c)
        ELSE @EndMin * r.b END AS RawOff
) y
CROSS APPLY (SELECT CASE WHEN y.RawOff < 0 THEN 0.0 WHEN y.RawOff > @EndMin - 45 THEN @EndMin - 45 ELSE y.RawOff END AS OffMin) x;

SELECT t.*,
       w.WaitMin,
       CAST(CASE WHEN t.AvgMin * EXP(0.35 * SQRT(-2 * LOG(t.g)) * COS(2 * PI() * t.h) - 0.06) < 1.0 THEN 1.0
                 WHEN t.AvgMin * EXP(0.35 * SQRT(-2 * LOG(t.g)) * COS(2 * PI() * t.h) - 0.06) > 2 * t.AvgMin THEN 2 * t.AvgMin
                 ELSE t.AvgMin * EXP(0.35 * SQRT(-2 * LOG(t.g)) * COS(2 * PI() * t.h) - 0.06) END AS FLOAT) AS SvcMin,
       CASE
           WHEN t.IsOnline = 0 THEN CASE WHEN t.i < 0.92 THEN 3 WHEN t.i < 0.98 THEN 4 ELSE 5 END
           ELSE CASE WHEN t.i < 0.86 THEN 3 WHEN t.i < 0.91 THEN 4 WHEN t.i < 0.95 THEN 5 ELSE 6 END
       END AS State
INTO #t2
FROM #t1 t
CROSS APPLY (
    SELECT CASE WHEN v.W0 < 0.3 THEN 0.3 WHEN v.W0 > 45 THEN 45.0 ELSE v.W0 END AS WaitMin
    FROM (SELECT (3 + 9 * EXP(-POWER((t.OffMin - 215) / 75.0, 2)) + 4 * EXP(-POWER((t.OffMin - 60) / 50.0, 2)))
                 * CASE WHEN t.IsOnline = 1 THEN 0.6 ELSE 1.0 END
                 * EXP(0.55 * SQRT(-2 * LOG(t.e)) * COS(2 * PI() * t.f) - 0.15) AS W0) v
) w;

-- Finish every service before "now": pull the arrival earlier when wait + service would run past the window.
SELECT t.*,
       CAST(CASE WHEN t.IsOnline = 1
                 THEN FLOOR(CASE WHEN t.OffMin > @EndMin - 2 - t.WaitMin - t.SvcMin THEN @EndMin - 2 - t.WaitMin - t.SvcMin ELSE t.OffMin END / 30.0) * 30
                 ELSE CASE WHEN t.OffMin > @EndMin - 2 - t.WaitMin - t.SvcMin THEN @EndMin - 2 - t.WaitMin - t.SvcMin ELSE t.OffMin END END AS FLOAT) AS ArrRaw
INTO #t3
FROM #t2 t;

SELECT t.*, CAST(CASE WHEN t.ArrRaw < 0 THEN 0 ELSE t.ArrRaw END AS FLOAT) AS ArrMin
INTO #t4
FROM #t3 t;

SELECT
    CAST(@Tag + SUBSTRING(CAST(NEWID() AS BINARY(16)), 5, 12) AS UNIQUEIDENTIFIER) AS Id,
    t.ServiceId, t.QueueId, t.TicketPrefix, t.IsOnline, t.State, t.SvcMin, t.WaitMin, t.pick,
    TODATETIMEOFFSET(DATEADD(SECOND, CAST((570 + t.ArrMin) * 60 AS INT), CAST(@Today AS DATETIME2(0))), '+08:00') AS CreatedAt
INTO #t5
FROM #t4 t;

SELECT t.*, ROW_NUMBER() OVER (PARTITION BY t.QueueId ORDER BY t.CreatedAt, t.Id)
            + ISNULL((SELECT MAX(q.EnqueueSequence) FROM dbo.QUEUE_TICKETS q WHERE q.QueueId = t.QueueId AND q.ServiceDay = @Today), 0) AS Rn
INTO #t6
FROM #t5 t;

INSERT dbo.QUEUE_TICKETS
    (Id, BranchId, ServiceTypeId, QueueId, TicketNumber, EntryType, State, BookingId, CreatedAt, CalledAt, ServingStartedAt,
     ServingEndedAt, CounterId, EnqueueSequence, AssignedSlotStart, AssignedSlotEnd, CheckedIn, ServiceDay, WalkInDeviceId, QueueEligibleAt)
SELECT
    t.Id, (SELECT BranchId FROM #branches), t.ServiceId, t.QueueId,
    t.TicketPrefix + RIGHT('000' + CAST(t.Rn AS VARCHAR(10)), 3),
    CASE WHEN t.IsOnline = 1 THEN 0 ELSE 1 END,
    t.State, NULL,
    t.CreatedAt,
    CASE WHEN t.State IN (3, 4) THEN DATEADD(SECOND, CAST(t.WaitMin * 60 AS INT), t.CreatedAt) END,
    CASE WHEN t.State = 3 THEN DATEADD(SECOND, CAST(t.WaitMin * 60 AS INT) + 20 + (t.pick % 70), t.CreatedAt) END,
    CASE WHEN t.State = 3 THEN DATEADD(SECOND, CAST(t.WaitMin * 60 AS INT) + 20 + (t.pick % 70) + CAST(t.SvcMin * 60 AS INT), t.CreatedAt) END,
    CASE WHEN t.State IN (3, 4) THEN sc.CounterId END,
    t.Rn,
    CASE WHEN t.IsOnline = 1 THEN t.CreatedAt END,
    CASE WHEN t.IsOnline = 1 THEN DATEADD(MINUTE, 30, t.CreatedAt) END,
    CASE WHEN t.State = 5 OR t.State = 6 THEN 0 ELSE 1 END,
    @Today, 'seed-history',
    t.CreatedAt
FROM #t6 t
LEFT JOIN #sc sc ON sc.ServiceId = t.ServiceId AND sc.Rn = (t.pick % NULLIF((SELECT MAX(Cnt) FROM #sc z WHERE z.ServiceId = t.ServiceId), 0)) + 1;

INSERT dbo.SERVICE_LOGS (Id, ServiceTypeId, StaffId, CounterId, TicketNumber, StartedAt, EndedAt, DurationSeconds)
SELECT CAST(@Tag + SUBSTRING(CAST(NEWID() AS BINARY(16)), 5, 12) AS UNIQUEIDENTIFIER),
       q.ServiceTypeId, NULL, q.CounterId, q.TicketNumber, q.ServingStartedAt, q.ServingEndedAt,
       DATEDIFF(SECOND, q.ServingStartedAt, q.ServingEndedAt)
FROM dbo.QUEUE_TICKETS q
WHERE SUBSTRING(CAST(q.Id AS BINARY(16)), 1, 4) = @Tag AND q.ServiceDay = @Today
  AND q.BranchId IN (SELECT BranchId FROM #branches) AND q.State = 3
  AND q.ServingStartedAt IS NOT NULL AND q.ServingEndedAt IS NOT NULL;

COMMIT TRANSACTION;

-- Summary
SELECT COUNT(*) AS DemoTicketsToday, MIN(CreatedAt) AS First, MAX(ServingEndedAt) AS LastFinished
FROM dbo.QUEUE_TICKETS WHERE SUBSTRING(CAST(Id AS BINARY(16)), 1, 4) = @Tag AND ServiceDay = @Today AND BranchId IN (SELECT BranchId FROM #branches);
SELECT State, COUNT(*) AS N FROM dbo.QUEUE_TICKETS
WHERE SUBSTRING(CAST(Id AS BINARY(16)), 1, 4) = @Tag AND ServiceDay = @Today AND BranchId IN (SELECT BranchId FROM #branches) GROUP BY State ORDER BY State;
SELECT COUNT(*) AS MlTrainingRowsTotal FROM dbo.ML_TRAINING_DATA;
GO
