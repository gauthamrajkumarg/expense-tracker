import { beforeEach, expect, it, vi } from "vitest";
import { AuthRequest } from "expo-auth-session/build/AuthRequest";
const native = vi.hoisted(() => ({
  platform: { OS: "ios" },
  open: vi.fn(async (url: string, returnUrl: string, options: unknown) => {
    void url;
    void returnUrl;
    void options;
    return {
      type: "success",
      url: `expensetracker://auth/callback?code=x&state=${"ab".repeat(32)}`,
    };
  }),
  dismiss: vi.fn(),
}));
vi.mock("react-native", () => ({
  Platform: {
    get OS() {
      return native.platform.OS;
    },
    select: (values: Record<string, unknown>) =>
      values[native.platform.OS] ?? values.default,
  },
}));
vi.mock("expo-modules-core", () => ({ CodedError: class extends Error {} }));
vi.mock("expo-auth-session", async () => ({
  makeRedirectUri: vi.fn(() => "expensetracker://auth/callback"),
  ResponseType: { Code: "code" },
  CodeChallengeMethod: { S256: "S256" },
  AuthRequest: (await import("expo-auth-session/build/AuthRequest"))
    .AuthRequest,
}));
vi.mock("expo-web-browser", () => ({
  openAuthSessionAsync: native.open,
  dismissAuthSession: native.dismiss,
}));
vi.mock("expo-crypto", async () => {
  const { createHash } = await import("node:crypto");
  return {
    getRandomBytesAsync: vi.fn(async () => new Uint8Array(32).fill(171)),
    getRandomValues: (bytes: Uint8Array) => bytes.fill(171),
    CryptoDigestAlgorithm: { SHA256: "sha256" },
    CryptoEncoding: { BASE64: "base64" },
    digestStringAsync: async (_algorithm: string, value: string) =>
      createHash("sha256").update(value).digest("base64"),
  };
});
import { createBrowserAdapter } from "./native";
import { createAuthSession } from "./auth-session";
import { config, deferred, fixture } from "../test/fixtures";
const options = {
  clientId: config.clientId,
  redirectUri: config.redirectUri,
  responseType: "code" as const,
  usePKCE: true as const,
  codeChallengeMethod: "S256" as const,
  scopes: ["openid"],
};
const discovery = {
  authorizationEndpoint: "https://issuer/auth",
  tokenEndpoint: "https://issuer/token",
  endSessionEndpoint: "https://issuer/logout",
};
beforeEach(() => {
  vi.restoreAllMocks();
  vi.clearAllMocks();
  vi.stubGlobal("__DEV__", false);
  native.platform.OS = "ios";
  native.dismiss.mockReset();
  native.open.mockResolvedValue({
    type: "success",
    url: `expensetracker://auth/callback?code=x&state=${"ab".repeat(32)}`,
  });
});
it("uses real Expo PKCE and preloads the URL before the system prompt", async () => {
  const request = await createBrowserAdapter(config).createRequest(
    options,
    discovery,
  );
  expect(request.state).toBe("ab".repeat(32));
  expect(request.codeVerifier).toHaveLength(128);
  expect(request.codeChallenge).toMatch(/^[A-Za-z0-9_-]{43}$/);
  const preparation = vi.spyOn(AuthRequest.prototype, "makeAuthUrlAsync");
  await request.prompt();
  expect(preparation).not.toHaveBeenCalled();
  const [url, callback, browserOptions] = native.open.mock.calls[0];
  const parameters = new URL(url).searchParams;
  expect(parameters.get("client_id")).toBe("expense-tracker-mobile");
  expect(parameters.get("redirect_uri")).toBe("expensetracker://auth/callback");
  expect(parameters.get("response_type")).toBe("code");
  expect(parameters.get("code_challenge_method")).toBe("S256");
  expect(parameters.get("state")).toBe("ab".repeat(32));
  expect(parameters.has("client_secret")).toBe(false);
  expect(callback).toBe("expensetracker://auth/callback");
  expect(browserOptions).toEqual({ preferEphemeralSession: true });
  request.cancel();
  expect(native.dismiss).not.toHaveBeenCalled();
});
it("attempts iOS dismissal only for its active prompt and ignores its late return", async () => {
  const tab = deferred<{ type: string; url: string }>();
  native.open.mockReturnValueOnce(tab.promise);
  const request = await createBrowserAdapter(config).createRequest(
    options,
    discovery,
  );
  const prompt = request.prompt().catch(() => null);
  request.cancel();
  request.cancel();
  expect(native.dismiss).toHaveBeenCalledOnce();
  tab.resolve({
    type: "success",
    url: `${config.redirectUri}?code=late&state=${"ab".repeat(32)}`,
  });
  expect(await prompt).toBeNull();
});
it("does not open a browser when logout happens during real SDK URL preparation", async () => {
  const preparation = deferred<string>();
  const prepare = vi
    .spyOn(AuthRequest.prototype, "makeAuthUrlAsync")
    .mockReturnValue(preparation.promise);
  const f = fixture();
  const auth = createAuthSession(
    { ...config, browserTimeoutMs: 1000 },
    { ...f, browser: createBrowserAdapter(config) },
  );
  const login = auth.signIn().catch(() => null);
  await vi.waitFor(() => expect(prepare).toHaveBeenCalled());
  await auth.signOut();
  preparation.resolve("https://issuer/auth?prepared=true");
  await login;
  await new Promise((resolve) => setTimeout(resolve, 0));
  expect(native.open).not.toHaveBeenCalled();
  expect(f.readCredential()).toBeNull();
});
it("rejects a discarded prepared request before it can launch", async () => {
  const request = await createBrowserAdapter(config).createRequest(
    options,
    discovery,
  );
  request.cancel();
  await expect(request.prompt()).rejects.toThrow(
    "Sign in could not be completed.",
  );
  expect(native.open).not.toHaveBeenCalled();
});
it("preserves the real Android SDK lock until the tab settles and ignores late credentials", async () => {
  native.platform.OS = "android";
  native.dismiss.mockImplementation(() => {
    throw new Error("dismissBrowser unavailable");
  });
  const tab = deferred<{ type: string; url: string }>();
  native.open.mockReturnValueOnce(tab.promise);
  const f = fixture();
  const auth = createAuthSession(
    { ...config, browserTimeoutMs: 1000 },
    { ...f, browser: createBrowserAdapter(config) },
  );
  const login = auth.signIn().catch(() => null);
  await vi.waitFor(() => expect(native.open).toHaveBeenCalledOnce());
  await auth.signOut();
  await login;
  expect(native.dismiss).not.toHaveBeenCalled();
  await expect(auth.signIn()).rejects.toThrow(
    "Sign in could not be completed.",
  );
  expect(native.open).toHaveBeenCalledOnce();
  tab.resolve({
    type: "success",
    url: `${config.redirectUri}?code=late&state=${"ab".repeat(32)}`,
  });
  await new Promise((resolve) => setTimeout(resolve, 0));
  expect(f.readCredential()).toBeNull();
  expect(
    f.network.mock.calls.some(([input]) => String(input).endsWith("/token")),
  ).toBe(false);
  await auth.signIn();
  expect(f.readCredential()).toBe("refresh.test");
});
