import type { BookingSummary, BranchDto, WaitEstimateSource } from "../api";
import type { MapsDistanceResult } from "./geo";

/** Sentinel value: rank across all services (average wait). */
export const ANY_SERVICE = "__any__";

/** Fallback driving speed when Google Maps duration is unavailable. */
export const AVERAGE_CITY_DRIVING_KMH = 30;

/** Customer must arrive at least this many minutes before closing to be eligible. */
export const CLOSING_BUFFER_MINUTES = 15;

/** Only the nearest eligible branches are ranked, so live queue data is fetched for a small set. */
export const MAX_RECOMMENDATION_CANDIDATES = 10;

/** Where a lane's wait came from: the what-if estimate endpoint, or the lane-summary formula fallback. */
export type LaneWaitSource = WaitEstimateSource | "LaneFormula";

/** Live wait for one service lane (null minutes = no wait available, e.g. no open counter). */
export type LaneWait = {
  waitMinutes: number | null;
  source: LaneWaitSource;
  /** Active counters serving the lane, minutes per customer and expected new tickets in 30 min (what-if endpoint only). */
  activeCounters?: number;
  serviceMinutes?: number;
  arrivalsNext30Min?: number;
};

/** Ranking treats totals this close (minutes) as equal, so a one minute wobble in live data cannot flip the pick. */
export const TIE_MINUTES = 3;

/**
 * The wait a customer will see when they arrive `travelMinutes` from now, not the wait right now.
 * While they travel the counters work down the queue (the wait falls by the travel time) and new customers
 * join (each adds one service time shared across the counters). Never below zero.
 * Without the extra lane data the current wait is returned unchanged.
 */
export function waitOnArrival(lane: LaneWait, travelMinutes: number | null): number | null {
  if (lane.waitMinutes == null) return null;
  const { activeCounters, serviceMinutes, arrivalsNext30Min } = lane;
  if (!travelMinutes || !activeCounters || !serviceMinutes || arrivalsNext30Min == null) return lane.waitMinutes;
  const added = (arrivalsNext30Min / 30) * travelMinutes * (serviceMinutes / activeCounters);
  return Math.max(0, lane.waitMinutes - travelMinutes + added);
}

/** Per-branch map of serviceTypeId → live wait. */
export type BranchLanes = Record<string /* serviceTypeId */, LaneWait>;

export type RecommendationCandidate = {
  branch: BranchDto;
  travelMinutes: number | null;
  isOpen: boolean;
  minutesUntilClose: number | null;
};

/** Why no branch passed the eligibility filter (null when at least one did). */
export type IneligibleReason = "noService" | "closed" | "closesBeforeArrival";

export type EligibilityResult = {
  eligible: RecommendationCandidate[];
  reason: IneligibleReason | null;
};

export type RankedBranch = {
  branch: BranchDto;
  travelMinutes: number | null;
  /** Wait expected when the customer arrives (not the wait right now). */
  waitMinutes: number;
  /** Minutes at the counter once called; 0 when unknown. */
  serviceMinutes: number;
  totalMinutes: number;
  /** True when every wait behind `waitMinutes` came from the ML model. */
  mlWait: boolean;
};

/**
 * Estimate one-way travel time in minutes.
 * Prefers Google Maps driving duration; falls back to haversine distance
 * at an assumed city driving speed; returns null when neither is available.
 */
export function estimateTravelMinutes(
  maps: MapsDistanceResult | undefined | null,
  haversineMeters: number | null,
): number | null {
  if (maps?.durationSeconds != null) return maps.durationSeconds / 60;
  if (haversineMeters != null) return (haversineMeters / 1000 / AVERAGE_CITY_DRIVING_KMH) * 60;
  return null;
}

function offersService(branch: BranchDto, serviceName: string): boolean {
  return serviceName === ANY_SERVICE || branch.services.some((s) => s.name === serviceName);
}

/** Services whose live lane data is needed to score a branch for the chosen service. */
export function servicesToScore(branch: BranchDto, serviceName: string) {
  return serviceName === ANY_SERVICE ? branch.services : branch.services.filter((s) => s.name === serviceName);
}

function arrivalMinutes(candidate: RecommendationCandidate, useTravel: boolean): number {
  return useTravel ? candidate.travelMinutes ?? 0 : 0;
}

function canArriveBeforeClosing(candidate: RecommendationCandidate, useTravel: boolean): boolean {
  if (candidate.minutesUntilClose == null) return true;
  return arrivalMinutes(candidate, useTravel) + CLOSING_BUFFER_MINUTES <= candidate.minutesUntilClose;
}

/**
 * Keep branches that offer the service, are open now and can still be reached before closing.
 * With location, the nearest ones (by travel time) are kept; at most `limit` are returned.
 * When none qualify, `reason` names the first filter that removed everything.
 */
