import { Ionicons } from "@expo/vector-icons";
import { useEffect, useMemo, useRef, useState } from "react";
import { ActivityIndicator, Pressable, ScrollView, StyleSheet, Text, View } from "react-native";
import type { BookingSummary, BranchDto, ServiceDto } from "../api";
import { useBranchLanes } from "../hooks/useBranchLanes";
import { theme } from "../theme";
import {
  ANY_SERVICE,
  estimateTravelMinutes,
  filterEligibleBranches,
  lastUsedServiceName,
  rankBranches,
  type IneligibleReason,
  type RecommendationCandidate,
} from "../utils/branchRecommendation";
import { formatMinutesOfDay, getBranchOpenStatus, getMinutesUntilClose, getTodayCloseMinutes } from "../utils/branchStatus";
import { distanceMeters, type MapsDistanceResult } from "../utils/geo";

type Coords = { latitude: number; longitude: number };

type Props = {
  /** Branches to consider (already narrowed by the home search box). */
  branches: BranchDto[];
  userCoords: Coords | null;
  mapsDistances: Map<string, MapsDistanceResult>;
  bookings: BookingSummary[];
  onOpenBranch: (branch: BranchDto) => void;
  onBookService: (branch: BranchDto, service: ServiceDto) => void;
  /** "Any service" has no single service to book, so open the branch's service picker to book. */
  onBookBranch: (branch: BranchDto) => void;
};

const NO_LOCATION_NOTE = "Turn on location to include travel time.";

function serviceLabel(serviceName: string): string {
  return serviceName === ANY_SERVICE ? "any service" : serviceName;
}

function ineligibleMessage(reason: IneligibleReason, serviceName: string): string {
  const what = serviceName === ANY_SERVICE ? "Branches" : `Branches offering ${serviceName}`;
  switch (reason) {
    case "noService":
      return `No branch offers ${serviceName} right now.`;
    case "closed":
      return `${what} are closed right now. Book a slot for another day instead.`;
    case "closesBeforeArrival":
      return `${what} close before you could get there. Book a slot for another day instead.`;
  }
}

function closingNote(branch: BranchDto): string | null {
  const close = getTodayCloseMinutes(branch);
  return close == null ? null : `Open until ${formatMinutesOfDay(close)}.`;
}

/**
 * UC-30 branch recommendation: the customer may pick the service they need, and QGo
 * suggests the open branch with the lowest travel + wait time for it.
 * Picking a service here only affects this card, not the branch list below.
 */
export function BranchRecommendationCard({ branches, userCoords, mapsDistances, bookings, onOpenBranch, onBookService, onBookBranch }: Props) {
  const [selectedService, setSelectedService] = useState(ANY_SERVICE);
  const userPickedServiceRef = useRef(false);
  const useTravel = userCoords != null;

  const serviceOptions = useMemo(() => {
    const names = new Set<string>();
    branches.forEach((b) => b.services.forEach((s) => names.add(s.name)));
    return Array.from(names).sort((a, b) => a.localeCompare(b));
  }, [branches]);

  // Default to the customer's last-used service until they pick one themselves.
  useEffect(() => {
    if (userPickedServiceRef.current) return;
    const last = lastUsedServiceName(bookings, branches);
    if (last && serviceOptions.includes(last)) setSelectedService(last);
  }, [bookings, branches, serviceOptions]);

  const pickService = (name: string) => {
    userPickedServiceRef.current = true;
    setSelectedService(name);
  };

  const candidates = useMemo<RecommendationCandidate[]>(
    () =>
      branches.map((branch) => {
        const haversine = userCoords
          ? distanceMeters(userCoords.latitude, userCoords.longitude, branch.latitude, branch.longitude)
          : null;
        return {
          branch,
          travelMinutes: estimateTravelMinutes(mapsDistances.get(branch.id), haversine),
          isOpen: getBranchOpenStatus(branch) === "Open",
          minutesUntilClose: getMinutesUntilClose(branch),
        };
      }),
    [branches, userCoords, mapsDistances],
  );

  const { eligible, reason } = useMemo(
    () => filterEligibleBranches(candidates, selectedService, { useTravel }),
    [candidates, selectedService, useTravel],
  );
  // "Any service" means nothing was chosen yet: no live data is fetched until the customer picks a service
  // (averaging every lane of every branch was slow and meaningless).
  const needsServicePick = selectedService === ANY_SERVICE;
  const eligibleBranches = useMemo(
    () => (needsServicePick ? [] : eligible.map((c) => c.branch)),
    [eligible, needsServicePick],
  );
  const { lanesByBranchId, loading } = useBranchLanes(eligibleBranches, selectedService);

  const ranked = useMemo(
    () => rankBranches(eligible, lanesByBranchId, selectedService, { useTravel }),
    [eligible, lanesByBranchId, selectedService, useTravel],
  );
  const best = ranked[0];

  if (branches.length === 0) return null;

  const isAny = selectedService === ANY_SERVICE;
  const title = isAny ? "Recommended for you" : `Recommended for ${selectedService}`;
  const bookableService = best && !isAny ? best.branch.services.find((s) => s.name === selectedService) : undefined;

  const renderBody = () => {
    if (reason) return <Text style={styles.message}>{ineligibleMessage(reason, selectedService)}</Text>;
    if (needsServicePick) {
      return <Text style={styles.message}>Choose a service above to see the best branch for it.</Text>;
    }
    if (loading) {
      return (
        <View style={styles.loadingRow}>
          <ActivityIndicator size="small" color={theme.primary} />
          <Text style={styles.message}>Checking live queues…</Text>
        </View>
      );
    }
    if (!best) {
      return <Text style={styles.message}>Live queue data for {serviceLabel(selectedService)} is unavailable right now.</Text>;
    }

    const notes = [useTravel ? null : NO_LOCATION_NOTE, closingNote(best.branch)].filter(Boolean);

    return (
      <>
        <View style={styles.nameRow}>
          <Pressable onPress={() => onOpenBranch(best.branch)} style={styles.nameButton}>
            <Text style={styles.branchName} numberOfLines={1}>
              {best.branch.name}
            </Text>
          </Pressable>
          {useTravel && best.travelMinutes != null ? (
            <View style={styles.driveRow}>
              <Ionicons name="car-outline" size={16} color={theme.textMutedOnLight} />
              <Text style={styles.driveText}>{Math.max(1, Math.round(best.travelMinutes))} min</Text>
            </View>
          ) : null}
        </View>
        <View style={styles.pillRow}>
          <Text style={[styles.pill, styles.totalPill]}>Waiting ≈ {Math.round(best.waitMinutes)} min on arrival</Text>
        </View>
        <Text style={styles.note}>{notes.join(" ")}</Text>
        <Pressable
          style={styles.button}
          onPress={() => (bookableService ? onBookService(best.branch, bookableService) : onBookBranch(best.branch))}
        >
          <Text style={styles.buttonText}>{bookableService ? `Book ${selectedService} here` : "Book here"}</Text>
        </Pressable>
      </>
    );
  };

  return (
    <View style={styles.card}>
      <Text style={styles.title}>{title}</Text>
      <Text style={styles.question}>What do you need today?</Text>
      <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={styles.chipRow} style={styles.chipScroll}>
        {serviceOptions.map((name) => {
          const on = selectedService === name;
          return (
            <Pressable key={name} onPress={() => pickService(name)} style={[styles.chip, on && styles.chipOn]}>
              <Text style={[styles.chipText, on && styles.chipTextOn]} numberOfLines={1}>
                {name}
              </Text>
            </Pressable>
          );
        })}
      </ScrollView>
      {renderBody()}
    </View>
  );
}

