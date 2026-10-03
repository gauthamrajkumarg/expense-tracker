import { expect, it, vi } from "vitest";
const native = vi.hoisted(() => ({
  prompt: vi.fn(async () => ({
    type: "success",
    url: "expensetracker://auth/callback?code=x&state=random",
  })),
  dismiss: vi.fn(),
  config: vi.fn(),
}));
vi.mock("expo-auth-session", () => ({
  makeRedirectUri: vi.fn(() => "expensetracker://auth/callback"),
  ResponseType: { Code: "code" },
  CodeChallengeMethod: { S256: "S256" },
  AuthRequest: class {
    state = "random";
    codeVerifier = "v".repeat(64);
    codeChallenge = "challenge";
    codeChallengeMethod = "S256";
    constructor(options: unknown) {
      native.config(options);
    }
    async getAuthRequestConfigAsync() {}
    promptAsync = native.prompt;
  },
}));
vi.mock("expo-web-browser", () => ({
  dismissAuthSession: native.dismiss,
  maybeCompleteAuthSession: vi.fn(),
}));
vi.mock("expo-crypto", () => ({
  getRandomBytesAsync: vi.fn(async () => new Uint8Array(32).fill(171)),
}));
import { createBrowserAdapter } from "./native";
import { config } from "../test/fixtures";
it("uses Expo system authentication session with generated state/PKCE and exact native callback", async () => {
  const request = await createBrowserAdapter(config).createRequest(
    {
      clientId: config.clientId,
      redirectUri: config.redirectUri,
      responseType: "code",
      usePKCE: true,
      codeChallengeMethod: "S256",
      scopes: ["openid"],
    },
    {
      authorizationEndpoint: "https://issuer/auth",
      tokenEndpoint: "https://issuer/token",
      endSessionEndpoint: "https://issuer/logout",
    },
  );
  expect(native.config).toHaveBeenCalledWith({
    clientId: "expense-tracker-mobile",
    redirectUri: "expensetracker://auth/callback",
    responseType: "code",
    usePKCE: true,
    codeChallengeMethod: "S256",
    scopes: ["openid"],
    state: "ab".repeat(32),
  });
  expect(request.state).toBe("random");
  await request.prompt();
  expect(native.prompt).toHaveBeenCalledWith(
    expect.objectContaining({ authorizationEndpoint: "https://issuer/auth" }),
    { preferEphemeralSession: true },
  );
  request.cancel();
  expect(native.dismiss).toHaveBeenCalled();
});
