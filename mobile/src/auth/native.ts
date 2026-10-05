import * as AuthSession from "expo-auth-session";
import * as WebBrowser from "expo-web-browser";
import * as Crypto from "expo-crypto";
import { Platform } from "react-native";
import type { AuthConfig } from "../config/auth";
import type { BrowserAdapter } from "./types";

export function createBrowserAdapter(config: AuthConfig): BrowserAdapter {
  return {
    async createRequest(options, discovery) {
      const redirectUri = AuthSession.makeRedirectUri({
        scheme: "expensetracker",
        path: "auth/callback",
        native: config.redirectUri,
      });
      if (redirectUri !== config.redirectUri)
        throw new Error("Sign in could not be completed.");
      const request = new AuthSession.AuthRequest({
        ...options,
        redirectUri,
        responseType: AuthSession.ResponseType.Code,
        codeChallengeMethod: AuthSession.CodeChallengeMethod.S256,
        state: Array.from(await Crypto.getRandomBytesAsync(32), (byte) =>
          byte.toString(16).padStart(2, "0"),
        ).join(""),
      });
      await request.getAuthRequestConfigAsync();
      // Expo promptAsync otherwise awaits URL generation after the launch fence.
      const url = await request.makeAuthUrlAsync(discovery);
      let cancelled = false;
      let active = false;
      return {
        state: request.state,
        codeVerifier: request.codeVerifier,
        codeChallenge: request.codeChallenge,
        codeChallengeMethod: request.codeChallengeMethod,
        prompt: async () => {
          if (cancelled) throw new Error("Sign in could not be completed.");
          active = true;
          try {
            const result = await request.promptAsync(discovery, {
              url,
              preferEphemeralSession: true,
            });
            if (cancelled) throw new Error("Sign in could not be completed.");
            return result;
          } finally {
            active = false;
          }
        },
        cancel: () => {
          if (cancelled) return;
          cancelled = true;
          // Android Custom Tabs cannot be dismissed by this SDK. Its auth lock
          // remains until the user closes/returns; cancellation only fences results.
          if (!active || Platform.OS !== "ios") return;
          try {
            WebBrowser.dismissAuthSession();
          } catch {
            /* Best effort only; credential fencing does not depend on dismissal. */
          }
        },
      };
    },
  };
}
