import { Fragment, useCallback, useEffect, useMemo, useState } from "react";
import { AlertTriangle, CalendarCheck, ChevronDown, ChevronUp, ListChecks, Pencil, Play, Save } from "lucide-react";
import {
  apiManagerApplyDefaults,
  apiManagerCounterDefaults,
  apiManagerSaveCurrentAsDefault,
  apiManagerSaveDefaults,
  apiManagerSetDefaultsAutoApply,
  type ApplyDefaultsResult,
  type AssignableStaffDto,
  type CounterDefaultsDto,
  type ServiceDto,
} from "../api";
import { Badge, Card, Chips } from "./ui";

type Props = {
  branchId: string;
  branchOpenForOperations: boolean;
  /** Parent busy flag (another counter action is running). */
  busy: boolean;
  /** Tellers of this branch (same list as the counter table). */
  staffPickList: AssignableStaffDto[];
  /** Services of this branch. */
  services: ServiceDto[];
  /** Called after the default is applied to today, so the counter list and live numbers refresh. */
  onChanged: () => void | Promise<void>;
  toast: (message: string, kind?: "success" | "error" | "info") => void;
};

type DraftRow = { staffId: string; serviceIds: string[] };

/**
 * Default daily schedule (the template), kept separate from today's counters (the table below):
 *  - "Edit default" edits only the template; "Save default" saves it. Today's counters are not touched.
 *  - "Apply to today" copies the template onto today's counters (and opens them).
 * The template is applied automatically once a day when the branch opens.
 */
