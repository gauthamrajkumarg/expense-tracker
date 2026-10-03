import { fetch as expoFetch } from "expo/fetch";

// React Native's legacy XMLHttpRequest fetch cannot enforce manual redirects.
// Expo's native fetch implementation enforces redirect policy on both platforms.
export const nativeNetwork: typeof fetch = (input, init) =>
  expoFetch(input, { ...init, redirect: "manual", credentials: "omit" });
