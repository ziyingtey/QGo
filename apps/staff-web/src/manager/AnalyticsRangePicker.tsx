import type { AnalyticsDateRange } from "../api";
import { addDaysYmd } from "../malaysiaTime";
import { MAX_RANGE_DAYS, RANGE_PRESET_LABELS, type RangePreset } from "./analyticsRange";
import { Segmented } from "./ui";

const PRESETS: RangePreset[] = ["today", "last7", "last30", "custom"];

type Props = {
  preset: RangePreset;
  custom: AnalyticsDateRange;
  /** Malaysia today (yyyy-MM-dd): the latest date a manager can pick. */
  today: string;
  onPresetChange: (preset: RangePreset) => void;
  onCustomChange: (range: AnalyticsDateRange) => void;
};

/** Range presets plus, for "Custom", two Malaysia date inputs capped at today and the API's max range. */
export function AnalyticsRangePicker({ preset, custom, today, onPresetChange, onCustomChange }: Props) {
  return (
    <div className="m-row">
      <Segmented
        size="sm"
        label="Date range"
        value={preset}
        options={PRESETS.map((p) => ({ value: p, label: RANGE_PRESET_LABELS[p] }))}
        onChange={onPresetChange}
      />
      {preset === "custom" ? (
        <span className="m-row">
          <input
            className="m-input m-input--sm"
            type="date"
            aria-label="From"
            value={custom.from}
            min={custom.to ? addDaysYmd(custom.to, -(MAX_RANGE_DAYS - 1)) : undefined}
            max={custom.to || today}
            onChange={(e) => onCustomChange({ ...custom, from: e.target.value })}
          />
          <span aria-hidden>–</span>
          <input
            className="m-input m-input--sm"
            type="date"
            aria-label="To"
            value={custom.to}
            min={custom.from || undefined}
            max={today}
            onChange={(e) => onCustomChange({ ...custom, to: e.target.value })}
          />
        </span>
      ) : null}
    </div>
  );
}
