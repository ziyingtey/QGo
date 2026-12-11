import { useState } from "react";
import type { ServiceDto } from "../api";
import { useToast } from "../context/ToastContext";
import { apiStaffWalkIn } from "../walkInApi";
import "../styles/walk-in.css";

/** Staff issues a walk-in ticket for a customer (no QR token, no rate limit). */
export function StaffWalkInIssue({
  branchId,
  services,
  myServiceIds,
}: {
  branchId: string;
  services: ServiceDto[];
  /** Lanes this counter serves. Tickets for other lanes are called from another counter. */
  myServiceIds: string[];
}) {
  const mine = services.filter((s) => myServiceIds.includes(s.id));
  const others = services.filter((s) => !myServiceIds.includes(s.id));
  const { toast } = useToast();
  const [svc, setSvc] = useState("");
  const [busy, setBusy] = useState(false);
  const [last, setLast] = useState<string | null>(null);
  const selected = svc || mine[0]?.id || services[0]?.id || "";

  const issue = async () => {
    if (!branchId || !selected) return;
    setBusy(true);
    try {
      const r = await apiStaffWalkIn(branchId, selected);
      setLast(r.ticketNumber);
      toast(
        myServiceIds.includes(selected)
          ? `Issued walk-in ticket ${r.ticketNumber}`
          : `Issued ${r.ticketNumber}. Another counter serves this lane, so it will not show in your queue.`,
        "success",
      );
    } catch (e) {
      toast(e instanceof Error ? e.message : "Failed to issue ticket", "error");
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="wi-staff-issue">
      <span className="wi-staff-issue__title">Walk-in ticket</span>
      <div className="wi-staff-issue__row">
        <label className="wi-staff-issue__for" htmlFor="wi-staff-service">For</label>
        <select id="wi-staff-service" value={selected} onChange={(e) => setSvc(e.target.value)}>
          {mine.length > 0 ? (
            <optgroup label="Your counter's lanes">
              {mine.map((s) => (
                <option key={s.id} value={s.id}>{s.name}</option>
              ))}
            </optgroup>
          ) : null}
          {others.length > 0 ? (
            <optgroup label="Other counters' lanes">
              {others.map((s) => (
                <option key={s.id} value={s.id}>{s.name} (other counter)</option>
              ))}
            </optgroup>
          ) : null}
        </select>
        <button type="button" className="qgo-btn-secondary qgo-btn-sm" disabled={busy || !selected} onClick={() => void issue()}>
          {busy ? "Issuing…" : "Issue"}
        </button>
      </div>
      {last ? <span className="qgo-muted">Last issued: <b>{last}</b></span> : null}
    </div>
  );
}
