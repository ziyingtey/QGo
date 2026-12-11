/*
  Switch booking slots from 60 to 30 minutes on an EXISTING database.

  Why: with opening hours 09:30-16:00 and 60-minute slots, the last 30 minutes (15:30-16:00) cannot hold a
  whole slot, so the last bookable slot ended at 15:30. 30-minute slots end exactly at 16:00.

  What it does (only for branches still on 60-minute slots, so it is safe to re-run):
    1) Halves OnlineSlotsPerSlot for their services (4 -> 2, 5 -> 2, 1 stays 1, 0 stays 0), so the online
       booking capacity PER HOUR stays the same while the slot is half as long.
    2) Sets SlotDurationMinutes = 30.
  Step 1 must run before step 2 (it looks for branches that are still at 60). Both run in one transaction.

  Existing bookings are NOT changed. A booking made on the old 60-minute grid (for example 09:30-10:30) keeps its
  time and counts against both 30-minute slots it overlaps. Customers who reschedule pick new 30-minute slots.
  For a clean UAT, cancel or delete the old test bookings first.

  To undo: set SlotDurationMinutes back to 60 and double OnlineSlotsPerSlot for the affected services.
*/

USE QMS;
GO

SET XACT_ABORT ON;
BEGIN TRANSACTION;

UPDATE s
SET s.OnlineSlotsPerSlot = CASE WHEN s.OnlineSlotsPerSlot > 1 THEN s.OnlineSlotsPerSlot / 2 ELSE s.OnlineSlotsPerSlot END
FROM dbo.SERVICES AS s
JOIN dbo.BRANCHES AS b ON b.Id = s.BranchId
WHERE b.SlotDurationMinutes = 60;

UPDATE dbo.BRANCHES
SET SlotDurationMinutes = 30
WHERE SlotDurationMinutes = 60;

COMMIT TRANSACTION;
GO

SELECT SlotDurationMinutes, COUNT(*) AS Branches FROM dbo.BRANCHES GROUP BY SlotDurationMinutes;
SELECT OnlineSlotsPerSlot, COUNT(*) AS Services FROM dbo.SERVICES GROUP BY OnlineSlotsPerSlot;
GO
