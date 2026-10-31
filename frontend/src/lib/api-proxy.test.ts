// @vitest-environment node
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createServer } from "node:http";
import type { AddressInfo } from "node:net";
import { gzipSync } from "node:zlib";
import {
  createUpstreamUrl,
  filterProxyHeaders,
  proxyApiRequest,
} from "./api-proxy";
import { RedisSessionStore } from "./auth/session-store";
import { MemoryRedis } from "./auth/redis-test-double.mjs";
import { authEnv } from "../test/auth-env";
import type { AuthSession } from "./auth/types";
import { OidcTerminalRefreshError, type OidcClient } from "./auth/oidc";

vi.mock("server-only", () => ({}));
const runtime = vi.hoisted(() => ({ getAuthServices: vi.fn() }));
vi.mock("./auth/runtime", () => runtime);
const env = {
  ...process.env,
  ...authEnv,
  API_BASE_URL: "http://private-api:8080/gateway",
};
let sessions: RedisSessionStore;
let id: string;
let refresh: ReturnType<typeof vi.fn>;
const fixture = (fresh = true): AuthSession => ({
  version: 1,
  realm: "expense-tracker",
  issuer: authEnv.OIDC_ISSUER,
  subject: "user-a",
  accessToken: "server-private-access",
  refreshToken: "server-private-refresh",
  idToken: "server-private-id",
  accessTokenExpiresAt: Date.now() + (fresh ? 900_000 : 30_000),
  createdAt: Date.now(),
  lastSeenAt: Date.now(),
  absoluteExpiresAt: Date.now() + 30 * 86_400_000,
});
const request = (path = "/api/status", init: RequestInit = {}) =>
  new Request(`${authEnv.APP_ORIGIN}${path}`, {
    ...init,
    headers: {
      cookie: `et_session=${id}`,
      origin: authEnv.APP_ORIGIN,
      ...Object.fromEntries(new Headers(init.headers)),
    },
  });
beforeEach(async () => {
  runtime.getAuthServices.mockClear();
  sessions = new RedisSessionStore(new MemoryRedis(Date.now), {
    realm: "expense-tracker",
    encryptionKey: authEnv.SESSION_ENCRYPTION_KEY,
  });
  id = await sessions.create(fixture());
  refresh = vi.fn(async (session: AuthSession) => ({
    ...session,
    accessToken: "refreshed-private-access",
    accessTokenExpiresAt: Date.now() + 900_000,
  }));
  runtime.getAuthServices.mockReturnValue({
    sessions,
    oidc: { refresh } as unknown as OidcClient,
  });
});
afterEach(() => {
  vi.restoreAllMocks();
  vi.useRealTimers();
});

