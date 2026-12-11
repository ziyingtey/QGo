import { Ionicons } from "@expo/vector-icons";
import type { NativeStackScreenProps } from "@react-navigation/native-stack";
import Constants from "expo-constants";
import * as Location from "expo-location";
import * as Notifications from "expo-notifications";
import { StatusBar } from "expo-status-bar";
import { useCallback, useEffect, useState } from "react";
import { Linking, Platform, Pressable, ScrollView, StatusBar as RNStatusBar, StyleSheet, Text, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { API_BASE } from "../config";
import { useCustomer } from "../context/CustomerContext";
import type { RootStackParamList } from "../navigation/navigationRef";
import { theme } from "../theme";

type Props = NativeStackScreenProps<RootStackParamList, "Settings">;
type Permission = "on" | "off" | "unknown";

function Row({ label, value, action, onPress }: { label: string; value: string; action?: string; onPress?: () => void }) {
  return (
    <View style={styles.row}>
      <View style={{ flex: 1 }}>
        <Text style={styles.rowLabel}>{label}</Text>
        <Text style={styles.rowValue} numberOfLines={2}>{value}</Text>
      </View>
      {action && onPress ? (
        <Pressable onPress={onPress} hitSlop={8} style={styles.actionBtn}>
          <Text style={styles.actionText}>{action}</Text>
        </Pressable>
      ) : null}
    </View>
  );
}

export function SettingsScreen({ navigation }: Props) {
  const insets = useSafeAreaInsets();
  const topPad = Platform.OS === "android" ? (RNStatusBar.currentHeight ?? 0) + 8 : Math.max(insets.top, 12);
  const { profile, userEmail, requestLocation } = useCustomer();
  const [location, setLocation] = useState<Permission>("unknown");
  const [push, setPush] = useState<Permission>("unknown");

  const readPermissions = useCallback(async () => {
    try {
      const loc = await Location.getForegroundPermissionsAsync();
      setLocation(loc.granted ? "on" : "off");
    } catch {
      setLocation("unknown");
    }
    try {
      const n = await Notifications.getPermissionsAsync();
      setPush(n.granted ? "on" : "off");
    } catch {
      setPush("unknown");
    }
  }, []);

  useEffect(() => {
    void readPermissions();
  }, [readPermissions]);

  const label = (p: Permission) => (p === "on" ? "On" : p === "off" ? "Off" : "Unknown");

  return (
    <View style={styles.root}>
      <StatusBar style="light" />
      <View style={[styles.header, { paddingTop: topPad }]}>
        <View style={styles.titleRow}>
          <Pressable onPress={() => navigation.goBack()} hitSlop={8}>
            <Ionicons name="chevron-back" size={24} color="#fff" />
          </Pressable>
          <Text style={styles.title}>Settings</Text>
        </View>
      </View>
      <ScrollView contentContainerStyle={{ paddingHorizontal: 18, paddingTop: 14, paddingBottom: 120 }}>
        <Text style={styles.section}>Account</Text>
        <View style={styles.card}>
          <Row label="Name" value={profile?.name?.trim() || "Not set"} />
          <Row label="Email" value={userEmail ?? profile?.email ?? "-"} />
          <Row label="Phone" value={profile?.phone?.trim() || "Not set"} />
        </View>

        <Text style={styles.section}>Permissions</Text>
        <View style={styles.card}>
          <Row
            label="Location"
            value={`${label(location)}. Used to find nearby branches and estimate travel time.`}
            action={location === "on" ? "Refresh" : "Allow"}
            onPress={() => void requestLocation().then(readPermissions)}
          />
          <Row
            label="Notifications"
            value={`${label(push)}. Used for your turn, delays and booking changes.`}
            action="Open settings"
            onPress={() => void Linking.openSettings()}
          />
        </View>
        <Text style={styles.hint}>If a permission was denied, turn it on in your phone's settings, then come back.</Text>

        <Text style={styles.section}>About</Text>
        <View style={styles.card}>
          <Row label="App version" value={Constants.expoConfig?.version ?? "-"} />
          <Row label="Server" value={API_BASE} />
        </View>
      </ScrollView>
    </View>
  );
}

const styles = StyleSheet.create({
  root: { flex: 1, backgroundColor: theme.screenBg },
  header: { backgroundColor: theme.headerNavy, paddingHorizontal: 18, paddingBottom: 18 },
  titleRow: { flexDirection: "row", alignItems: "center", gap: 6 },
  title: { fontSize: 24, fontWeight: "800", color: "#fff" },
  section: { fontSize: 12, fontWeight: "700", color: theme.textMutedOnLight, letterSpacing: 1, marginTop: 14, marginBottom: 8, textTransform: "uppercase" },
  card: { backgroundColor: "#fff", borderRadius: 14, paddingHorizontal: 14 },
  row: { flexDirection: "row", alignItems: "center", paddingVertical: 12, borderBottomWidth: StyleSheet.hairlineWidth, borderBottomColor: "#e2e8f0", gap: 10 },
  rowLabel: { fontSize: 14, fontWeight: "700", color: theme.textOnLight },
  rowValue: { fontSize: 13, color: theme.textMutedOnLight, marginTop: 2 },
  actionBtn: { paddingHorizontal: 12, paddingVertical: 6, borderRadius: 999, backgroundColor: "#e0e7ff" },
  actionText: { fontSize: 12, fontWeight: "700", color: theme.primaryDark },
  hint: { fontSize: 12, color: theme.textMutedOnLight, marginTop: 8 },
});
