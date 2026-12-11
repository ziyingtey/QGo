import type { AnalyticsDateRange } from "../api";
import { addDaysYmd, daysInRangeYmd, formatYmd } from "../malaysiaTime";

/** Date-range choices on the Analytics page. */
export type RangePreset = "today" | "last7" | "last30" | "custom";

/** Longest range the API accepts (mirrors AnalyticsRange.MaxRangeDays on the server). */
export const MAX_RANGE_DAYS = 92;

/** Length in days of each fixed preset, ending on Malaysia today. */
const PRESET_DAYS: Record<Exclude<RangePreset, "custom">, number> = { today: 1, last7: 7, last30: 30 };

export const RANGE_PRESET_LABELS: Record<RangePreset, string> = {
  today: "Today",
  last7: "Last 7 days",
  last30: "Last 30 days",
  custom: "Custom",
};

/** The inclusive Malaysia date range a preset stands for (custom uses the picked dates). */
export function resolveRange(preset: RangePreset, custom: AnalyticsDateRange, today: string): AnalyticsDateRange {
  if (preset === "custom") return custom;
  return { from: addDaysYmd(today, -(PRESET_DAYS[preset] - 1)), to: today };
}

/** Client-side check with the same rules as the API; returns a message, or null when valid. */
export function validateRange(range: AnalyticsDateRange, today: string): string | null {
  if (!range.from || !range.to) return "Choose both dates.";
  if (range.from > range.to) return "The start date must be on or before the end date.";
  if (range.to > today) return "The end date cannot be in the future.";
  if (daysInRangeYmd(range.from, range.to) > MAX_RANGE_DAYS) return `Choose a range of up to ${MAX_RANGE_DAYS} days.`;
  return null;
}

/** Human label for a range: "Today", "Tue, 27 Oct 2026" or "23 Oct – 29 Oct 2026". */
export function describeRange(range: AnalyticsDateRange, today: string): string {
  const withYear: Intl.DateTimeFormatOptions = { day: "numeric", month: "short", year: "numeric" };
  if (range.from === range.to) {
    return range.to === today ? "Today" : formatYmd(range.to, { weekday: "short", ...withYear });
  }
  return `${formatYmd(range.from)} – ${formatYmd(range.to, withYear)}`;
}