describe("private API path boundary", () => {
  it("preserves the configured base, escaped ordinary segments and query without authority override", () => {
    expect(
      createUpstreamUrl(
        new URL("https://api.example/gateway"),
        "https://web.example/api/transactions/a%20b?period=month&tag=x%2Fy&target=https://evil.test",
      ).href,
    ).toBe(
      "https://api.example/gateway/api/transactions/a%20b?period=month&tag=x%2Fy&target=https://evil.test",
    );
  });
  it.each([
    "/other",
    "/api/../auth",
    "/api/%2e%2e/status",
    "/api/%252e%252e/status",
    "/api/a%2fb",
    "/api/a%252fb",
    "/api/a%5cb",
    "/api/a\\b",
    "/api//evil.test",
    "/api/%zz",
    "/api/%00",
    "/api/%250a",
  ])("rejects ambiguous path %s", (path) => {
    expect(() =>
      createUpstreamUrl(
        new URL("https://api.example/gateway"),
        `https://web.example${path}`,
      ),
    ).toThrow();
  });
});
describe("outbound request allowlist", () => {
  it("strips credentials, forwarding, identity, arbitrary and connection-nominated headers", () => {
    const headers = filterProxyHeaders(
      new Headers({
        host: "evil.test",
        authorization: "inbound-token",
        cookie: "et_session=secret",
        forwarded: "for=evil",
        "x-forwarded-host": "evil.test",
        "x-forwarded-for": "evil",
        "x-user-id": "user-b",
        "x-subject": "user-b",
        "x-impersonate-user": "user-b",
        "x-access-token": "inbound-token",
        "x-arbitrary": "secret",
        connection: "accept-language",
        "accept-language": "en",
        accept: "application/json",
        "content-type": "application/json",
        "if-match": '"version-2"',
      }),
    );
    expect(Object.fromEntries(headers)).toEqual({
      accept: "application/json",
      "content-type": "application/json",
      "if-match": '"version-2"',
    });
  });
});
describe("authenticated API proxy", () => {
  it("passes only bounded public Problem Details and redacts echoed data, internal extensions and hostile fields", async () => {
    const response = await proxyApiRequest(request(), env, async () =>
      Response.json(
        {
          status: 500,
          type: "https://private-api/secret",
          title: "PrivateMerchant",
          detail: "bearer secret",
          traceId: "secret",
          errors: {
            amount: ["Amount must be positive."],
            note: ["PrivateMerchant 12.34"],
            "secret-owner": ["leak"],
          },
        },
        {
          status: 400,
          headers: { "content-type": "application/problem+json" },
        },
      ),
    );
    expect(response.status).toBe(400);
    expect(response.headers.get("content-type")).toContain(
      "application/problem+json",
    );
    expect(await response.json()).toEqual({
      type: "about:blank",
      title: "One or more validation errors occurred.",
      status: 400,
      errors: {
        amount: ["Amount must be positive."],
        note: ["Review this field."],
      },
    });
  });
  it("bounds streamed problem bodies and retains generic errors for internal server failures", async () => {
    let cancelled = false;
    const stream = new ReadableStream<Uint8Array>({
      pull(controller) {
        controller.enqueue(new TextEncoder().encode("x".repeat(8192)));
      },
      cancel() {
        cancelled = true;
      },
    });
    const response = await proxyApiRequest(
      request(),
      env,
      async () =>
        new Response(stream, {
          status: 400,
          headers: { "content-type": "application/problem+json" },
        }),
    );
    expect(cancelled).toBe(true);
    expect(await response.json()).toEqual({ error: "Invalid API request" });
    const internal = await proxyApiRequest(request(), env, async () =>
      Response.json(
        { errors: { note: ["PrivateMerchant"] } },
        {
          status: 500,
          headers: { "content-type": "application/problem+json" },
        },
      ),
    );
    expect(internal.status).toBe(503);
    expect(await internal.text()).not.toContain("PrivateMerchant");
  });
  it("returns a fixed no-store 401 without contacting upstream for a signed-out browser", async () => {
    const fetcher = vi.fn(
      async () =>
        new Response("ok", { headers: { "content-type": "text/plain" } }),
    );
    const response = await proxyApiRequest(
      request("/api/status", {
        headers: { cookie: "", authorization: "forged" },
      }),
      env,
      fetcher,
    );
    expect(response.status).toBe(401);
    expect(await response.json()).toEqual({ error: "Authentication required" });
    expect(response.headers.get("cache-control")).toBe("no-store");
    expect(fetcher).not.toHaveBeenCalled();
  });
  it("injects only the server bearer and forwards the intended mutation once", async () => {
    let upstreamUrl = "";
    let received: RequestInit | undefined;
    const fetcher = vi.fn(
      async (input: RequestInfo | URL, init?: RequestInit) => {
        upstreamUrl = String(input);
        received = init;
        return new Response('{"created":true}', {
          status: 201,
          headers: {
            "content-type": "application/json",
            "set-cookie": "private=upstream",
            "x-user-id": "user-b",
            location: "http://private-api/secret",
            "cache-control": "public",
          },
        });
      },
    );
    const response = await proxyApiRequest(
      request("/api/transactions/42?month=2026-09", {
        method: "POST",
        headers: {
          authorization: "forged",
          "x-user-id": "user-b",
          forwarded: "for=evil",
          "content-type": "application/json",
          connection: "authorization",
        },
        body: '{"amount":42}',
      }),
      env,
      fetcher,
    );
    expect(upstreamUrl).toBe(
      "http://private-api:8080/gateway/api/transactions/42?month=2026-09",
    );
    expect(received?.method).toBe("POST");
    expect(await new Response(received?.body).text()).toBe('{"amount":42}');
    expect(Object.fromEntries(new Headers(received?.headers))).toEqual({
      authorization: "Bearer server-private-access",
      "content-type": "application/json",
    });
    expect(received?.redirect).toBe("manual");
    expect(received?.cache).toBe("no-store");
    expect(fetcher).toHaveBeenCalledOnce();
    expect(response.status).toBe(201);
    expect(await response.json()).toEqual({ created: true });
    expect(response.headers.get("set-cookie")).toContain(`et_session=${id}`);
    expect(response.headers.get("set-cookie")).not.toContain("upstream");
    expect(response.headers.get("x-user-id")).toBeNull();
    expect(response.headers.get("location")).toBeNull();
    expect(response.headers.get("cache-control")).toBe("no-store");
  });
  it.each(["POST", "PUT", "PATCH", "DELETE"])(
    "rejects cross-origin %s before session or upstream work",
    async (method) => {
      const fetcher = vi.fn(
        async () =>
          new Response("ok", { headers: { "content-type": "text/plain" } }),
      );
      const response = await proxyApiRequest(
        request("/api/status", {
          method,
          headers: { origin: "https://evil.test" },
        }),
        env,
        fetcher,
      );
      expect(response.status).toBe(403);
      expect(fetcher).not.toHaveBeenCalled();
      expect(runtime.getAuthServices).not.toHaveBeenCalled();
    },
  );
  it.each(["POST", "PUT", "PATCH", "DELETE"])(
    "accepts same-origin %s with the Task 6 public/listener contract",
    async (method) => {
      const wildcard = new Request("http://0.0.0.0:3000/api/status", {
        method,
        headers: {
          host: "localhost:3000",
          origin: authEnv.APP_ORIGIN,
          cookie: `et_session=${id}`,
        },
      });
      const response = await proxyApiRequest(
        wildcard,
        { ...env, HOSTNAME: "0.0.0.0", PORT: "3000" },
        async () => new Response(null, { status: 204 }),
      );
      expect(response.status).toBe(204);
      expect(response.headers.get("set-cookie")).toContain(`et_session=${id}`);
    },
  );
  it.each<Record<string, string>>([
    { host: "evil.test" },
    { origin: "" },
    { "sec-fetch-site": "same-site" },
  ])("rejects forged mutation metadata %j", async (headers) => {
    const response = await proxyApiRequest(
      request("/api/status", { method: "POST", headers }),
      env,
      vi.fn(),
    );
    expect(response.status).toBe(403);
  });
  it("refreshes through the real session resolver and renews the opaque cookie on a stream", async () => {
    await sessions.update(id, 1, fixture(false));
    let authorization: string | null = null;
    const response = await proxyApiRequest(
      request(),
      env,
      async (_input, init) => {
        authorization = new Headers(init?.headers).get("authorization");
        return new Response("streamed", {
          headers: { "content-type": "text/plain" },
        });
      },
    );
    expect(authorization).toBe("Bearer refreshed-private-access");
    expect((await sessions.read(id))?.version).toBe(3);
    expect(await response.text()).toBe("streamed");
    expect(response.headers.get("set-cookie")).toContain(`et_session=${id}`);
    expect(response.headers.get("set-cookie")).not.toMatch(/private|user-a/);
  });
  it("returns 401 and clears the cookie after terminal refresh failure", async () => {
    await sessions.update(id, 1, fixture(false));
    refresh.mockRejectedValueOnce(new OidcTerminalRefreshError());
    const fetcher = vi.fn(
      async () =>
        new Response("ok", { headers: { "content-type": "text/plain" } }),
    );
    const response = await proxyApiRequest(request(), env, fetcher);
    expect(response.status).toBe(401);
    expect(response.headers.get("set-cookie")).toContain("Max-Age=0");
    expect(await sessions.read(id)).toBeNull();
    expect(await response.json()).toEqual({ error: "Authentication required" });
    expect(fetcher).not.toHaveBeenCalled();
  });
  it("returns safe retryable 503 and retains the cookie on a transient session read outage", async () => {
    vi.spyOn(sessions, "read").mockRejectedValueOnce(
      new Error("redis-password-private"),
    );
    const response = await proxyApiRequest(request(), env, vi.fn());
    expect(response.status).toBe(503);
    expect(response.headers.get("set-cookie")).toBeNull();
    expect(response.headers.get("retry-after")).toBe("5");
    expect(await response.json()).toEqual({
      error: "Authentication unavailable; retry",
    });
    expect(await sessions.read(id)).not.toBeNull();
  });
  it.each([400, 401, 403, 404, 409, 422, 429, 500, 503, 302, 307])(
    "discards private upstream %s bodies/headers and still renews the cookie",
    async (status) => {
      const cancel = vi.fn();
      const response = await proxyApiRequest(
        request(),
        env,
        async () =>
          new Response(new ReadableStream({ cancel }), {
            status,
            headers: {
              "set-cookie": "private=token",
              location: "http://private-api/internal",
              "www-authenticate": "private-token",
              "retry-after": "private-token",
            },
          }),
      );
      expect(response.status).toBe(
        status >= 500 ? 503 : status >= 300 && status < 400 ? 502 : status,
      );
      expect(await response.text()).not.toMatch(
        /private|token|upstream|internal/i,
      );
      expect(cancel).toHaveBeenCalledOnce();
      expect(response.headers.get("set-cookie")).toContain(`et_session=${id}`);
      expect(response.headers.get("location")).toBeNull();
      expect(response.headers.get("www-authenticate")).toBeNull();
    },
  );
  it("never waits on an unsafe body's cancellation promise", async () => {
    let signal: AbortSignal | null | undefined;
    const response = await proxyApiRequest(
      request(),
      env,
      async (_input, init) => {
        signal = init?.signal;
        return new Response(
          new ReadableStream({ cancel: () => new Promise(() => {}) }),
          { status: 503 },
        );
      },
    );
    expect(response.status).toBe(503);
    expect(signal?.aborted).toBe(true);
  });
  it("sanitizes thrown upstream errors and applies the current cookie", async () => {
    const response = await proxyApiRequest(request(), env, async () => {
      throw new Error("private-token-private-host");
    });
    expect(response.status).toBe(502);
    expect(await response.json()).toEqual({ error: "API unavailable; retry" });
    expect(response.headers.get("set-cookie")).toContain(`et_session=${id}`);
  });
  it("bounds stalled upstream headers and does not retry a mutation", async () => {
    vi.useFakeTimers();
    const fetcher = vi.fn(() => new Promise<Response>(() => {}));
    const pending = proxyApiRequest(
      request("/api/status", { method: "POST" }),
      env,
      fetcher,
    );
    await vi.advanceTimersByTimeAsync(5_001);
    const response = await pending;
    expect(response.status).toBe(503);
    expect(response.headers.get("set-cookie")).toContain(`et_session=${id}`);
    expect(fetcher).toHaveBeenCalledOnce();
  });
  it("bounds streamed bodies and replaces private stream failures", async () => {
    vi.useFakeTimers();
    const cancel = vi.fn();
    const response = await proxyApiRequest(
      request(),
      env,
      async () =>
        new Response(new ReadableStream({ cancel }), {
          headers: { "content-type": "text/plain" },
        }),
    );
    const body = response.text().catch((failure: Error) => failure.message);
    await vi.advanceTimersByTimeAsync(5_001);
    expect(await body).toBe("API response unavailable");
    expect(cancel).toHaveBeenCalledOnce();
  });
  it("combines caller cancellation with the upstream deadline", async () => {
    const controller = new AbortController();
    let signal: AbortSignal | undefined;
    const response = await proxyApiRequest(
      request("/api/status", { signal: controller.signal }),
      env,
      async (_input, init) => {
        signal = init?.signal ?? undefined;
        controller.abort(new Error("private-cancel-cause"));
        return new Promise<Response>(() => {});
      },
    );
    expect(signal?.aborted).toBe(true);
    expect(response.status).toBe(503);
    expect(await response.text()).not.toContain("private");
  });
  it("rejects an executable upstream content type", async () => {
    const response = await proxyApiRequest(
      request(),
      env,
      async () =>
        new Response("<script>private()</script>", {
          headers: { "content-type": "text/html" },
        }),
    );
    expect(response.status).toBe(502);
    expect(await response.text()).not.toContain("script");
  });
  it("streams ZIP only from the authenticated owner export endpoint", async () => {
    const response = await proxyApiRequest(
      request("/api/export"),
      env,
      async () =>
        new Response("zip", {
          headers: {
            "content-type": "application/zip",
            "content-disposition": "attachment; filename=owner.zip",
          },
        }),
    );
    expect(response.status).toBe(200);
    expect(response.headers.get("content-type")).toBe("application/zip");
    expect(response.headers.get("content-disposition")).toContain("owner.zip");
  });
  it("assigns a non-executable JSON type when the upstream omits content type", async () => {
    const response = await proxyApiRequest(
      request(),
      env,
      async () => new Response(new TextEncoder().encode("{}")),
    );
    expect(response.headers.get("content-type")).toBe("application/json");
    expect(response.headers.get("x-content-type-options")).toBe("nosniff");
    expect(await response.text()).toBe("{}");
  });
  it.each([200, 401, 503])(
    "returns no body for HEAD status %s and applies the cookie",
    async (status) => {
      const response = await proxyApiRequest(
        request("/api/status", { method: "HEAD" }),
        env,
        async () =>
          new Response("private-error", {
            status,
            headers: { "content-type": "application/json" },
          }),
      );
      expect(await response.text()).toBe("");
      expect(response.headers.get("set-cookie")).toContain(`et_session=${id}`);
    },
  );
  it("preserves decompressed bytes without stale representation headers", async () => {
    const original = Buffer.from("decompressed API response");
    const compressed = gzipSync(original);
    const upstream = createServer((_request, response) => {
      response.writeHead(200, {
        "content-type": "text/plain",
        "content-encoding": "gzip",
        "content-length": String(compressed.length),
        digest: "md5=stale",
      });
      response.end(compressed);
    });
    await new Promise<void>((resolve) =>
      upstream.listen(0, "127.0.0.1", resolve),
    );
    try {
      const response = await proxyApiRequest(request(), {
        ...env,
        API_BASE_URL: `http://127.0.0.1:${(upstream.address() as AddressInfo).port}`,
      });
      expect(await response.text()).toBe(original.toString());
      expect(response.headers.get("content-encoding")).toBeNull();
      expect(response.headers.get("content-length")).toBeNull();
      expect(response.headers.get("digest")).toBeNull();
    } finally {
      await new Promise<void>((resolve) => upstream.close(() => resolve()));
    }
  });
  it("fails configuration closed without exposing runtime settings", async () => {
    const response = await proxyApiRequest(
      request(),
      { ...env, API_BASE_URL: undefined },
      vi.fn(),
    );
    expect(response.status).toBe(503);
    expect(await response.json()).toEqual({ error: "API unavailable; retry" });
  });
});

