import { vi } from "vitest";
import type { AuthConfig } from "../config/auth";
export const config: AuthConfig = {
  issuer: "http://localhost:8080/realms/expense-tracker",
  apiBaseUrl: "http://localhost:5000",
  clientId: "expense-tracker-mobile",
  redirectUri: "expensetracker://auth/callback",
  timeoutMs: 50,
  browserTimeoutMs: 100,
};
export const metadata = {
  issuer: config.issuer,
  authorization_endpoint: `${config.issuer}/protocol/openid-connect/auth`,
  token_endpoint: `${config.issuer}/protocol/openid-connect/token`,
  end_session_endpoint: `${config.issuer}/protocol/openid-connect/logout`,
  code_challenge_methods_supported: ["S256"],
};
export const tokens = {
  access_token: "access.test",
  refresh_token: "refresh.test",
  id_token: "id.test",
  expires_in: 900,
  token_type: "Bearer",
};
export function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((r) => {
    resolve = r;
  });
  return { promise, resolve };
}
export function fixture() {
  let credential: string | null = null;
  const storage = {
    get: vi.fn(async () => credential),
    set: vi.fn(async (value: string) => {
      credential = value;
    }),
    remove: vi.fn(async () => {
      credential = null;
    }),
  };
  const request = {
    state: "random-state",
    codeVerifier: "v".repeat(64),
    codeChallenge: "challenge",
    codeChallengeMethod: "S256",
    prompt: vi.fn(async () => ({
      type: "success",
      url: `${config.redirectUri}?code=code&state=random-state`,
    })),
    cancel: vi.fn(),
  };
  const browser = { createRequest: vi.fn(async () => request) };
  const network = vi.fn(
    async (input: RequestInfo | URL, init?: RequestInit) => {
      void init;
      const url = input instanceof Request ? input.url : String(input);
      if (url.includes("well-known")) return Response.json(metadata);
      if (url.endsWith("/token")) return Response.json(tokens);
      return new Response(null, { status: 204 });
    },
  );
  return {
    storage,
    browser,
    request,
    network,
    now: vi.fn(() => 1000),
    readCredential: () => credential,
  };
}
