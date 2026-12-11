/*
  Seed the DEFAULT DAILY COUNTER SCHEDULE for every branch (so it can be tested without setting up 8 counters by hand).
  Managers can change or replace it any time in staff-web (Counters tab -> "Save current as default").

  What it creates (per branch):
    Tellers are taken in email order (teller1.*, teller2.*, teller3.* ...) and placed at counter 1, 2, 3 ...
    The 13 standard services are split into 3 lane groups, so every service is covered when there are >= 3 tellers:

      Group 1 (quick transactions) : DEPOSIT, WITHDRAW, ATMCDM, REMIT
      Group 2 (accounts & support) : ACC_OPEN, CCARD, ONLBANK, CUSTSVC
      Group 3 (advisory & business): LOAN, FDEP, INVUT, BANCA, BIZBANK

    teller 1 -> counter 1 -> group 1      teller 2 -> counter 2 -> group 2      teller 3 -> counter 3 -> group 3
    More than 3 tellers: counter 4+ repeat groups 1, 2, 3 ... (extra capacity).
    Full UAT set (1 manager + 8 tellers staff1..staff8, see deploy/db/create_uat_accounts_extra.py), all 8 counters:
      counter 1: group 1   counter 2: group 2   counter 3: group 3
      counter 4: group 1   counter 5: group 2   counter 6: group 3
      counter 7: group 1   counter 8: group 2
    Fewer than 3 tellers: the missing groups are folded into the tellers that exist (group g -> counter ((g-1) % tellers) + 1).
    Counters with no teller get no default and stay closed (managers can add them later).
    A teller can only sit at one counter at a time, so the number of counters that can open = the number of tellers.

  Safe to re-run: counters that already have a default are left untouched (a manager's own default is never overwritten).
  The dedicated ("primary") lane is left empty.

  Prerequisites:
    1) Branches, SERVICES (insert-service-types-all-branches.sql), COUNTERS (insert-counters-8-closed-per-branch.sql)
       and STAFF (insert-staff-all-branches.sql) exist.
    2) The default-schedule tables exist: deploy the new API once (it creates them on startup) OR run
       database/migrations/20261205_counter_defaults.sql first.

  How the default is used: the API applies it automatically once per day as soon as the branch opens (staff + lanes +
  Open), unless the manager already arranged counters that day. "Apply default now" in staff-web does the same on demand.
*/

USE QMS;

IF OBJECT_ID(N'dbo.COUNTER_DEFAULTS', N'U') IS NULL OR OBJECT_ID(N'dbo.COUNTER_DEFAULT_SERVICES', N'U') IS NULL
    THROW 50000, N'COUNTER_DEFAULTS tables are missing. Deploy the new API once, or run database/migrations/20261205_counter_defaults.sql first.', 1;

DECLARE @Groups TABLE (GroupNo INT NOT NULL, Code NVARCHAR(32) NOT NULL);
INSERT INTO @Groups (GroupNo, Code) VALUES
    (1, N'DEPOSIT'), (1, N'WITHDRAW'), (1, N'ATMCDM'), (1, N'REMIT'),
    (2, N'ACC_OPEN'), (2, N'CCARD'), (2, N'ONLBANK'), (2, N'CUSTSVC'),
    (3, N'LOAN'), (3, N'FDEP'), (3, N'INVUT'), (3, N'BANCA'), (3, N'BIZBANK');

IF OBJECT_ID(N'tempdb..#Plan') IS NOT NULL DROP TABLE #Plan;

;WITH Tellers AS (
    SELECT
        s.Id AS StaffId,
        s.BranchId,
        ROW_NUMBER() OVER (PARTITION BY s.BranchId ORDER BY s.Email) AS N,
        COUNT(*)     OVER (PARTITION BY s.BranchId)                  AS TellerCount
    FROM dbo.STAFF AS s
    WHERE s.Role = 0 /* Staff (teller); managers are not seated at a counter */
)
SELECT DISTINCT
    c.Id  AS CounterId,
    t.StaffId,
    sv.Id AS ServiceTypeId
INTO #Plan
FROM Tellers AS t
JOIN dbo.COUNTERS AS c
    ON c.BranchId = t.BranchId AND c.Number = t.N
CROSS JOIN (VALUES (1), (2), (3)) AS g (GroupNo)
JOIN @Groups AS gr
    ON gr.GroupNo = g.GroupNo
JOIN dbo.SERVICES AS sv
    ON sv.BranchId = t.BranchId AND sv.Code = gr.Code
WHERE (((g.GroupNo - 1) % t.TellerCount) + 1 = t.N
       OR (t.N > 3 AND g.GroupNo = ((t.N - 1) % 3) + 1))
  AND NOT EXISTS (SELECT 1 FROM dbo.COUNTER_DEFAULTS AS d WHERE d.CounterId = c.Id);

INSERT INTO dbo.COUNTER_DEFAULTS (CounterId, StaffId, DedicatedServiceTypeId)
SELECT DISTINCT CounterId, StaffId, NULL
FROM #Plan;
DECLARE @Counters INT = @@ROWCOUNT;

INSERT INTO dbo.COUNTER_DEFAULT_SERVICES (CounterId, ServiceTypeId)
SELECT DISTINCT CounterId, ServiceTypeId
FROM #Plan;
DECLARE @Lanes INT = @@ROWCOUNT;

PRINT CONCAT(N'Default counters created: ', @Counters, N'; lane rows created: ', @Lanes);

/* Quick check: one row per branch with how many counters now have a default. */
SELECT b.BranchCode, b.Name,
       COUNT(DISTINCT d.CounterId)    AS CountersWithDefault,
       COUNT(DISTINCT d.StaffId)      AS TellersSeated,
       COUNT(ds.ServiceTypeId)        AS LaneRows
FROM dbo.BRANCHES AS b
LEFT JOIN dbo.COUNTERS AS c ON c.BranchId = b.Id
LEFT JOIN dbo.COUNTER_DEFAULTS AS d ON d.CounterId = c.Id
LEFT JOIN dbo.COUNTER_DEFAULT_SERVICES AS ds ON ds.CounterId = d.CounterId
GROUP BY b.BranchCode, b.Name
ORDER BY b.BranchCode;

DROP TABLE #Plan;
