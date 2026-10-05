// @vitest-environment node
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import * as loginRoute from "./login/route";
import * as callbackRoute from "./callback/route";
import * as logoutRoute from "./logout/route";
import * as logoutAllRoute from "./logout-all/route";
import * as sessionRoute from "./session/route";
import { RedisSessionStore } from "../../lib/auth/session-store";
import { RedisLoginTransactions } from "../../lib/auth/login-transactions";
import { MemoryRedis } from "../../lib/auth/redis-test-double.mjs";
import { createOidcClient } from "../../lib/auth/oidc";
import { providerFixture } from "../../test/oidc-provider";
import { authEnv } from "../../test/auth-env";
import { getValidAccessToken } from "../../lib/auth/current-session";
vi.mock("server-only", () => ({}));
const runtime = vi.hoisted(() => ({ services: {} as unknown }));
vi.mock("../../lib/auth/runtime", () => ({
  getAuthServices: () => runtime.services,
}));

describe("authentication routes", () => {
  let provider: ReturnType<typeof providerFixture>;
  let sessions: RedisSessionStore;
  let transactions: RedisLoginTransactions;
  let apiStatus: number;
  let apiCalls: Request[];
  const request = (
    path: string,
    cookie = "",
    method = "GET",
    origin = authEnv.APP_ORIGIN,
  ) =>
    new Request(`${authEnv.APP_ORIGIN}${path}`, {
      method,
      headers: {
        cookie,
        ...(method === "POST"
          ? { origin, "sec-fetch-site": "same-origin" }
          : {}),
      },
    });
  const cookie = (response: Response, name: string) =>
    response.headers
      .get("set-cookie")
      ?.match(new RegExp(`${name}=([^;]+)`))?.[1] ?? "";
  beforeEach(() => {
    for (const [key, value] of Object.entries(authEnv)) vi.stubEnv(key, value);
    vi.stubEnv("API_BASE_URL", "http://api:8080");
    provider = providerFixture();
    const redis = new MemoryRedis(Date.now);
    sessions = new RedisSessionStore(redis, {
      realm: "expense-tracker",
      encryptionKey: authEnv.SESSION_ENCRYPTION_KEY,
    });
    transactions = new RedisLoginTransactions(
      redis,
      "expense-tracker",
      authEnv.SESSION_ENCRYPTION_KEY,
    );
    apiStatus = 204;
    apiCalls = [];
    runtime.services = {
      sessions,
      transactions,
      oidc: createOidcClient(authEnv, provider.fetcher),
      fetcher: async (input: RequestInfo | URL, init: RequestInit) => {
        const req = input instanceof Request ? input : new Request(input, init);
        apiCalls.push(req);
        expect(req.headers.get("authorization")).toBe("Bearer private-access");
        expect(req.url).toBe("http://api:8080/api/account/sessions/revoke-all");
        expect(req.method).toBe("POST");
        expect(req.headers.get("cookie")).toBeNull();
        const currentCookie = req.headers.get("authorization");
        expect(currentCookie).not.toBeNull();
        return new Response(apiStatus === 204 ? null : "private-api-detail", {
          status: apiStatus,
        });
      },
    };
  });
  afterEach(() => vi.unstubAllEnvs());
  const signIn = async (returnTo = "/expenses", previous = "") => {
    const started = await loginRoute.GET(
      request(`/auth/login?returnTo=${encodeURIComponent(returnTo)}`),
    );
    const url = new URL(started.headers.get("location")!);
    provider.setLogin(url);
    const transactionCookie = `et_login=${cookie(started, "et_login")}`;
    const callback = `/auth/callback?code=synthetic-code&state=${url.searchParams.get("state")}&iss=${encodeURIComponent(authEnv.OIDC_ISSUER)}`;
    const completed = await callbackRoute.GET(
      request(
        callback,
        `${transactionCookie}${previous ? `; et_session=${previous}` : ""}`,
      ),
    );
    return {
      started,
      completed,
      callback,
      transactionCookie,
      id: cookie(completed, "et_session"),
    };
  };
  it("creates a browser-bound session only after token validation and rotates an existing cookie", async () => {
    const first = await signIn();
    expect(first.completed.status).toBe(303);
    expect(first.completed.headers.get("location")).toBe(
      "http://localhost:3000/expenses",
    );
    expect(first.id).toMatch(/^[A-Za-z0-9_-]{43}$/);
    expect(first.completed.headers.get("set-cookie")).toContain("HttpOnly");
    expect(first.completed.headers.get("cache-control")).toBe("no-store");
    expect(first.completed.headers.get("referrer-policy")).toBe("no-referrer");
    const next = await signIn("/", first.id);
    expect(next.id).not.toBe(first.id);
    expect(await sessions.read(first.id)).toBeNull();
    expect((await sessions.read(next.id))?.subject).toBe("user-a");
    expect(
      await getValidAccessToken(
        request("/api/status", `et_session=${next.id}`),
        process.env,
      ),
    ).toBe("private-access");
  });
  it("consumes the browser transaction and rejects callback replay or a missing browser binding", async () => {
    const signed = await signIn();
    const replay = await callbackRoute.GET(
      request(signed.callback, signed.transactionCookie),
    );
    expect(replay.status).toBe(400);
    expect(replay.headers.get("set-cookie")).not.toMatch(
      /et_session=[A-Za-z0-9_-]{43}/,
    );
    expect((await callbackRoute.GET(request(signed.callback))).status).toBe(
      400,
    );
  });
  it("does not create a session after nonce validation fails and returns a fixed safe error", async () => {
    provider.setClaims({ nonce: "forged" });
    const signed = await signIn();
    expect(signed.completed.status).toBe(400);
    expect(signed.id).toBe("");
    expect(await signed.completed.text()).toBe(
      '{"error":"Authentication failed"}',
    );
    expect(signed.completed.headers.get("location")).toBeNull();
  });
  it("returns retryable callback failures when transaction storage is unavailable", async () => {
    const started = await loginRoute.GET(request("/auth/login"));
    const url = new URL(started.headers.get("location")!);
    vi.spyOn(transactions, "consume").mockRejectedValueOnce(
      new Error("private-redis-detail"),
    );
    const response = await callbackRoute.GET(
      request(
        `/auth/callback?code=c&state=${url.searchParams.get("state")}`,
        `et_login=${cookie(started, "et_login")}`,
      ),
    );
    expect(response.status).toBe(503);
    expect(await response.text()).toBe(
      '{"error":"Authentication unavailable"}',
    );
    expect(response.headers.get("set-cookie")).not.toMatch(
      /et_session=[A-Za-z0-9_-]{43}/,
    );
  });
  it("returns retryable callback failure on provider outage without accepting credentials", async () => {
    const started = await loginRoute.GET(request("/auth/login"));
    const url = new URL(started.headers.get("location")!);
    runtime.services = {
      ...(runtime.services as object),
      oidc: createOidcClient(authEnv, async () => {
        throw new Error("private-provider-detail");
      }),
    };
    const response = await callbackRoute.GET(
      request(
        `/auth/callback?code=c&state=${url.searchParams.get("state")}`,
        `et_login=${cookie(started, "et_login")}`,
      ),
    );
    expect(response.status).toBe(503);
    expect(await response.text()).toBe(
      '{"error":"Authentication unavailable"}',
    );
  });
  it("throttles ten login starts in a shared bounded partition despite spoofed IP headers", async () => {
    for (let i = 0; i < 10; i++) {
      const req = new Request(`${authEnv.APP_ORIGIN}/auth/login`, {
        headers: {
          "x-forwarded-for": `192.0.2.${i}`,
          "x-real-ip": `192.0.2.${i}`,
        },
      });
      expect((await loginRoute.GET(req)).status).toBe(303);
    }
    const limited = await loginRoute.GET(request("/auth/login"));
    expect(limited.status).toBe(429);
    expect(limited.headers.get("retry-after")).toBe("60");
  });
  it.each(["//evil.test", "/%252f%252fevil.test", "/auth/login"])(
    "never redirects login to unsafe return target %s",
    async (target) => {
      expect((await signIn(target)).completed.headers.get("location")).toBe(
        "http://localhost:3000/",
      );
    },
  );
  it("returns only minimal signed-in state and clears invalid cookies", async () => {
    const signed = await signIn();
    const response = await sessionRoute.GET(
      request("/auth/session", `et_session=${signed.id}`),
    );
    expect(await response.json()).toEqual({ authenticated: true });
    expect(response.headers.get("cache-control")).toBe("no-store");
    const absent = await sessionRoute.GET(
      request("/auth/session", `et_session=${"a".repeat(43)}`),
    );
    expect(await absent.json()).toEqual({ authenticated: false });
    expect(absent.headers.get("set-cookie")).toContain("Max-Age=0");
  });
  it("deletes the local session before provider logout and returns only after provider completion", async () => {
    const signed = await signIn();
    const original = provider.fetcher;
    runtime.services = {
      ...(runtime.services as object),
      oidc: createOidcClient(authEnv, async (input, init) => {
        if (String(input).includes("/logout"))
          expect(await sessions.read(signed.id)).toBeNull();
        return original(input, init);
      }),
    };
    const response = await logoutRoute.POST(
      request("/auth/logout", `et_session=${signed.id}`, "POST"),
    );
    expect(response.status).toBe(303);
    expect(response.headers.get("location")).toBe("http://localhost:3000/");
    expect(response.headers.get("set-cookie")).toContain("Max-Age=0");
    expect(
      provider.calls.filter((call) => call.url.pathname.endsWith("/logout")),
    ).toHaveLength(1);
  });
  it("keeps local logout effective and reports provider failure safely", async () => {
    const signed = await signIn();
    provider.failLogout();
    const response = await logoutRoute.POST(
      request("/auth/logout", `et_session=${signed.id}`, "POST"),
    );
    expect(response.status).toBe(503);
    expect(await sessions.read(signed.id)).toBeNull();
    expect(response.headers.get("set-cookie")).toContain("Max-Age=0");
    expect(await response.text()).not.toContain("private-provider-detail");
  });
  it("uses the generated authenticated revoke-all route before clearing the initiating session", async () => {
    const signed = await signIn();
    const fetcher = (runtime.services as { fetcher: typeof fetch }).fetcher;
    runtime.services = {
      ...(runtime.services as object),
      fetcher: async (input: RequestInfo | URL, init: RequestInit) => {
        expect(await sessions.read(signed.id)).not.toBeNull();
        return fetcher(input, init);
      },
    };
    const response = await logoutAllRoute.POST(
      request("/auth/logout-all", `et_session=${signed.id}`, "POST"),
    );
    expect(response.status).toBe(303);
    expect(await sessions.read(signed.id)).toBeNull();
    expect(response.headers.get("set-cookie")).toContain("Max-Age=0");
    expect(apiCalls).toHaveLength(1);
  });
  it.each([429, 503, 302])(
    "retains retry credentials on revoke-all %s and hides API details",
    async (status) => {
      const signed = await signIn();
      apiStatus = status;
      const response = await logoutAllRoute.POST(
        request("/auth/logout-all", `et_session=${signed.id}`, "POST"),
      );
      expect(response.status).toBe(status === 429 ? 429 : 503);
      expect(await sessions.read(signed.id)).not.toBeNull();
      expect(response.headers.get("set-cookie")).not.toContain("Max-Age=0");
      expect(await response.text()).not.toContain("private-api-detail");
      apiStatus = 204;
      expect(
        (
          await logoutAllRoute.POST(
            request("/auth/logout-all", `et_session=${signed.id}`, "POST"),
          )
        ).status,
      ).toBe(303);
    },
  );
  it("rejects cross-origin mutation before any local or remote side effect and exports POST only", async () => {
    const signed = await signIn();
    for (const [route, path] of [
      [logoutRoute, "/auth/logout"],
      [logoutAllRoute, "/auth/logout-all"],
    ] as const) {
      expect("GET" in route).toBe(false);
      expect(
        (
          await route.POST(
            request(
              path,
              `et_session=${signed.id}`,
              "POST",
              "https://evil.test",
            ),
          )
        ).status,
      ).toBe(403);
    }
    expect(await sessions.read(signed.id)).not.toBeNull();
    expect(apiCalls).toHaveLength(0);
    expect(
      provider.calls.filter((call) => call.url.pathname.endsWith("/logout")),
    ).toHaveLength(0);
  });
  it("does not leak configuration or storage exceptions", async () => {
    runtime.services = {
      ...(runtime.services as object),
      transactions: {
        allowLogin: async () => {
          throw new Error(authEnv.OIDC_CLIENT_SECRET);
        },
      },
    };
    const response = await loginRoute.GET(request("/auth/login"));
    expect(response.status).toBe(503);
    expect(await response.text()).toBe(
      '{"error":"Authentication unavailable"}',
    );
  });
  it("preserves authenticated retry after a canceled revoke-all request", async () => {
    const signed = await signIn();
    let aborted = false;
    runtime.services = {
      ...(runtime.services as object),
      fetcher: async (input: Request) =>
        new Promise((_resolve, reject) => {
          input.signal.addEventListener(
            "abort",
            () => {
              aborted = true;
              reject(new Error("private-api-detail"));
            },
            { once: true },
          );
        }),
    };
    const controller = new AbortController();
    const original = request(
      "/auth/logout-all",
      `et_session=${signed.id}`,
      "POST",
    );
    const pending = logoutAllRoute.POST(
      new Request(original, { signal: controller.signal }),
    );
    await new Promise((resolve) => setTimeout(resolve, 10));
    controller.abort();
    const response = await pending;
    expect(response.status).toBe(503);
    expect(aborted).toBe(true);
    expect(await sessions.read(signed.id)).not.toBeNull();
    expect(response.headers.get("set-cookie") ?? "").not.toContain("Max-Age=0");
    expect(await response.text()).not.toContain("private-api-detail");
  });
});
