import { describe, expect, it, vi } from "vitest";
import { readFileSync } from "node:fs";
import { createAuthSession } from "./auth-session";
import { createAuthConfig } from "../config/auth";
import { config, metadata, tokens, fixture, deferred } from "../test/fixtures";

describe("native authentication", () => {
  it("discards browser preparation completed after logout without opening it", async () => {
    const f = fixture();
    const preparation = deferred<typeof f.request>();
    f.browser.createRequest.mockReturnValue(preparation.promise);
    const auth = createAuthSession(config, f);
    const login = auth.signIn().catch(() => null);
    await vi.waitFor(() => expect(f.browser.createRequest).toHaveBeenCalled());
    await auth.signOut();
    preparation.resolve(f.request);
    await login;
    await vi.waitFor(() => expect(f.request.cancel).toHaveBeenCalled());
    expect(f.request.prompt).not.toHaveBeenCalled();
    expect(f.readCredential()).toBeNull();
  });
  it("bounds browser preparation and discards its late completion", async () => {
    const f = fixture();
    const preparation = deferred<typeof f.request>();
    f.browser.createRequest.mockReturnValue(preparation.promise);
    const auth = createAuthSession({ ...config, browserTimeoutMs: 10 }, f);
    await expect(auth.signIn()).rejects.toThrow(
      "Sign in could not be completed.",
    );
    preparation.resolve(f.request);
    await vi.waitFor(() => expect(f.request.cancel).toHaveBeenCalled());
    expect(f.request.prompt).not.toHaveBeenCalled();
    expect(f.readCredential()).toBeNull();
  });
  it("retires failed deletion after a fenced successful replacement login", async () => {
    const f = fixture();
    const auth = createAuthSession(config, f);
    await auth.signIn();
    f.storage.remove.mockRejectedValueOnce(new Error("locked"));
    await auth.signOut().catch(() => {});
    await auth.signIn();
    await auth.initialize();
    expect(f.readCredential()).toBe("refresh.test");
    expect(await auth.getAccessToken()).toBe("access.test");
    expect(auth.getSnapshot().signedIn).toBe(true);
  });
  it("reports uncertain local deletion separately from remote provider failure", async () => {
    const f = fixture();
    const auth = createAuthSession(config, f);
    await auth.signIn();
    f.storage.remove.mockRejectedValueOnce(new Error("private details"));
    await expect(auth.signOut()).rejects.toThrow(
      "Local sign out could not be confirmed. Retry account check.",
    );
    expect(await auth.getAccessToken()).toBeNull();
    await auth.initialize();
    expect(f.readCredential()).toBeNull();
  });
  it("fences credential restoration started synchronously by a sign-out state subscriber", async () => {
    const f = fixture();
    const auth = createAuthSession(config, f);
    await auth.signIn();
    let restoration: Promise<void> | undefined;
    const unsubscribe = auth.subscribe(() => {
      if (!auth.getSnapshot().signedIn && !restoration)
        restoration = auth.initialize().catch(() => {});
    });
    await auth.signOut();
    await restoration;
    unsubscribe();
    expect(await auth.getAccessToken()).toBeNull();
    expect(f.readCredential()).toBeNull();
  });
  it("sanitizes secure-storage failure during terminal refresh cleanup", async () => {
    const f = fixture();
    const auth = createAuthSession(config, f);
    await auth.signIn();
    f.now.mockReturnValue(900000);
    f.network.mockResolvedValue(
      Response.json({ error: "invalid_grant" }, { status: 400 }),
    );
    f.storage.remove.mockRejectedValue(new Error("private storage details"));
    await expect(auth.getAccessToken()).rejects.toThrow(
      "Authentication is temporarily unavailable. Try again.",
    );
    expect(await auth.getAccessToken()).toBeNull();
  });
  it("rejects malformed token responses without persistence and clears malformed refresh results", async () => {
    for (const patch of [
      { access_token: "unsafe\r\ncredential" },
      { refresh_token: "" },
      { expires_in: 901 },
      { token_type: "Basic" },
    ]) {
      const f = fixture();
      f.network.mockImplementation(async (input) =>
        String(input).endsWith("/token")
          ? Response.json({ ...tokens, ...patch })
          : Response.json(metadata),
      );
      const auth = createAuthSession(config, f);
      await expect(auth.signIn()).rejects.toThrow();
      expect(f.readCredential()).toBeNull();
      const r = fixture();
      const restored = createAuthSession(config, r);
      await restored.signIn();
      r.now.mockReturnValue(900000);
      r.network.mockResolvedValue(Response.json({ ...tokens, ...patch }));
      await restored.getAccessToken().catch(() => null);
      expect(r.readCredential()).toBeNull();
    }
  });
  it("rejects replay from an older browser transaction with new cryptographic state", async () => {
    const f = fixture();
    const auth = createAuthSession(config, f);
    await auth.signIn();
    await auth.signOut();
    f.request.state = "new-random-state";
    await expect(auth.signIn()).rejects.toThrow();
    expect(f.readCredential()).toBeNull();
  });
  it("fences a delayed API 401 so it cannot clear a replacement login", async () => {
    const f = fixture();
    const auth = createAuthSession(config, f);
    await auth.signIn();
    const wait = deferred<Response>();
    f.network.mockImplementation(async (input) =>
      String(input instanceof Request ? input.url : input).endsWith(
        "/api/status",
      )
        ? wait.promise
        : new Response(null, { status: 204 }),
    );
    const oldCall = auth.apiFetch("/api/status").catch(() => null);
    await new Promise((r) => setTimeout(r, 1));
    await auth.signOut();
    f.network.mockImplementation(async (input) =>
      String(input).endsWith("/token")
        ? Response.json({ ...tokens, access_token: "replacement.access" })
        : Response.json(metadata),
    );
    await auth.signIn();
    wait.resolve(new Response(null, { status: 401 }));
    await oldCall;
    expect(await auth.getAccessToken()).toBe("replacement.access");
    expect(f.readCredential()).toBe("refresh.test");
  });
  it("serializes logout deletion after an already-started refresh credential write", async () => {
    const f = fixture();
    const wait = deferred<void>();
    const original = f.storage.set.getMockImplementation()!;
    f.storage.set.mockImplementation(async (value) => {
      await wait.promise;
      await original(value);
    });
    const auth = createAuthSession(config, f);
    const login = auth.signIn().catch(() => null);
    await new Promise((r) => setTimeout(r, 1));
    const logout = auth.signOut();
    wait.resolve();
    await Promise.all([login, logout]);
    expect(f.readCredential()).toBeNull();
    expect(await auth.getAccessToken()).toBeNull();
  });
  it("fences pending browser credentials on logout even when dismissal cannot settle the prompt", async () => {
    const f = fixture();
    const prompt = deferred<{ type: string; url: string }>();
    f.request.prompt.mockReturnValue(prompt.promise);
    const auth = createAuthSession(config, f);
    const login = auth.signIn().catch(() => null);
    await new Promise((r) => setTimeout(r, 1));
    await auth.signOut();
    expect(f.request.cancel).toHaveBeenCalled();
    prompt.resolve({
      type: "success",
      url: `${config.redirectUri}?code=late&state=random-state`,
    });
    await login;
    expect(f.readCredential()).toBeNull();
    expect(await auth.getAccessToken()).toBeNull();
    expect(
      f.network.mock.calls.some(([input]) => String(input).endsWith("/token")),
    ).toBe(false);
  });
  it("retries failed secure deletion without restoring the old credential", async () => {
    const f = fixture();
    const auth = createAuthSession(config, f);
    await auth.signIn();
    f.storage.remove.mockRejectedValueOnce(new Error("locked"));
    await auth.signOut().catch(() => {});
    await auth.initialize();
    expect(f.readCredential()).toBeNull();
    expect(await auth.getAccessToken()).toBeNull();
  });
  it("uses the public realm contract and exact registered custom redirect", () => {
    const actual = createAuthConfig({}, true);
    const realm = JSON.parse(
      readFileSync(
        new URL(
          "../../../deploy/keycloak/realms/expense-tracker-realm.json",
          import.meta.url,
        ),
        "utf8",
      ),
    );
    expect(actual.clientId).toBe("expense-tracker-mobile");
    expect(actual.redirectUri).toBe("expensetracker://auth/callback");
    expect(
      realm.clients.find(
        (c: { clientId: string }) => c.clientId === actual.clientId,
      ).redirectUris,
    ).toContain(actual.redirectUri);
    expect(actual.issuer).toBe("http://localhost:8080/realms/expense-tracker");
    expect(() =>
      createAuthConfig(
        { EXPO_PUBLIC_OIDC_ISSUER: "http://evil/realms/expense-tracker" },
        false,
      ),
    ).toThrow("Authentication configuration is unavailable.");
  });
  it("creates S256 code flow and persists only the refresh credential", async () => {
    const f = fixture();
    const auth = createAuthSession(config, f);
    await auth.signIn();
    expect(f.browser.createRequest).toHaveBeenCalledWith(
      expect.objectContaining({
        clientId: "expense-tracker-mobile",
        redirectUri: "expensetracker://auth/callback",
        responseType: "code",
        usePKCE: true,
        codeChallengeMethod: "S256",
        scopes: ["openid"],
      }),
      expect.objectContaining({
        authorizationEndpoint: metadata.authorization_endpoint,
      }),
    );
    expect(await auth.getAccessToken()).toBe("access.test");
    expect(f.readCredential()).toBe("refresh.test");
    const tokenCall = f.network.mock.calls.find((c) =>
      String(c[0]).endsWith("/token"),
    )!;
    const body = String(tokenCall[1]?.body);
    expect(body).toContain("code_verifier=");
    expect(body).not.toContain("client_secret");
    expect(f.request.prompt).toHaveBeenCalledOnce();
  });
  it.each([
    "state=forged&code=code",
    "state=random-state&state=random-state&code=code",
    "state=random-state&code=code&error=access_denied",
    "state=random-state&code=code&code=other",
    "state=random-state&code=code&iss=https%3A%2F%2Fevil",
  ])(
    "rejects forged or ambiguous callback %s without storage",
    async (query) => {
      const f = fixture();
      f.request.prompt.mockResolvedValue({
        type: "success",
        url: `${config.redirectUri}?${query}`,
      });
      await expect(createAuthSession(config, f).signIn()).rejects.toThrow(
        "Sign in could not be completed.",
      );
      expect(f.readCredential()).toBeNull();
    },
  );
  it("rejects callback authority/fragment and absent PKCE verifier", async () => {
    for (const url of [
      "expensetracker://other/callback?state=random-state&code=code",
      `${config.redirectUri}?state=random-state&code=code#token=x`,
    ]) {
      const f = fixture();
      f.request.prompt.mockResolvedValue({ type: "success", url });
      await expect(createAuthSession(config, f).signIn()).rejects.toThrow();
      expect(f.readCredential()).toBeNull();
    }
    const f = fixture();
    f.request.codeVerifier = "";
    await expect(createAuthSession(config, f).signIn()).rejects.toThrow();
  });
  it("rejects discovery issuer or endpoint drift before opening browser", async () => {
    for (const patch of [
      { issuer: "https://evil" },
      { token_endpoint: "https://evil/token" },
      { authorization_endpoint: metadata.authorization_endpoint + "?secret=x" },
      { code_challenge_methods_supported: ["plain"] },
    ]) {
      const f = fixture();
      f.network.mockResolvedValue(Response.json({ ...metadata, ...patch }));
      await expect(createAuthSession(config, f).signIn()).rejects.toThrow();
      expect(f.request.prompt).not.toHaveBeenCalled();
    }
  });
  it("coalesces refresh and persists rotation only once", async () => {
    const f = fixture();
    const auth = createAuthSession(config, f);
    await auth.signIn();
    f.now.mockReturnValue(900000);
    const wait = deferred<Response>();
    f.network.mockImplementation(async () => wait.promise);
    const first = auth.getAccessToken();
    const second = auth.getAccessToken();
    await new Promise((r) => setTimeout(r, 1));
    wait.resolve(
      Response.json({
        ...tokens,
        access_token: "new.access",
        refresh_token: "new.refresh",
      }),
    );
    expect(await first).toBe("new.access");
    expect(await second).toBe("new.access");
    expect(f.readCredential()).toBe("new.refresh");
    expect(f.storage.set).toHaveBeenCalledTimes(2);
  });
  it("does not revive a session when logout fences a pending refresh", async () => {
    const f = fixture();
    const auth = createAuthSession(config, f);
    await auth.signIn();
    f.now.mockReturnValue(900000);
    const wait = deferred<Response>();
    f.network.mockImplementation(async (input) =>
      String(input).endsWith("/token")
        ? wait.promise
        : new Response(null, { status: 204 }),
    );
    const refresh = auth.getAccessToken();
    await new Promise((r) => setTimeout(r, 1));
    await auth.signOut();
    wait.resolve(Response.json(tokens));
    await refresh.catch(() => null);
    expect(await auth.getAccessToken()).toBeNull();
    expect(f.readCredential()).toBeNull();
    expect(auth.getSnapshot().signedIn).toBe(false);
  });
  it("clears terminal refresh failure while retaining retry credentials on outage", async () => {
    for (const status of [400, 401, 503]) {
      const f = fixture();
      const auth = createAuthSession(config, f);
      await auth.signIn();
      f.now.mockReturnValue(900000);
      f.network.mockResolvedValue(
        Response.json(
          { error: "invalid_grant", detail: "private" },
          { status },
        ),
      );
      await auth.getAccessToken().catch(() => null);
      expect(f.readCredential()).toBe(status === 503 ? "refresh.test" : null);
    }
  });
  it("restores only a refresh credential and obtains a fresh memory access token", async () => {
    const f = fixture();
    await f.storage.set("old.refresh");
    const auth = createAuthSession(config, f);
    await auth.initialize();
    expect(await auth.getAccessToken()).toBe("access.test");
    expect(
      String(
        f.network.mock.calls.find((c) => String(c[0]).endsWith("/token"))![1]
          ?.body,
      ),
    ).toContain("refresh_token=old.refresh");
  });
  it("always clears local logout and reports fixed partial remote failure", async () => {
    const f = fixture();
    const auth = createAuthSession(config, f);
    await auth.signIn();
    f.network.mockResolvedValue(
      Response.json({ private: "token" }, { status: 503 }),
    );
    await expect(auth.signOut()).rejects.toThrow(
      "Signed out on this device. Provider sign out could not be confirmed.",
    );
    expect(f.readCredential()).toBeNull();
    expect(await auth.getAccessToken()).toBeNull();
  });
  it("logout-all calls typed API before clearing and retains credentials for retry", async () => {
    const f = fixture();
    const auth = createAuthSession(config, f);
    await auth.signIn();
    f.network.mockImplementation(async (input, init) => {
      const req = input instanceof Request ? input : new Request(input, init);
      expect(req.url).toBe(
        "http://localhost:5000/api/account/sessions/revoke-all",
      );
      expect(req.method).toBe("POST");
      expect(req.headers.get("authorization")).toBe("Bearer access.test");
      expect(f.readCredential()).toBe("refresh.test");
      return new Response(null, { status: 503 });
    });
    await expect(auth.signOutAll()).rejects.toThrow(
      "All-device sign out could not be completed. Try again.",
    );
    expect(f.readCredential()).toBe("refresh.test");
    f.network.mockResolvedValue(new Response(null, { status: 204 }));
    await auth.signOutAll();
    expect(f.readCredential()).toBeNull();
  });
  it("clears logout-all on terminal 401 and rejects success-shaped 200", async () => {
    for (const status of [401, 200]) {
      const f = fixture();
      const auth = createAuthSession(config, f);
      await auth.signIn();
      f.network.mockResolvedValue(new Response(null, { status }));
      await expect(auth.signOutAll()).rejects.toThrow();
      expect(f.readCredential()).toBe(status === 401 ? null : "refresh.test");
    }
  });
  it("bounds discovery stalls and cancels timed-out browser without token exchange", async () => {
    const f = fixture();
    f.network.mockImplementation(() => new Promise(() => {}));
    await expect(createAuthSession(config, f).signIn()).rejects.toThrow(
      "Sign in could not be completed.",
    );
    const b = fixture();
    b.request.prompt.mockImplementation(() => new Promise(() => {}));
    await expect(createAuthSession(config, b).signIn()).rejects.toThrow();
    expect(b.request.cancel).toHaveBeenCalled();
    expect(b.readCredential()).toBeNull();
  });
});
