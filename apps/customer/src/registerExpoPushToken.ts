import * as Device from "expo-device";
import * as Notifications from "expo-notifications";
import Constants from "expo-constants";
import { Platform } from "react-native";
import { apiRegisterPushToken } from "./api";
import { ensureNotificationsConfigured } from "./notificationsSetup";

function projectId(): string | null {
  const fromEas = Constants.easConfig?.projectId;
  const fromExtra = (Constants.expoConfig?.extra as { eas?: { projectId?: string } } | undefined)?.eas?.projectId;
  const id = fromEas ?? fromExtra;
  return id && id.length > 0 ? id : null;
}

/**
 * Registers this device for remote Expo push so queue alerts arrive when the app is closed.
 * No-ops on simulators, when permission is denied, or when an EAS project id is not configured.
 */
export async function registerExpoPushToken(): Promise<void> {
  await ensureNotificationsConfigured();

  if (!Device.isDevice) {
    return;
  }

  const current = await Notifications.getPermissionsAsync();
  let granted = current.status === "granted" || current.ios?.status === Notifications.IosAuthorizationStatus.AUTHORIZED
    || current.ios?.status === Notifications.IosAuthorizationStatus.PROVISIONAL;
  if (!granted) {
    const req = await Notifications.requestPermissionsAsync({
      ios: { allowAlert: true, allowBadge: true, allowSound: true },
    });
    granted = req.status === "granted" || req.ios?.status === Notifications.IosAuthorizationStatus.AUTHORIZED
      || req.ios?.status === Notifications.IosAuthorizationStatus.PROVISIONAL;
  }
  if (!granted) {
    return;
  }

  if (Platform.OS === "android") {
    await Notifications.setNotificationChannelAsync("queue-updates", {
      name: "Queue updates",
      importance: Notifications.AndroidImportance.HIGH,
      vibrationPattern: [0, 120, 80, 120],
      sound: "default",
      enableVibrate: true,
      showBadge: true,
    });
  }

  const id = projectId();
  if (!id) {
    console.warn("[QGo] Expo projectId is missing; run eas init in apps/customer to enable remote push.");
    return;
  }

  const token = (await Notifications.getExpoPushTokenAsync({ projectId: id })).data;
  await apiRegisterPushToken(token);
}

export async function clearExpoPushToken(): Promise<void> {
  try {
    await apiRegisterPushToken(null);
  } catch {
    /* logout should still continue */
  }
}
