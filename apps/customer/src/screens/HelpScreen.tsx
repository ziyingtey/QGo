import { Ionicons } from "@expo/vector-icons";
import type { NativeStackScreenProps } from "@react-navigation/native-stack";
import { StatusBar } from "expo-status-bar";
import { useState } from "react";
import { Platform, Pressable, ScrollView, StatusBar as RNStatusBar, StyleSheet, Text, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import type { RootStackParamList } from "../navigation/navigationRef";
import { theme } from "../theme";

type Props = NativeStackScreenProps<RootStackParamList, "Help">;

const FAQ: { q: string; a: string }[] = [
  {
    q: "How do I book a time slot?",
    a: "Open the Booking tab, pick a branch, then a service, then a time slot. Each slot has a limit, so a full slot cannot be booked.",
  },
  {
    q: "When can I check in?",
    a: "Only on the day of your appointment. A booking joins the queue after you check in. Open Queue and tap Check in.",
  },
  {
    q: "What does each status mean?",
    a: "Booked: your slot is reserved. Checked in: you are in the queue. Called: go to the counter now. Serving: you are at the counter. Completed: done. Cancelled: you cancelled. Missed: you were called but did not come. No-show: your slot ended and you never checked in.",
  },
  {
    q: "I was called but I am not there. What happens?",
    a: "You have about 5 minutes. After that the ticket becomes Missed and the next customer is called. You can book again.",
  },
  {
    q: "How is the waiting time worked out?",
    a: "An AI model predicts it from the queue, the open counters and recent service times, and updates it as the queue moves. It can look low when people ahead have booked but not checked in yet.",
  },
  {
    q: "How does the recommended branch work?",
    a: "Choose what you need on the Home card. QGo suggests the open branch where travel time plus the wait you will find when you arrive is shortest. Turn on location to include travel time.",
  },
  {
    q: "How do I cancel a booking?",
    a: "Open Queue, choose the booking and tap Cancel. Cancelling frees the slot for someone else.",
  },
  {
    q: "I did not get my notification.",
    a: "Check that notifications are allowed for QGo in your phone settings (Profile > Settings shows the status). Notifications can take a minute to arrive.",
  },
  {
    q: "Walk-in ticket limit",
    a: "You can take up to 3 walk-in tickets per phone in 10 minutes.",
  },
];

export function HelpScreen({ navigation }: Props) {
  const insets = useSafeAreaInsets();
  const topPad = Platform.OS === "android" ? (RNStatusBar.currentHeight ?? 0) + 8 : Math.max(insets.top, 12);
  const [open, setOpen] = useState<number | null>(0);

  return (
    <View style={styles.root}>
      <StatusBar style="light" />
      <View style={[styles.header, { paddingTop: topPad }]}>
        <View style={styles.titleRow}>
          <Pressable onPress={() => navigation.goBack()} hitSlop={8}>
            <Ionicons name="chevron-back" size={24} color="#fff" />
          </Pressable>
          <Text style={styles.title}>Help & FAQ</Text>
        </View>
      </View>
      <ScrollView contentContainerStyle={{ paddingHorizontal: 18, paddingTop: 14, paddingBottom: 120 }}>
        {FAQ.map((item, i) => {
          const on = open === i;
          return (
            <Pressable key={item.q} style={styles.card} onPress={() => setOpen(on ? null : i)}>
              <View style={styles.qRow}>
                <Text style={styles.q}>{item.q}</Text>
                <Ionicons name={on ? "chevron-up" : "chevron-down"} size={18} color="#94a3b8" />
              </View>
              {on ? <Text style={styles.a}>{item.a}</Text> : null}
            </Pressable>
          );
        })}
      </ScrollView>
    </View>
  );
}

const styles = StyleSheet.create({
  root: { flex: 1, backgroundColor: theme.screenBg },
  header: { backgroundColor: theme.headerNavy, paddingHorizontal: 18, paddingBottom: 18 },
  titleRow: { flexDirection: "row", alignItems: "center", gap: 6 },
  title: { fontSize: 24, fontWeight: "800", color: "#fff" },
  card: { backgroundColor: "#fff", borderRadius: 14, padding: 14, marginBottom: 10 },
  qRow: { flexDirection: "row", alignItems: "center", gap: 10 },
  q: { flex: 1, fontSize: 15, fontWeight: "700", color: theme.textOnLight },
  a: { fontSize: 13, lineHeight: 19, color: theme.textMutedOnLight, marginTop: 8 },
});
