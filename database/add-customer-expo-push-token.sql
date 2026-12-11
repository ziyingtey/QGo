-- Adds Expo push token storage for UC-16 remote notifications.
-- Safe to run more than once on an existing QGo database.
IF COL_LENGTH('dbo.CUSTOMERS', 'ExpoPushToken') IS NULL
BEGIN
    ALTER TABLE dbo.CUSTOMERS ADD ExpoPushToken NVARCHAR(200) NULL;
END
GO