describe("bounded import transport", () => {
  it("rejects a chunked oversized upload before forwarding", async () => {
    let canceled = false;
    const body = new ReadableStream<Uint8Array>({
      pull(controller) {
        controller.enqueue(new Uint8Array(1024 * 1024));
      },
      cancel() {
        canceled = true;
      },
    });
    const upload = request("/api/imports/uploads", {
      method: "POST",
      headers: { "content-type": "application/json" },
      body,
      duplex: "half",
    } as RequestInit);
    const upstream = vi.fn(async () => Response.json({}));
    const response = await proxyApiRequest(upload, env, upstream);
    expect(response.status).toBe(413);
    expect(upstream).not.toHaveBeenCalled();
    expect(canceled).toBe(true);
  });
  it("keeps safe expired and oversized import statuses", async () => {
    for (const status of [410, 413]) {
      const response = await proxyApiRequest(
        request("/api/imports/drafts/example"),
        env,
        vi.fn(async () => new Response("private row content", { status })),
      );
      expect(response.status).toBe(status);
      expect(await response.text()).not.toContain("private row content");
    }
  });
});

describe("import request deadlines", () => {
  it("allows only upload to remain pending after five seconds and never retries", async () => {
    vi.useFakeTimers();
    for (const [path, duration] of [
      ["/api/imports/uploads", 20_000],
      ["/api/imports/drafts/id/preview", 5_000],
    ] as const) {
      const upstream = vi.fn(() => new Promise<Response>(() => undefined));
      let done = false;
      const pending = proxyApiRequest(
        request(path, {
          method: "POST",
          headers: { "content-type": "application/json" },
          body: "{}",
        }),
        env,
        upstream,
      ).then((response) => {
        done = true;
        return response;
      });
      await vi.advanceTimersByTimeAsync(5_001);
      expect(done).toBe(duration === 5_000);
      await vi.advanceTimersByTimeAsync(15_000);
      expect((await pending).status).toBe(503);
      expect(upstream).toHaveBeenCalledTimes(1);
    }
  });
});