export function ManagerCounterDefaultsPanel({ branchId, branchOpenForOperations, busy, staffPickList, services, onChanged, toast }: Props) {
  const [data, setData] = useState<CounterDefaultsDto | null>(null);
  const [working, setWorking] = useState(false);
  const [result, setResult] = useState<ApplyDefaultsResult | null>(null);
  const [expanded, setExpanded] = useState(false);
  const [editing, setEditing] = useState(false);
  const [draft, setDraft] = useState<Record<string, DraftRow>>({});
  const [picking, setPicking] = useState<string | null>(null);

  const serviceName = useMemo(() => new Map(services.map((s) => [s.id, s.name])), [services]);

  const toDraft = (d: CounterDefaultsDto): Record<string, DraftRow> =>
    Object.fromEntries(d.counters.map((c) => [c.counterId, { staffId: c.staffId ?? "", serviceIds: [...c.serviceTypeIds] }]));

  const reload = useCallback(async () => {
    if (!branchId) return null;
    try {
      const d = await apiManagerCounterDefaults(branchId);
      setData(d);
      return d;
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), "error");
      return null;
    }
  }, [branchId, toast]);

  useEffect(() => {
    setResult(null);
    setExpanded(false);
    setEditing(false);
    setPicking(null);
    void reload();
  }, [reload]);

  const run = async (fn: () => Promise<void>) => {
    setWorking(true);
    try {
      await fn();
    } catch (e) {
      toast(e instanceof Error ? e.message : String(e), "error");
    } finally {
      setWorking(false);
    }
  };

  const startEdit = () => {
    if (!data) return;
    setDraft(toDraft(data));
    setPicking(null);
    setResult(null);
    setEditing(true);
  };

  const cancelEdit = () => {
    setEditing(false);
    setPicking(null);
  };

  const patchRow = (counterId: string, patch: Partial<DraftRow>) =>
    setDraft((d) => ({ ...d, [counterId]: { ...d[counterId], ...patch } }));

  const toggleService = (counterId: string, serviceId: string, checked: boolean) =>
    setDraft((d) => {
      const cur = d[counterId]?.serviceIds ?? [];
      const next = checked ? [...cur, serviceId] : cur.filter((id) => id !== serviceId);
      return { ...d, [counterId]: { ...d[counterId], serviceIds: next } };
    });

  const counters = data?.counters ?? [];

  // Problems the server would also reject; shown before saving so the manager can fix them.
  const problems = useMemo(() => {
    if (!editing) return [] as string[];
    const out: string[] = [];
    const seen = new Map<string, number>();
    for (const c of counters) {
      const row = draft[c.counterId];
      if (!row) continue;
      if (row.staffId && row.serviceIds.length === 0) out.push(`Counter ${c.number} has a teller but no services.`);
      if (row.staffId) {
        const other = seen.get(row.staffId);
        const name = staffPickList.find((s) => s.id === row.staffId)?.name ?? "A teller";
        if (other != null) out.push(`${name} is on counter ${other} and counter ${c.number}.`);
        else seen.set(row.staffId, c.number);
      }
    }
    return out;
  }, [editing, counters, draft, staffPickList]);

  const onSaveDefault = () =>
    run(async () => {
      await apiManagerSaveDefaults(
        branchId,
        counters.map((c) => ({
          counterId: c.counterId,
          staffId: draft[c.counterId]?.staffId || null,
          serviceTypeIds: draft[c.counterId]?.serviceIds ?? [],
        })),
      );
      setEditing(false);
      setPicking(null);
      toast("Default schedule saved", "success");
      await reload();
    });

  const onUseToday = () => {
    if (!window.confirm("Replace the default schedule with today's counters (teller and services)?")) return;
    return run(async () => {
      await apiManagerSaveCurrentAsDefault(branchId);
      const d = await reload();
      if (d) setDraft(toDraft(d));
      toast("Default replaced with today's counters", "success");
    });
  };

  const onApply = () =>
    run(async () => {
      const r = await apiManagerApplyDefaults(branchId);
      setResult(r);
      toast(
        r.openedCounters.length > 0
          ? `Applied to today: opened counter ${r.openedCounters.join(", ")}`
          : "Applied to today: no counter could be opened",
        r.openedCounters.length > 0 ? "success" : "info",
      );
      await reload();
      await onChanged();
    });

  const onToggleAuto = (enabled: boolean) =>
    run(async () => {
      await apiManagerSetDefaultsAutoApply(branchId, enabled);
      await reload();
    });

  const configured = counters.filter((c) => c.staffId || c.serviceTypeIds.length > 0);
  const tellers = configured.filter((c) => c.staffId).length;
  const disabled = busy || working;

  const actions = editing ? (
    <div style={{ display: "flex", gap: 8, flexWrap: "wrap" }}>
      <button type="button" className="m-btn m-btn--secondary m-btn--sm" disabled={working} onClick={cancelEdit}>
        Cancel
      </button>
      <button type="button" className="m-btn m-btn--primary m-btn--sm" disabled={working || problems.length > 0} onClick={() => void onSaveDefault()}>
        <Save size={14} aria-hidden /> Save default
      </button>
    </div>
  ) : (
    <div style={{ display: "flex", gap: 8, flexWrap: "wrap" }}>
      <button type="button" className="m-btn m-btn--secondary m-btn--sm" disabled={disabled || data === null} onClick={startEdit}>
        <Pencil size={14} aria-hidden /> Edit default
      </button>
      <button
        type="button"
        className="m-btn m-btn--primary m-btn--sm"
        disabled={disabled || configured.length === 0 || !branchOpenForOperations}
        title={
          !branchOpenForOperations
            ? "Branch is closed. The default is applied to today automatically when it opens."
            : configured.length === 0
              ? "Set up a default first"
              : "Copy the default onto today's counters and open them"
        }
        onClick={() => void onApply()}
      >
        <Play size={14} aria-hidden /> Apply to today
      </button>
    </div>
  );

  return (
    <Card
      title="Default daily schedule"
      description={
        editing
          ? "You are editing the default only. Today's counters below are not changed until you press Apply to today."
          : "The usual set-up, applied to today's counters automatically when the branch opens. Changing today's counters below does not change the default."
      }
      action={actions}
    >
      <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", gap: 12, flexWrap: "wrap" }}>
        <span style={{ display: "inline-flex", alignItems: "center", gap: 12, flexWrap: "wrap" }}>
          <label className="m-switch">
            <input
              type="checkbox"
              checked={data?.autoApplyEnabled ?? true}
              disabled={disabled || data === null || editing}
              onChange={(e) => void onToggleAuto(e.target.checked)}
            />
            <span>Apply automatically every day</span>
          </label>
          {data?.lastAppliedDate ? (
            <Badge tone="neutral" size="sm" icon={CalendarCheck}>
              Last applied {data.lastAppliedDate}
            </Badge>
          ) : null}
        </span>

        {!editing ? (
          <span style={{ display: "inline-flex", alignItems: "center", gap: 8 }}>
            {configured.length > 0 ? (
              <Badge tone="info" size="sm">
                {configured.length} counters · {tellers} tellers
              </Badge>
            ) : null}
            {configured.length > 0 ? (
              <button type="button" className="m-btn m-btn--ghost m-btn--sm" onClick={() => setExpanded((v) => !v)} aria-expanded={expanded}>
                {expanded ? <ChevronUp size={14} aria-hidden /> : <ChevronDown size={14} aria-hidden />}
                {expanded ? "Hide default" : "View default"}
              </button>
            ) : null}
          </span>
        ) : (
          <button type="button" className="m-btn m-btn--ghost m-btn--sm" disabled={working} onClick={() => void onUseToday()}>
            <ListChecks size={14} aria-hidden /> Use today&apos;s counters as default
          </button>
        )}
      </div>

      {!editing && configured.length === 0 ? (
        <p className="m-muted" style={{ margin: "12px 0 0" }}>
          No default yet. Press <strong>Edit default</strong> to choose a teller and services for each counter.
        </p>
      ) : null}

      {editing && problems.length > 0 ? (
        <div className="m-callout" role="status" style={{ marginTop: 12 }}>
          <AlertTriangle size={16} aria-hidden />
          <span className="m-callout__text">
            <strong>Fix before saving</strong>
            <ul style={{ margin: "4px 0 0", paddingLeft: 18 }}>
              {problems.map((p) => (
                <li key={p}>{p}</li>
              ))}
            </ul>
          </span>
        </div>
      ) : null}

      {editing ? (
        <div className="m-table-wrap m-table-wrap--bordered" style={{ marginTop: 12 }}>
          <table className="m-table m-table--compact">
            <thead>
              <tr>
                <th>Counter</th>
                <th>Teller</th>
                <th>Serves</th>
              </tr>
            </thead>
            <tbody>
              {counters.map((c) => {
                const row = draft[c.counterId] ?? { staffId: "", serviceIds: [] };
                const names = row.serviceIds.map((id) => serviceName.get(id) ?? "Service");
                return (
                  <Fragment key={c.counterId}>
                    <tr>
                      <td>
                        <span className="m-cell-flex">
                          <span className="m-token m-token--neutral">{c.number}</span>
                          <span className="m-cell-main">Counter {c.number}</span>
                        </span>
                      </td>
                      <td>
                        <select
                          className="m-select m-select--sm"
                          value={row.staffId}
                          disabled={working}
                          onChange={(e) => patchRow(c.counterId, { staffId: e.target.value })}
                          aria-label={`Default teller for counter ${c.number}`}
                        >
                          <option value="">No teller</option>
                          {staffPickList.map((s) => (
                            <option key={s.id} value={s.id}>
                              {s.name}
                            </option>
                          ))}
                        </select>
                      </td>
                      <td>
                        <span className="m-cell-flex">
                          <Chips items={names} max={3} empty={<span className="m-muted">None</span>} />
                          <button
                            type="button"
                            className="m-btn m-btn--ghost m-btn--sm"
                            onClick={() => setPicking((p) => (p === c.counterId ? null : c.counterId))}
                            aria-expanded={picking === c.counterId}
                          >
                            {picking === c.counterId ? "Done" : "Choose services"}
                          </button>
                        </span>
                      </td>
                    </tr>
                    {picking === c.counterId ? (
                      <tr>
                        <td colSpan={3}>
                          <div className="m-check-list">
                            {services.map((s) => (
                              <label key={s.id} className="m-check">
                                <input
                                  type="checkbox"
                                  checked={row.serviceIds.includes(s.id)}
                                  disabled={working}
                                  onChange={(e) => toggleService(c.counterId, s.id, e.target.checked)}
                                />
                                <span>{s.name}</span>
                              </label>
                            ))}
                          </div>
                        </td>
                      </tr>
                    ) : null}
                  </Fragment>
                );
              })}
            </tbody>
          </table>
        </div>
      ) : null}

      {!editing && expanded && configured.length > 0 ? (
        <div className="m-table-wrap m-table-wrap--bordered" style={{ marginTop: 12 }}>
          <table className="m-table m-table--compact">
            <thead>
              <tr>
                <th>Counter</th>
                <th>Teller</th>
                <th>Serves</th>
              </tr>
            </thead>
            <tbody>
              {configured.map((c) => (
                <tr key={c.counterId}>
                  <td>
                    <span className="m-cell-flex">
                      <span className="m-token m-token--neutral">{c.number}</span>
                      <span className="m-cell-main">Counter {c.number}</span>
                    </span>
                  </td>
                  <td>{c.staffName ?? c.staffEmail ?? <Badge tone="warning" size="sm">No teller</Badge>}</td>
                  <td>
                    <Chips items={c.serviceNames} max={3} empty={<Badge tone="warning" size="sm">No services</Badge>} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : null}

      {!editing && result && result.skipped.length > 0 ? (
        <div className="m-callout" role="status" style={{ marginTop: 12 }}>
          <AlertTriangle size={16} aria-hidden />
          <span className="m-callout__text">
            <strong>Needs your attention</strong>
            <ul style={{ margin: "4px 0 0", paddingLeft: 18 }}>
              {result.skipped.map((s) => (
                <li key={s.counterNumber}>
                  Counter {s.counterNumber}: {s.reason}
                </li>
              ))}
            </ul>
          </span>
        </div>
      ) : null}
    </Card>
  );
}
