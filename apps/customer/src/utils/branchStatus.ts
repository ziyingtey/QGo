import type { BranchDto, BranchOperatingHourRow } from "../api";
import { branchNowParts, defaultBranchOffsetMinutes } from "./dateFormat";

export type BranchOpenStatus = "Open" | "Closed";

/** Find today's operating-hours row for a branch (Malaysia time). */
function findTodayHours(branch: BranchDto): BranchOperatingHourRow | null {
  const hours = branch.weeklyOperatingHours;
  if (!hours || hours.length === 0) return null;
  const { weekday: todayName } = branchNowParts(branch.serviceZoneOffsetMinutes ?? defaultBranchOffsetMinutes);
  return hours.find((h) => h.dayOfWeek.toLowerCase() === todayName.toLowerCase()) ?? null;
}

/**
 * Determines if a branch is currently open.
 * Priority:
 * 1. Manager override: if openingStatus === "Closed" → Closed
 * 2. Auto: check weeklyOperatingHours for current day/time in branch timezone
 * 3. Fallback: use openingStatus from API (defaults to "Open")
 */
export function getBranchOpenStatus(branch: BranchDto): BranchOpenStatus {
  // Manager override — if explicitly closed, always closed
  if (branch.openingStatus === "Closed") return "Closed";

  // If no weekly hours data, trust API field
  if (!branch.weeklyOperatingHours || branch.weeklyOperatingHours.length === 0) {
    return (branch.openingStatus as BranchOpenStatus) ?? "Open";
  }

  const todayHours = findTodayHours(branch);

  // No entry for today or explicitly closed today
  if (!todayHours || todayHours.isClosed) return "Closed";

  // Check if current time is within open/close range
  if (todayHours.openMinutesFromMidnight == null || todayHours.closeMinutesFromMidnight == null) {
    return "Open"; // no time bounds = open all day
  }

  // Current Malaysia weekday and time (fixed-offset shift, independent of device timezone)
  const { minutesFromMidnight: currentMinutes } = branchNowParts(
    branch.serviceZoneOffsetMinutes ?? defaultBranchOffsetMinutes,
  );

  if (currentMinutes >= todayHours.openMinutesFromMidnight && currentMinutes < todayHours.closeMinutesFromMidnight) {
    return "Open";
  }

  return "Closed";
}

/** Today's closing time in minutes from midnight (Malaysia time); null when unknown or closed today. */
export function getTodayCloseMinutes(branch: BranchDto): number | null {
  const todayHours = findTodayHours(branch);
  if (!todayHours || todayHours.isClosed) return null;
  return todayHours.closeMinutesFromMidnight;
}

/**
 * Minutes from now (Malaysia time) until today's closing time.
 * Returns null when no weekly hours data or no close time is set.
 */
export function getMinutesUntilClose(branch: BranchDto): number | null {
  const closeMinutes = getTodayCloseMinutes(branch);
  if (closeMinutes == null) return null;
  const { minutesFromMidnight } = branchNowParts(branch.serviceZoneOffsetMinutes ?? defaultBranchOffsetMinutes);
  return closeMinutes - minutesFromMidnight;
}

/** Minutes from midnight as a 12-hour clock label, e.g. 960 → "4:00 PM". */
export function formatMinutesOfDay(minutesFromMidnight: number): string {
  const hours24 = Math.floor(minutesFromMidnight / 60) % 24;
  const minutes = minutesFromMidnight % 60;
  const suffix = hours24 >= 12 ? "PM" : "AM";
  return `${hours24 % 12 || 12}:${String(minutes).padStart(2, "0")} ${suffix}`;
}

/** Returns formatted operating hours string for today, e.g. "09:30 - 16:00" */
export function getTodayHoursLabel(branch: BranchDto): string | null {
  const hours = branch.weeklyOperatingHours;
  if (!hours || hours.length === 0) return branch.operatingHours ?? null;

  const todayRow = findTodayHours(branch);

  if (!todayRow || todayRow.isClosed) return "Closed today";
  if (todayRow.openMinutesFromMidnight == null || todayRow.closeMinutesFromMidnight == null) return "Open all day";

  const fmt = (m: number) => {
    const h = Math.floor(m / 60);
    const min = m % 60;
    return `${h.toString().padStart(2, "0")}:${min.toString().padStart(2, "0")}`;
  };

  return `${fmt(todayRow.openMinutesFromMidnight)} - ${fmt(todayRow.closeMinutesFromMidnight)}`;
}
