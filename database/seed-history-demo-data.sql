/*
  Demo history for the manager analytics pages (UAT only).

  Generates synthetic QUEUE_TICKETS + SERVICE_LOGS for the past @Days weekdays so the analytics charts are not empty.

  Safe by design:
    - Every generated row has an Id starting with the bytes 0xDEADBEEF, so it can be found and removed (see
      database/remove-history-demo-data.sql). Tickets also carry WalkInDeviceId = 'seed-history'.
    - It does NOT write dbo.ML_TRAINING_DATA, which is the only table the wait-time model trains on
      (ml/train_wait_model.py and deploy/ml/retrain.py read ML_TRAINING_DATA only). So this data is never trained on.
    - Only past days are generated (never today). Re-running first deletes the previous demo rows.
    - Service durations are centred on each service's DefaultAvgServiceMinutes, so the rolling service-time
      average (which reads SERVICE_LOGS) stays close to the default and live wait estimates are not skewed.

  Shape: Mon-Fri 09:30-16:00 (Malaysia, +08:00). Arrivals peak mid-morning, lunch time and mid-afternoon.
  Longer waits at the peaks; Mondays and Fridays are busier; each branch has its own size factor.
  Outcomes: walk-in 92% completed / 6% missed / 2% cancelled; online (35%) 86% / 5% / 4% / 5% no-show.

  Parameters: @Days (weekdays looked back over 14 calendar days by default), @MaxBranches (use a small number to test).
*/

USE QMS;
GO

SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Days INT = 14;
DECLARE @MaxBranches INT = 100000;
DECLARE @Tag BINARY(4) = 0xDEADBEEF;
DECLARE @TodayMyt DATE = CAST(DATEADD(HOUR, 8, SYSUTCDATETIME()) AS DATE);

BEGIN TRANSACTION;

DELETE FROM dbo.SERVICE_LOGS WHERE SUBSTRING(CAST(Id AS BINARY(16)), 1, 4) = @Tag;
DELETE FROM dbo.QUEUE_TICKETS WHERE SUBSTRING(CAST(Id AS BINARY(16)), 1, 4) = @Tag;

-- Weekdays only (1900-01-01 was a Monday, so 0 = Mon .. 4 = Fri).
SELECT d.D, d.Dow,
       CAST(CASE d.Dow WHEN 0 THEN 1.15 WHEN 1 THEN 1.0 WHEN 2 THEN 0.95 WHEN 3 THEN 1.0 ELSE 1.25 END AS FLOAT) AS DayFactor
INTO #days
FROM (
    SELECT DATEADD(DAY, -v.n, @TodayMyt) AS D, (DATEDIFF(DAY, '19000101', DATEADD(DAY, -v.n, @TodayMyt)) % 7) AS Dow
    FROM (SELECT TOP (@Days) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) AS n FROM sys.all_objects) v
) d
WHERE d.Dow < 5;

SELECT TOP (@MaxBranches) b.Id AS BranchId,
       CAST(0.5 + (ABS(CHECKSUM(b.Id)) % 100) / 100.0 * 1.5 AS FLOAT) AS BranchFactor
INTO #branches
FROM dbo.BRANCHES b
ORDER BY b.Id;

SELECT s.Id AS ServiceId, s.BranchId, s.QueueId, q.TicketPrefix,
       CAST(CASE WHEN s.DefaultAvgServiceMinutes > 0 THEN s.DefaultAvgServiceMinutes ELSE 5 END AS FLOAT) AS AvgMin,
       CAST(12.0 / CASE WHEN s.DefaultAvgServiceMinutes > 0 THEN s.DefaultAvgServiceMinutes ELSE 5 END AS FLOAT) AS W
INTO #svc
FROM dbo.SERVICES s
JOIN dbo.SERVICE_QUEUES q ON q.Id = s.QueueId
JOIN #branches b ON b.BranchId = s.BranchId;

ALTER TABLE #svc ADD SumW FLOAT NULL;
UPDATE x SET x.SumW = t.SumW FROM #svc x JOIN (SELECT BranchId, SUM(W) AS SumW FROM #svc GROUP BY BranchId) t ON t.BranchId = x.BranchId;

-- Counters that can serve each service (to attribute tickets to counters).
SELECT a.ServiceTypeId AS ServiceId, c.Id AS CounterId,
       ROW_NUMBER() OVER (PARTITION BY a.ServiceTypeId ORDER BY c.Number) AS Rn,
       COUNT(*) OVER (PARTITION BY a.ServiceTypeId) AS Cnt
INTO #sc
FROM dbo.COUNTER_ALLOWED_SERVICES a
JOIN dbo.COUNTERS c ON c.Id = a.CounterId
JOIN #branches b ON b.BranchId = c.BranchId;