export function filterEligibleBranches(
  candidates: readonly RecommendationCandidate[],
  serviceName: string,
  opts: { useTravel: boolean; limit?: number },
): EligibilityResult {
  const offering = candidates.filter((c) => offersService(c.branch, serviceName));
  if (offering.length === 0) return { eligible: [], reason: "noService" };

  const open = offering.filter((c) => c.isOpen);
  if (open.length === 0) return { eligible: [], reason: "closed" };

  const reachable = open.filter((c) => canArriveBeforeClosing(c, opts.useTravel));
  if (reachable.length === 0) return { eligible: [], reason: "closesBeforeArrival" };

  const ordered = opts.useTravel
    ? [...reachable].sort((a, b) => (a.travelMinutes ?? Infinity) - (b.travelMinutes ?? Infinity))
    : reachable;
  return { eligible: ordered.slice(0, opts.limit ?? MAX_RECOMMENDATION_CANDIDATES), reason: null };
}

/**
 * Wait time in minutes for a given service at a branch.
 * - `ANY_SERVICE`: average wait across services that have data.
 * - Specific service name: the wait of the matching lane (null if branch lacks it or no data).
 * `mlWait` is true when every averaged wait came from the ML model.
 */
export function serviceWait(
  branch: BranchDto,
  lanes: BranchLanes | undefined,
  serviceName: string,
  travelMinutes: number | null = null,
): { minutes: number; serviceMinutes: number; mlWait: boolean } | null {
  if (!lanes) return null;
  const picked = servicesToScore(branch, serviceName)
    .map((s) => lanes[s.id])
    .filter((w): w is LaneWait & { waitMinutes: number } => w?.waitMinutes != null);
  if (picked.length === 0) return null;
  const waits = picked.map((w) => waitOnArrival(w, travelMinutes) ?? w.waitMinutes);
  const durations = picked.map((w) => w.serviceMinutes ?? 0);
  return {
    minutes: waits.reduce((sum, m) => sum + m, 0) / waits.length,
    serviceMinutes: durations.reduce((sum, m) => sum + m, 0) / durations.length,
    mlWait: picked.every((w) => w.source === "Ml"),
  };
}

/** Wait minutes only; see {@link serviceWait}. */
export function serviceWaitMinutes(
  branch: BranchDto,
  lanes: BranchLanes | undefined,
  serviceName: string,
): number | null {
  return serviceWait(branch, lanes, serviceName)?.minutes ?? null;
}

/**
 * Score = travel + the wait expected on arrival (minutes until the customer is called). Both are in
 * minutes, so a branch's score does not depend on which other branches are in the list. Lower wins.
 * Scores within TIE_MINUTES count as equal and the shorter total decides, then the wait, then the name.
 * Branches where the visit cannot finish before closing (travel + wait + service time) are dropped.
 * Without location, travel is left out and branches are ranked by wait only.
 * Branches without live wait data are skipped.
 */
export function rankBranches(
  eligible: readonly RecommendationCandidate[],
  lanesByBranchId: Readonly<Record<string, BranchLanes>>,
  serviceName: string,
  opts: { useTravel: boolean },
): RankedBranch[] {
  const ranked: RankedBranch[] = [];
  for (const c of eligible) {
    const travel = arrivalMinutes(c, opts.useTravel);
    const wait = serviceWait(c.branch, lanesByBranchId[c.branch.id], serviceName, travel);
    if (wait == null) continue;
    // Score = time until the customer is called. The visit itself only has to fit before closing.
    const totalMinutes = travel + wait.minutes;
    if (c.minutesUntilClose != null && totalMinutes + wait.serviceMinutes > c.minutesUntilClose) continue;
    ranked.push({
      branch: c.branch,
      travelMinutes: c.travelMinutes,
      waitMinutes: wait.minutes,
      serviceMinutes: wait.serviceMinutes,
      totalMinutes,
      mlWait: wait.mlWait,
    });
  }

  return ranked.sort(
    (a, b) =>
      Math.floor(a.totalMinutes / TIE_MINUTES) - Math.floor(b.totalMinutes / TIE_MINUTES) ||
      a.totalMinutes - b.totalMinutes ||
      a.waitMinutes - b.waitMinutes ||
      a.branch.name.localeCompare(b.branch.name),
  );
}

/**
 * The customer's last-used service name: the most recent booking (by slotStart)
 * whose serviceTypeId still maps to a service in the branch list.
 */
export function lastUsedServiceName(
  bookings: readonly BookingSummary[],
  branches: readonly BranchDto[],
): string | null {
  const newestFirst = [...bookings].sort((a, b) => b.slotStart.localeCompare(a.slotStart));
  for (const booking of newestFirst) {
    const branch = branches.find((b) => b.id === booking.branchId);
    const service = branch?.services.find((s) => s.id === booking.serviceTypeId);
    if (service) return service.name;
  }
  return null;
}
