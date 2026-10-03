import React, { useEffect } from "react";
import {
  AccessibilityInfo,
  Pressable,
  ScrollView,
  StyleSheet,
  Text,
  View,
} from "react-native";
import { AuthProvider, useAuth } from "../src/auth/auth-provider";
import { getNativeSession } from "../src/auth/runtime";

export function AccountScreen() {
  const auth = useAuth();
  useEffect(() => {
    if (auth.error) AccessibilityInfo.announceForAccessibility(auth.error);
  }, [auth.error]);
  function button(label: string, action: () => Promise<void>) {
    return (
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={label}
        accessibilityState={{
          disabled: auth.pending || !auth.ready,
          busy: auth.pending,
        }}
        disabled={auth.pending || !auth.ready}
        onPress={action}
        style={({ pressed }) => [
          styles.button,
          (pressed || auth.pending) && styles.dimmed,
        ]}
      >
        <Text style={styles.buttonText}>{label}</Text>
      </Pressable>
    );
  }
  return (
    <ScrollView contentContainerStyle={styles.screen}>
      <View style={styles.content}>
        <Text accessibilityRole="header" style={styles.title}>
          Expense Tracker
        </Text>
        <Text accessibilityLiveRegion="polite" style={styles.status}>
          {!auth.ready
            ? "Checking sign-in status…"
            : auth.signedIn
              ? "Signed in"
              : "Signed out"}
        </Text>
        {auth.ready &&
          (auth.signedIn ? (
            <>
              {button("Sign out on this device", auth.signOut)}
              {button("Sign out on all devices", auth.signOutAll)}
            </>
          ) : (
            button("Sign in", auth.signIn)
          ))}
        {auth.pending && (
          <Text accessibilityLiveRegion="polite">Please wait…</Text>
        )}
        {auth.error && (
          <>
            <Text
              accessibilityRole="alert"
              accessibilityLiveRegion="assertive"
              style={styles.error}
            >
              {auth.error}
            </Text>
            {button("Retry account check", auth.retry)}
          </>
        )}
        <Text style={styles.hint}>
          Sign in opens your device’s authentication browser. Registration and
          password recovery are available there.
        </Text>
      </View>
    </ScrollView>
  );
}
export default function App() {
  let session;
  try {
    session = getNativeSession();
  } catch {
    return (
      <View style={styles.screen}>
        <Text accessibilityRole="alert" accessibilityLiveRegion="assertive">
          Sign in is unavailable.
        </Text>
      </View>
    );
  }
  return (
    <AuthProvider session={session}>
      <AccountScreen />
    </AuthProvider>
  );
}
const styles = StyleSheet.create({
  screen: {
    flexGrow: 1,
    paddingHorizontal: 24,
    paddingTop: 72,
    paddingBottom: 40,
    backgroundColor: "#f8fafc",
  },
  content: { gap: 20, width: "100%", maxWidth: 480, alignSelf: "center" },
  title: { fontSize: 30, fontWeight: "700", color: "#0f172a" },
  status: { fontSize: 18, color: "#0f172a" },
  button: {
    minHeight: 48,
    padding: 14,
    borderRadius: 10,
    backgroundColor: "#1e40af",
    justifyContent: "center",
  },
  buttonText: {
    color: "#ffffff",
    fontSize: 17,
    fontWeight: "600",
    textAlign: "center",
  },
  dimmed: { opacity: 0.7 },
  error: { color: "#991b1b", fontSize: 16 },
  hint: { color: "#475569", fontSize: 16, lineHeight: 24 },
});
