import { createAuthConfig } from "../config/auth";
import { createAuthSession } from "./auth-session";
import { createTokenStore } from "./token-store";
import { createBrowserAdapter } from "./native";
import type { AuthSession } from "./types";
import { nativeNetwork } from "../native-network";
let session: AuthSession | undefined;
export function getNativeSession(): AuthSession {
  if (!session) {
    // Expo replaces only direct EXPO_PUBLIC environment property references.
    const config = createAuthConfig(
      {
        EXPO_PUBLIC_OIDC_ISSUER: process.env.EXPO_PUBLIC_OIDC_ISSUER,
        EXPO_PUBLIC_API_BASE_URL: process.env.EXPO_PUBLIC_API_BASE_URL,
      },
      __DEV__,
    );
    session = createAuthSession(config, {
      storage: createTokenStore(config),
      browser: createBrowserAdapter(config),
      network: nativeNetwork,
      now: Date.now,
    });
  }
  return session;
}