const styles = StyleSheet.create({
  card: {
    backgroundColor: "#fff",
    borderWidth: 2,
    borderColor: theme.primary,
    borderRadius: 16,
    padding: 14,
    marginTop: 10,
    marginBottom: 14,
  },
  title: { fontSize: 10, fontWeight: "800", color: theme.primary, letterSpacing: 1, textTransform: "uppercase", marginBottom: 4 },
  question: { fontSize: 13, fontWeight: "600", color: theme.textOnLight, marginBottom: 8 },
  chipScroll: { marginHorizontal: -14, marginBottom: 12 },
  chipRow: { flexDirection: "row", gap: 6, paddingHorizontal: 14 },
  chip: {
    paddingHorizontal: 10,
    paddingVertical: 5,
    borderRadius: 999,
    backgroundColor: "#eef2f7",
    borderWidth: 1,
    borderColor: "#dbe3ec",
  },
  chipOn: { backgroundColor: theme.primaryDark, borderColor: theme.primaryDark },
  chipText: { fontSize: 12, fontWeight: "600", color: "#334155" },
  chipTextOn: { color: "#fff" },
  nameRow: { flexDirection: "row", alignItems: "center", gap: 10, marginBottom: 6 },
  nameButton: { flexShrink: 1 },
  branchName: { fontSize: 16, fontWeight: "700", color: theme.textOnLight },
  driveRow: { flexDirection: "row", alignItems: "center", gap: 3 },
  driveText: { fontSize: 12, fontWeight: "600", color: theme.textMutedOnLight },
  pillRow: { flexDirection: "row", flexWrap: "wrap", gap: 6, marginBottom: 8 },
  pill: {
    paddingHorizontal: 8,
    paddingVertical: 3,
    borderRadius: 8,
    overflow: "hidden",
    backgroundColor: "#f1f5f9",
    fontSize: 12,
    fontWeight: "600",
    color: theme.textMutedOnLight,
  },
  totalPill: { backgroundColor: "#dcfce7", color: "#166534", fontWeight: "700" },
  note: { fontSize: 11, color: theme.textMutedOnLight, marginBottom: 10, lineHeight: 15 },
  message: { fontSize: 12, color: theme.textMutedOnLight, lineHeight: 17 },
  loadingRow: { flexDirection: "row", alignItems: "center", gap: 8 },
  button: { backgroundColor: theme.primaryDark, borderRadius: 10, paddingVertical: 10, alignItems: "center" },
  buttonText: { color: "#fff", fontSize: 13, fontWeight: "600" },
});
