import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { apiBranchWaitEstimates, apiServiceLaneSummary, type BranchDto } from "../api";
import { servicesToScore, type BranchLanes } from "../utils/branchRecommendation";

/** How often lane data is refreshed (ms). */
const LANE_REFRESH_INTERVAL_MS = 30_000;

type LaneRef = { branchId: string; serviceId: string };

const sameId = (a: string, b: string) => a.toLowerCase() === b.toLowerCase();

/**
 * Live waits for the services needed to score `serviceName`.
 * Primary: one batched what-if request (ML wait for a walk-in joining now). Lanes the endpoint could not
 * estimate, or every lane when the request fails, fall back to the per-lane formula summary, so the
 * recommendation still works without the ML path. Lanes that fail both are simply missing.
 */
async function fetchLanes(branches: readonly BranchDto[], serviceName: string): Promise<Record<string, BranchLanes>> {
  const result: Record<string, BranchLanes> = {};
  const wanted: LaneRef[] = branches.flatMap((branch) => {
    result[branch.id] = {};
    return servicesToScore(branch, serviceName).map((service) => ({ branchId: branch.id, serviceId: service.id }));
  });
  if (wanted.length === 0) return result;

  let fallback: LaneRef[] = wanted;
  try {
    const estimates = await apiBranchWaitEstimates(
      branches.map((b) => b.id),
      wanted.map((l) => l.serviceId),
    );
    fallback = [];
    for (const lane of wanted) {
      const estimate = estimates
        .find((e) => sameId(e.branchId, lane.branchId))
        ?.services.find((s) => sameId(s.serviceTypeId, lane.serviceId));
      if (!estimate || estimate.unavailableReason === "EstimateFailed") {
        fallback.push(lane);
      } else {
        // Closed branch / no active counter → null wait, so the lane is not ranked.
        result[lane.branchId][lane.serviceId] = {
          waitMinutes: estimate.estimatedWaitMinutes,
          source: estimate.source ?? "Formula",
          activeCounters: estimate.activeCounters,
          serviceMinutes: estimate.avgServiceMinutes ?? undefined,
          arrivalsNext30Min: estimate.expectedArrivalsNext30Min ?? undefined,
        };
      }
    }
  } catch {
    // Estimate endpoint unavailable: every lane uses the formula summary below.
  }

  await Promise.allSettled(
    fallback.map(({ branchId, serviceId }) =>
      apiServiceLaneSummary(branchId, serviceId).then((lane) => {
        result[branchId][serviceId] = { waitMinutes: lane.estimatedWaitMinutes, source: "LaneFormula" };
      }),
    ),
  );
  return result;
}

/**
 * Live waits (ML first, formula fallback) for the given branches, limited to the
 * services needed to score `serviceName`. Refreshes every 30 s, never overlaps
 * fetches for the same request, and ignores results after unmount or once the
 * branches / service have changed. `loading` is true until data for the current
 * branches and service has arrived.
 */
export function useBranchLanes(
  branches: readonly BranchDto[],
  serviceName: string,
): { lanesByBranchId: Record<string, BranchLanes>; loading: boolean; refresh: () => Promise<void> } {
  const requestKey = useMemo(() => `${serviceName}|${branches.map((b) => b.id).join(",")}`, [branches, serviceName]);
  const [lanes, setLanes] = useState<{ key: string; byBranchId: Record<string, BranchLanes> }>({ key: "", byBranchId: {} });
  // Latest inputs, read inside `refresh` so it only changes when the request key changes.
  const branchesRef = useRef(branches);
  branchesRef.current = branches;
  const activeKeyRef = useRef<string | null>(null);
  const inFlightKeyRef = useRef<string | null>(null);

  const refresh = useCallback(async () => {
    if (branchesRef.current.length === 0 || inFlightKeyRef.current === requestKey) return;
    inFlightKeyRef.current = requestKey;
    try {
      const byBranchId = await fetchLanes(branchesRef.current, serviceName);
      if (activeKeyRef.current === requestKey) setLanes({ key: requestKey, byBranchId });
    } finally {
      if (inFlightKeyRef.current === requestKey) inFlightKeyRef.current = null;
    }
  }, [requestKey, serviceName]);

  useEffect(() => {
    activeKeyRef.current = requestKey;
    void refresh();
    const id = setInterval(() => void refresh(), LANE_REFRESH_INTERVAL_MS);
    return () => {
      clearInterval(id);
      activeKeyRef.current = null; // drop late results after unmount / input change
    };
  }, [refresh, requestKey]);

  const loading = branches.length > 0 && lanes.key !== requestKey;
  return { lanesByBranchId: lanes.byBranchId, loading, refresh };
}
