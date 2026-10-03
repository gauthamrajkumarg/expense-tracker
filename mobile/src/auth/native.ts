import * as AuthSession from "expo-auth-session";
import * as WebBrowser from "expo-web-browser";
import * as Crypto from "expo-crypto";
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
      return {
        state: request.state,
        codeVerifier: request.codeVerifier,
        codeChallenge: request.codeChallenge,
        codeChallengeMethod: request.codeChallengeMethod,
        prompt: () =>
          request.promptAsync(discovery, { preferEphemeralSession: true }),
        cancel: () => {
          try {
            WebBrowser.dismissAuthSession();
          } catch {
            /* Already closed by the OS. */
          }
        },
      };
    },
  };
}