it("rejects oversized advertised upload bodies without waiting for input", async () => {
  const upstream = vi.fn(async () => Response.json({}));
  const response = await proxyApiRequest(
    request("/api/imports/uploads", {
      method: "POST",
      headers: {
        "content-type": "application/json",
        "content-length": String(3 * 1024 * 1024 + 1),
      },
      body: "{}",
    }),
    env,
    upstream,
  );
  expect(response.status).toBe(413);
  expect(upstream).not.toHaveBeenCalled();
});

describe("import route aliases", () => {
  it.each([
    "/api/IMPORTS/UPLOADS",
    "/api/imports/uploads/",
    "/api/IMPORTS/UPLOADS/",
  ])("bounds chunked upload alias %s before forwarding", async (path) => {
    let canceled = false;
    const body = new ReadableStream<Uint8Array>({
      pull(controller) {
        controller.enqueue(new Uint8Array(1024 * 1024));
      },
      cancel() {
        canceled = true;
      },
    });
    const upstream = vi.fn(async () => Response.json({}));
    const response = await proxyApiRequest(
      request(path, {
        method: "POST",
        headers: { "content-type": "application/json" },
        body,
        duplex: "half",
      } as RequestInit),
      env,
      upstream,
    );
    expect(response.status).toBe(413);
    expect(upstream).not.toHaveBeenCalled();
    expect(canceled).toBe(true);
  });
  it.each(["/api/IMPORTS/DRAFTS/id/ROWS", "/api/imports/drafts/id/rows/"])(
    "bounds correction alias %s before forwarding",
    async (path) => {
      const upstream = vi.fn(async () => Response.json({}));
      const response = await proxyApiRequest(
        request(path, {
          method: "PATCH",
          headers: { "content-type": "application/json" },
          body: "x".repeat(256 * 1024 + 1),
        }),
        env,
        upstream,
      );
      expect(response.status).toBe(413);
      expect(upstream).not.toHaveBeenCalled();
    },
  );
  it.each([
    "/api/IMPORTS/UPLOADS",
    "/api/imports/uploads/",
    "/api/IMPORTS/UPLOADS/",
  ])("gives upload alias %s only the twenty-second deadline", async (path) => {
    vi.useFakeTimers();
    const upstream = vi.fn(() => new Promise<Response>(() => undefined));
    let done = false;
    const pending = proxyApiRequest(
      request(path, {
        method: "POST",
        headers: { "content-type": "application/json" },
        body: "{}",
      }),
      env,
      upstream,
    ).then((response) => {
      done = true;
      return response;
    });
    await vi.advanceTimersByTimeAsync(5_001);
    expect(done).toBe(false);
    await vi.advanceTimersByTimeAsync(15_000);
    expect((await pending).status).toBe(503);
    expect(upstream).toHaveBeenCalledTimes(1);
  });
});