-- Stage 1: one row per ticket with raw random numbers.
SELECT d.D, d.DayFactor, br.BranchId, br.BranchFactor, sv.ServiceId, sv.QueueId, sv.TicketPrefix, sv.AvgMin,
       n.n AS Seq,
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
FROM #days d
CROSS JOIN #branches br
JOIN #svc sv ON sv.BranchId = br.BranchId
CROSS APPLY (
    SELECT CAST(ROUND(70.0 * br.BranchFactor * d.DayFactor * sv.W / sv.SumW
                      * (0.8 + 0.4 * ((ABS(CHECKSUM(NEWID(), sv.ServiceId)) % 1000) / 1000.0)), 0) AS INT) AS N
) cnt
JOIN (SELECT TOP (70) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) AS n FROM sys.all_objects a1 CROSS JOIN sys.all_objects a2) n
  ON n.n <= cnt.N
WHERE NOT EXISTS (   -- never overlap days that already hold real tickets (ticket numbers must stay unique)
    SELECT 1 FROM dbo.QUEUE_TICKETS rq
    WHERE rq.BranchId = br.BranchId AND rq.ServiceDay = d.D AND SUBSTRING(CAST(rq.Id AS BINARY(16)), 1, 4) <> @Tag);

-- Stage 2: arrival offset (minutes after opening), wait and service durations.
SELECT r.*,
       CAST(CASE WHEN r.a < 0.35 THEN 1 ELSE 0 END AS BIT) AS IsOnline,
       x.OffMin
INTO #t1
FROM #raw r
CROSS APPLY (
    SELECT CASE
        WHEN r.a < 0.28 THEN 60  + 38 * SQRT(-2 * LOG(r.b)) * COS(2 * PI() * r.c)
        WHEN r.a < 0.63 THEN 215 + 50 * SQRT(-2 * LOG(r.b)) * COS(2 * PI() * r.c)
        WHEN r.a < 0.82 THEN 325 + 35 * SQRT(-2 * LOG(r.b)) * COS(2 * PI() * r.c)
        ELSE 389 * r.b END AS RawOff
) y
CROSS APPLY (SELECT CASE WHEN y.RawOff < 0 THEN 0.0 WHEN y.RawOff > 389 THEN 389.0 ELSE y.RawOff END AS OffMin) x;

SELECT t.*,
       CAST(CASE WHEN t.IsOnline = 1 THEN FLOOR(t.OffMin / 30.0) * 30 ELSE t.OffMin END AS FLOAT) AS ArrMin,
       w.WaitMin,
       CAST(CASE WHEN t.AvgMin * EXP(0.35 * SQRT(-2 * LOG(t.g)) * COS(2 * PI() * t.h) - 0.06) < 1.0 THEN 1.0
                 ELSE t.AvgMin * EXP(0.35 * SQRT(-2 * LOG(t.g)) * COS(2 * PI() * t.h) - 0.06) END AS FLOAT) AS SvcMin,
       CASE
           WHEN t.IsOnline = 0 THEN CASE WHEN t.i < 0.92 THEN 3 WHEN t.i < 0.98 THEN 4 ELSE 5 END
           ELSE CASE WHEN t.i < 0.86 THEN 3 WHEN t.i < 0.91 THEN 4 WHEN t.i < 0.95 THEN 5 ELSE 6 END
       END AS State
INTO #t2
FROM #t1 t
CROSS APPLY (
    SELECT CASE WHEN v.W0 < 0.3 THEN 0.3 WHEN v.W0 > 70 THEN 70.0 ELSE v.W0 END AS WaitMin
    FROM (SELECT (3 + 9 * EXP(-POWER((t.OffMin - 215) / 75.0, 2)) + 4 * EXP(-POWER((t.OffMin - 60) / 50.0, 2)) + 3 * EXP(-POWER((t.OffMin - 325) / 40.0, 2)))
                 * POWER(t.BranchFactor, 0.8) * t.DayFactor
                 * CASE WHEN t.IsOnline = 1 THEN 0.6 ELSE 1.0 END
                 * EXP(0.55 * SQRT(-2 * LOG(t.e)) * COS(2 * PI() * t.f) - 0.15) AS W0) v
) w;

-- Stage 3: timestamps, ticket numbers, counters. Open = 09:30 (+08:00).
SELECT
    CAST(@Tag + SUBSTRING(CAST(NEWID() AS BINARY(16)), 5, 12) AS UNIQUEIDENTIFIER) AS Id,
    t.BranchId, t.ServiceId, t.QueueId, t.TicketPrefix, t.D, t.IsOnline, t.State, t.SvcMin, t.WaitMin,
    TODATETIMEOFFSET(DATEADD(SECOND, CAST((570 + t.ArrMin) * 60 AS INT), CAST(t.D AS DATETIME2(0))), '+08:00') AS CreatedAt,
    TODATETIMEOFFSET(DATEADD(SECOND, CAST((570 + FLOOR(t.OffMin / 30.0) * 30) * 60 AS INT), CAST(t.D AS DATETIME2(0))), '+08:00') AS SlotStart,
    t.pick
INTO #t3
FROM #t2 t;

