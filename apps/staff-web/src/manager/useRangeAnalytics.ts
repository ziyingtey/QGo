import { useEffect, useState } from "react";
import { apiManagerAnalytics, type BranchAnalytics } from "../api";

type RangeResult = { key: string; data: BranchAnalytics | null; error: string | null };

/**
 * Loads range analytics for a branch. Pass null dates to skip loading (e.g. "Today", which uses the
 * live analytics the page already polls). Loading is derived from the request key, so no state is
 * set synchronously inside the effect.
 */
export function useRangeAnalytics(branchId: string | null, from: string | null, to: string | null) {
  const key = branchId && from && to ? `${branchId}|${from}|${to}` : null;
  const [result, setResult] = useState<RangeResult | null>(null);

  useEffect(() => {
    if (!branchId || !from || !to) return;
    const requestKey = `${branchId}|${from}|${to}`;
    let cancelled = false;
    apiManagerAnalytics(branchId, { from, to }).then(
      (data) => {
        if (!cancelled) setResult({ key: requestKey, data, error: null });
      },
      (e: unknown) => {
        if (!cancelled) {
          setResult({ key: requestKey, data: null, error: e instanceof Error ? e.message : "Could not load analytics." });
        }
      },
    );
    return () => {
      cancelled = true;
    };
  }, [branchId, from, to]);

  const current = result && result.key === key ? result : null;
  return {
    data: current?.data ?? null,
    error: current?.error ?? null,
    loading: key != null && current == null,
  };
}
