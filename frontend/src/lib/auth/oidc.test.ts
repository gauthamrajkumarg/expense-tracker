// @vitest-environment node
import { describe, expect, it, vi } from "vitest";
import { createOidcClient, OidcUnavailableError } from "./oidc";
import { providerFixture } from "../../test/oidc-provider";
import { authEnv } from "../../test/auth-env";
vi.mock("server-only", () => ({}));
const callback = (state: string) =>
  new Request(
    `${authEnv.OIDC_REDIRECT_URI}?code=synthetic-code&state=${state}&iss=${encodeURIComponent(authEnv.OIDC_ISSUER)}`,
  );

describe("server OIDC protocol", () => {
  it.each([false, true])(
    "rejects streamed oversized discovery (Content-Length=%s), cancels and recovers",
    async (advertised) => {
      const provider = providerFixture();
      let oversized = true;
      let cancelled = false;
      let consumed = 0;
      let providerSignal: AbortSignal | undefined;
      const content = new TextEncoder().encode(
        JSON.stringify({
          ...provider.metadata,
          padding: "private-provider-body".repeat(6000),
        }),
      );
      const fetcher: typeof fetch = (input, init) => {
        if (
          oversized &&
          String(input).endsWith("/.well-known/openid-configuration")
        ) {
          providerSignal = init?.signal ?? undefined;
          return Promise.resolve(
            new Response(
              new ReadableStream({
                pull(controller) {
                  if (consumed >= content.length) {
                    controller.close();
                    return;
                  }
                  const end = Math.min(consumed + 4096, content.length);
                  controller.enqueue(content.subarray(consumed, end));
                  consumed = end;
                },
                cancel() {
                  cancelled = true;
                },
              }),
              {
                headers: {
                  "content-type": "application/json",
                  ...(advertised
                    ? { "content-length": String(content.length) }
                    : {}),
                },
              },
            ),
          );
        }
        return provider.fetcher(input, init);
      };
      const client = createOidcClient(authEnv, fetcher);
      await expect(client.ready()).rejects.toThrow(/^Authentication failed$/);
      expect(cancelled).toBe(true);
      expect(providerSignal?.aborted).toBe(true);
      expect(consumed).toBeLessThan(content.length);
      oversized = false;
      await expect(client.ready()).resolves.toBeUndefined();
      await expect(client.begin("/")).resolves.toHaveProperty("url");
    },
  );
  it("uses fresh private-authority keys and accepts only registered private logout redirects", async () => {
    const provider = providerFixture();
    for (const name of [
      "token_endpoint",
      "jwks_uri",
      "end_session_endpoint",
    ] as const)
      provider.metadata[name] = provider.metadata[name].replace(
        "localhost",
        "keycloak",
      );
    const client = createOidcClient(authEnv, provider.fetcher);
    await client.ready();
    const login = await client.begin("/");
    provider.setLogin(login.url);
    const session = await client.complete(
      callback(login.transaction.state),
      login.transaction,
    );
    await expect(client.logout(session)).resolves.toBeUndefined();
    provider.metadata.issuer = "https://evil.test";
    await expect(client.ready()).rejects.toThrow("Authentication failed");
    provider.metadata.issuer = authEnv.OIDC_ISSUER;
    await expect(client.ready()).resolves.toBeUndefined();
    expect(
      provider.calls.every(
        (call) => call.url.origin === "http://keycloak:8080",
      ),
    ).toBe(true);
  });
  it.each(["empty", "redirect", "malformed"])(
    "fails closed for %s signing keys",
    async (kind) => {
      const provider = providerFixture();
      const fetcher: typeof fetch = (input, init) => {
        if (String(input).endsWith("/certs"))
          return Promise.resolve(
            kind === "empty"
              ? Response.json({ keys: [] })
              : kind === "redirect"
                ? new Response(null, {
                    status: 302,
                    headers: { location: "https://evil.test" },
                  })
                : Response.json({ keys: [{ kty: "RSA" }] }),
          );
        return provider.fetcher(input, init);
      };
      await expect(createOidcClient(authEnv, fetcher).ready()).rejects.toThrow(
        "Authentication failed",
      );
    },
  );
  const setup = async () => {
    const provider = providerFixture();
    const client = createOidcClient(authEnv, provider.fetcher);
    const login = await client.begin("/expenses");
    provider.setLogin(login.url);
    return { provider, client, login };
  };
  it("uses confidential Authorization Code with random state/nonce and S256 PKCE", async () => {
    const { provider, client, login } = await setup();
    const next = await client.begin("/");
    expect(login.url.origin).toBe("http://localhost:8080");
    expect(login.url.searchParams.get("response_type")).toBe("code");
    expect(login.url.searchParams.get("scope")).toBe("openid");
    expect(login.url.searchParams.get("code_challenge_method")).toBe("S256");
    expect(login.url.searchParams.get("redirect_uri")).toBe(
      authEnv.OIDC_REDIRECT_URI,
    );
    expect(login.transaction.state).not.toBe(next.transaction.state);
    expect(login.transaction.nonce).not.toBe(next.transaction.nonce);
    expect(login.url.href).not.toContain(login.transaction.codeVerifier);
    expect(login.url.href).not.toContain(authEnv.OIDC_CLIENT_SECRET);
    const session = await client.complete(
      callback(login.transaction.state),
      login.transaction,
    );
    expect(session.subject).toBe("user-a");
    expect(session.issuer).toBe(authEnv.OIDC_ISSUER);
    expect(session.accessToken).toBe("private-access");
    const exchange = provider.calls.find((call) =>
      call.url.pathname.endsWith("/token"),
    )!;
    expect(new Headers(exchange.init.headers).get("authorization")).toMatch(
      /^Basic /,
    );
    expect(exchange.url.origin).toBe("http://keycloak:8080");
    expect(exchange.init.redirect).toBe("manual");
    expect(exchange.init.signal).toBeInstanceOf(AbortSignal);
  });
  it.each([
    "state",
    "nonce",
    "pkce",
    "issuer",
    "response-issuer",
    "audience",
    "expiry",
    "callback",
    "duplicate",
    "provider-error",
    "missing-id-token",
    "signature",
    "transaction-expiry",
  ])("rejects invalid %s without accepting credentials", async (kind) => {
    const { provider, client, login } = await setup();
    const tx = { ...login.transaction };
    let request = callback(tx.state);
    if (kind === "state") request = callback("wrong-state");
    if (kind === "nonce") provider.setClaims({ nonce: "wrong-nonce" });
    if (kind === "pkce") tx.codeVerifier = "wrong-verifier";
    if (kind === "issuer")
      provider.setClaims({ iss: "https://evil.test/realms/expense-tracker" });
    if (kind === "audience") provider.setClaims({ aud: "another-client" });
    if (kind === "expiry") provider.setClaims({ exp: 1 });
    if (kind === "callback")
      request = new Request(request.url.replace("localhost:3000", "evil.test"));
    if (kind === "duplicate")
      request = new Request(`${request.url}&state=${tx.state}`);
    if (kind === "provider-error")
      request = new Request(
        `${authEnv.OIDC_REDIRECT_URI}?error=access_denied&error_description=private-provider-detail&state=${tx.state}`,
      );
    if (kind === "missing-id-token") provider.omitIdToken();
    if (kind === "signature") provider.corruptSignature();
    if (kind === "transaction-expiry") tx.createdAt = Date.now() - 300_000;
    if (kind === "response-issuer")
      request = new Request(
        request.url.replace(
          encodeURIComponent(authEnv.OIDC_ISSUER),
          encodeURIComponent("https://evil.test"),
        ),
      );
    await expect(client.complete(request, tx)).rejects.toThrow(
      "Authentication failed",
    );
  });
  it("validates issuer and every discovered endpoint before exposing a redirect", async () => {
    for (const field of [
      "issuer",
      "authorization_endpoint",
      "token_endpoint",
      "jwks_uri",
      "end_session_endpoint",
    ] as const) {
      const provider = providerFixture();
      provider.metadata[field] = "https://evil.test/";
      await expect(
        createOidcClient(authEnv, provider.fetcher).begin("/"),
      ).rejects.toThrow("Authentication failed");
    }
  });
  it("refreshes and rejects a changed subject in a refreshed ID token", async () => {
    const { provider, client, login } = await setup();
    const current = await client.complete(
      callback(login.transaction.state),
      login.transaction,
    );
    const refreshed = await client.refresh(current);
    expect(refreshed.accessToken).toBe("new-private-access");
    expect(refreshed.refreshToken).toBe("new-private-refresh");
    expect(refreshed.idToken).toBe(current.idToken);
    provider.returnRefreshIdToken();
    provider.setClaims({ sub: "user-b" });
    await expect(client.refresh(current)).rejects.toThrow(
      "Authentication failed",
    );
  });
  it("classifies a throttled refresh as temporarily unavailable", async () => {
    const provider = providerFixture();
    let throttleRefresh = false;
    const client = createOidcClient(authEnv, async (input, init) => {
      const url = new URL(input instanceof Request ? input.url : String(input));
      const body = new URLSearchParams(String(init?.body));
      if (
        throttleRefresh &&
        url.pathname.endsWith("/token") &&
        body.get("grant_type") === "refresh_token"
      )
        return Response.json(
          { error: "temporarily_unavailable" },
          { status: 429 },
        );
      return provider.fetcher(input, init);
    });
    const login = await client.begin("/");
    provider.setLogin(login.url);
    const session = await client.complete(
      callback(login.transaction.state),
      login.transaction,
    );

    throttleRefresh = true;
    await expect(client.refresh(session)).rejects.toBeInstanceOf(
      OidcUnavailableError,
    );
  });
  it("does not wait for a throttled response body to finish cancelling", async () => {
    const provider = providerFixture();
    let throttleRefresh = false;
    const client = createOidcClient(authEnv, async (input, init) => {
      const url = new URL(input instanceof Request ? input.url : String(input));
      const body = new URLSearchParams(String(init?.body));
      if (
        throttleRefresh &&
        url.pathname.endsWith("/token") &&
        body.get("grant_type") === "refresh_token"
      )
        return new Response(
          new ReadableStream({
            cancel: () => new Promise<void>(() => {}),
          }),
          { status: 429 },
        );
      return provider.fetcher(input, init);
    });
    const login = await client.begin("/");
    provider.setLogin(login.url);
    const session = await client.complete(
      callback(login.transaction.state),
      login.transaction,
    );

    throttleRefresh = true;
    const result = await Promise.race([
      client.refresh(session).then(
        () => null,
        (error: unknown) => error,
      ),
      new Promise<"timeout">((resolve) =>
        setTimeout(() => resolve("timeout"), 100),
      ),
    ]);

    expect(result).toBeInstanceOf(OidcUnavailableError);
  });
  it("positively classifies invalid_grant as terminal refresh rejection", async () => {
    const { provider, client, login } = await setup();
    const session = await client.complete(
      callback(login.transaction.state),
      login.transaction,
    );
    provider.failTokens();

    const error: unknown = await client.refresh(session).then(
      () => null,
      (failure: unknown) => failure,
    );

    expect(error).toMatchObject({
      name: "OidcTerminalRefreshError",
      message: "Authentication failed",
    });
    expect(error).toBeInstanceOf(Error);
    expect((error as Error).cause).toBeUndefined();
  });
  it("posts RP-initiated logout with the ID token only in a server-side form", async () => {
    const { provider, client, login } = await setup();
    const current = await client.complete(
      callback(login.transaction.state),
      login.transaction,
    );
    await client.logout(current);
    const logout = provider.calls.find((call) =>
      call.url.pathname.endsWith("/logout"),
    )!;
    expect(logout.init.method).toBe("POST");
    expect(logout.url.search).toBe("");
    expect(
      new URLSearchParams(String(logout.init.body)).get("id_token_hint"),
    ).toBe(current.idToken);
    expect(
      new URLSearchParams(String(logout.init.body)).get(
        "post_logout_redirect_uri",
      ),
    ).toBe("http://localhost:3000/");
    provider.failLogout();
    await expect(client.logout(current)).rejects.toThrow(
      "Authentication failed",
    );
  });
  it("does not send another issuer's ID token to the logout endpoint", async () => {
    const { provider, client, login } = await setup();
    const current = await client.complete(
      callback(login.transaction.state),
      login.transaction,
    );
    await expect(
      client.logout({
        ...current,
        issuer: "https://another.test/realms/expense-tracker",
      }),
    ).rejects.toThrow("Authentication failed");
    expect(
      provider.calls.filter((call) => call.url.pathname.endsWith("/logout")),
    ).toHaveLength(0);
  });
  it("canonicalizes an authenticated wildcard-listener callback to the registered public URL", async () => {
    const provider = providerFixture();
    const client = createOidcClient(
      { ...authEnv, HOSTNAME: "0.0.0.0", PORT: "3000" },
      provider.fetcher,
    );
    const login = await client.begin("/");
    provider.setLogin(login.url);
    const request = new Request(
      callback(login.transaction.state).url.replace(
        "localhost:3000",
        "0.0.0.0:3000",
      ),
      { headers: { host: "localhost:3000" } },
    );
    expect((await client.complete(request, login.transaction)).subject).toBe(
      "user-a",
    );
    const exchange = provider.calls.find((call) =>
      call.url.pathname.endsWith("/token"),
    )!;
    expect(
      new URLSearchParams(String(exchange.init.body)).get("redirect_uri"),
    ).toBe(authEnv.OIDC_REDIRECT_URI);
  });
  it("sanitizes redirects and token dependency errors without retrying", async () => {
    const { provider, client, login } = await setup();
    provider.failTokens();
    const error = await client
      .complete(callback(login.transaction.state), login.transaction)
      .catch((error: Error) => error);
    expect(error).toMatchObject({ message: "Authentication failed" });
    expect((error as Error).cause).toBeUndefined();
    expect(
      provider.calls.filter((call) => call.url.pathname.endsWith("/token")),
    ).toHaveLength(1);
    await expect(
      createOidcClient(
        authEnv,
        async () =>
          new Response(null, {
            status: 302,
            headers: { location: "https://evil.test" },
          }),
      ).begin("/"),
    ).rejects.toThrow("Authentication failed");
  });
  it("aborts discovery and does not leave a cached failure preventing recovery", async () => {
    const provider = providerFixture();
    let stalled = true;
    let aborted = false;
    const fetcher: typeof fetch = (input, init) =>
      stalled
        ? new Promise((_resolve, reject) => {
            init!.signal!.addEventListener(
              "abort",
              () => {
                aborted = true;
                reject(new Error("private-provider-detail"));
              },
              { once: true },
            );
          })
        : provider.fetcher(input, init);
    const client = createOidcClient(authEnv, fetcher);
    const controller = new AbortController();
    const pending = client.begin("/", controller.signal);
    await new Promise((resolve) => setTimeout(resolve, 10));
    controller.abort();
    await expect(pending).rejects.toThrow("Authentication failed");
    expect(aborted).toBe(true);
    stalled = false;
    expect((await client.begin("/")).url.pathname).toContain("/auth");
  });
  it.each(["discovery", "token", "logout"])(
    "actively aborts a stalled %s at the five-second operation deadline",
    async (phase) => {
      const provider = providerFixture();
      let stalled = false;
      let aborted = false;
      let active = 0;
      const fetcher: typeof fetch = (input, init) => {
        const url = String(input);
        const target = phase === "discovery" ? "/.well-known/" : `/${phase}`;
        if (!stalled || !url.includes(target))
          return provider.fetcher(input, init);
        active++;
        return new Promise((_resolve, reject) => {
          init!.signal!.addEventListener(
            "abort",
            () => {
              active--;
              aborted = true;
              reject(new Error("private-provider-detail"));
            },
            { once: true },
          );
        });
      };
      const client = createOidcClient(authEnv, fetcher);
      const login = await client.begin("/");
      provider.setLogin(login.url);
      const session = await client.complete(
        callback(login.transaction.state),
        login.transaction,
      );
      stalled = true;
      const started = Date.now();
      const pending =
        phase === "discovery"
          ? client.begin("/")
          : phase === "token"
            ? client.refresh(session)
            : client.logout(session);
      await expect(pending).rejects.toThrow("Authentication failed");
      expect(Date.now() - started).toBeLessThan(6_200);
      expect(aborted).toBe(true);
      expect(active).toBe(0);
    },
    8_000,
  );
});