SELECT t.*, ROW_NUMBER() OVER (PARTITION BY t.BranchId, t.D, t.TicketPrefix ORDER BY t.CreatedAt, t.Id) AS Rn
INTO #t4
FROM #t3 t;

INSERT dbo.QUEUE_TICKETS
    (Id, BranchId, ServiceTypeId, QueueId, TicketNumber, EntryType, State, BookingId, CreatedAt, CalledAt, ServingStartedAt,
     ServingEndedAt, CounterId, EnqueueSequence, AssignedSlotStart, AssignedSlotEnd, CheckedIn, ServiceDay, WalkInDeviceId, QueueEligibleAt)
SELECT
    t.Id, t.BranchId, t.ServiceId, t.QueueId,
    t.TicketPrefix + RIGHT('000' + CAST(t.Rn AS VARCHAR(10)), 3),
    CASE WHEN t.IsOnline = 1 THEN 0 ELSE 1 END,
    t.State, NULL,
    CASE WHEN t.IsOnline = 1 THEN t.SlotStart ELSE t.CreatedAt END,
    CASE WHEN t.State IN (3, 4) THEN DATEADD(SECOND, CAST(t.WaitMin * 60 AS INT), CASE WHEN t.IsOnline = 1 THEN t.SlotStart ELSE t.CreatedAt END) END,
    CASE WHEN t.State = 3 THEN DATEADD(SECOND, CAST(t.WaitMin * 60 AS INT) + 20 + (t.pick % 70), CASE WHEN t.IsOnline = 1 THEN t.SlotStart ELSE t.CreatedAt END) END,
    CASE WHEN t.State = 3 THEN DATEADD(SECOND, CAST(t.WaitMin * 60 AS INT) + 20 + (t.pick % 70) + CAST(t.SvcMin * 60 AS INT), CASE WHEN t.IsOnline = 1 THEN t.SlotStart ELSE t.CreatedAt END) END,
    CASE WHEN t.State IN (3, 4) THEN sc.CounterId END,
    t.Rn,
    CASE WHEN t.IsOnline = 1 THEN t.SlotStart END,
    CASE WHEN t.IsOnline = 1 THEN DATEADD(MINUTE, 30, t.SlotStart) END,
    CASE WHEN t.State = 5 OR t.State = 6 THEN 0 ELSE 1 END,
    t.D, 'seed-history',
    CASE WHEN t.IsOnline = 1 THEN t.SlotStart ELSE t.CreatedAt END
FROM #t4 t
LEFT JOIN #sc sc ON sc.ServiceId = t.ServiceId AND sc.Rn = (t.pick % NULLIF((SELECT MAX(Cnt) FROM #sc z WHERE z.ServiceId = t.ServiceId), 0)) + 1;

INSERT dbo.SERVICE_LOGS (Id, ServiceTypeId, StaffId, CounterId, TicketNumber, StartedAt, EndedAt, DurationSeconds)
SELECT CAST(@Tag + SUBSTRING(CAST(NEWID() AS BINARY(16)), 5, 12) AS UNIQUEIDENTIFIER),
       q.ServiceTypeId, NULL, q.CounterId, q.TicketNumber, q.ServingStartedAt, q.ServingEndedAt,
       DATEDIFF(SECOND, q.ServingStartedAt, q.ServingEndedAt)
FROM dbo.QUEUE_TICKETS q
WHERE SUBSTRING(CAST(q.Id AS BINARY(16)), 1, 4) = @Tag AND q.State = 3 AND q.ServingStartedAt IS NOT NULL AND q.ServingEndedAt IS NOT NULL;

COMMIT TRANSACTION;

-- Summary
SELECT COUNT(*) AS DemoTickets, COUNT(DISTINCT BranchId) AS Branches, MIN(ServiceDay) AS FirstDay, MAX(ServiceDay) AS LastDay
FROM dbo.QUEUE_TICKETS WHERE SUBSTRING(CAST(Id AS BINARY(16)), 1, 4) = @Tag;
SELECT State, COUNT(*) AS N FROM dbo.QUEUE_TICKETS WHERE SUBSTRING(CAST(Id AS BINARY(16)), 1, 4) = @Tag GROUP BY State ORDER BY State;
SELECT DATEPART(HOUR, SWITCHOFFSET(CreatedAt, '+08:00')) AS HourMyt, COUNT(*) AS Tickets,
       CAST(AVG(DATEDIFF(SECOND, QueueEligibleAt, CalledAt) / 60.0) AS DECIMAL(5,1)) AS AvgWaitMin
FROM dbo.QUEUE_TICKETS WHERE SUBSTRING(CAST(Id AS BINARY(16)), 1, 4) = @Tag AND CalledAt IS NOT NULL
GROUP BY DATEPART(HOUR, SWITCHOFFSET(CreatedAt, '+08:00')) ORDER BY 1;
SELECT COUNT(*) AS MlTrainingRowsTotal FROM dbo.ML_TRAINING_DATA;
GO
