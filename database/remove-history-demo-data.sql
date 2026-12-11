/*
  Removes everything created by database/seed-history-demo-data.sql (rows whose Id starts with 0xDEADBEEF).
  Real tickets and logs are never touched.
*/
USE QMS;
GO

SET XACT_ABORT ON;
BEGIN TRANSACTION;

DELETE FROM dbo.SERVICE_LOGS WHERE SUBSTRING(CAST(Id AS BINARY(16)), 1, 4) = 0xDEADBEEF;
DELETE FROM dbo.QUEUE_TICKETS WHERE SUBSTRING(CAST(Id AS BINARY(16)), 1, 4) = 0xDEADBEEF;

COMMIT TRANSACTION;

SELECT COUNT(*) AS RemainingDemoTickets FROM dbo.QUEUE_TICKETS WHERE SUBSTRING(CAST(Id AS BINARY(16)), 1, 4) = 0xDEADBEEF;
GO
