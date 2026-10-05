// @vitest-environment node
import { describe, expect, it, vi } from "vitest";
import {
  resolveCurrentSession,
  applyCurrentSessionCookie,
} from "./current-session";
import { RedisSessionStore } from "./session-store";
import { MemoryRedis } from "./redis-test-double.mjs";
import { authEnv } from "../../test/auth-env";
import type { AuthSession } from "./types";
import {
  OidcTerminalRefreshError,
  OidcUnavailableError,
  type OidcClient,
} from "./oidc";
vi.mock("server-only", () => ({}));
const fixture = (): AuthSession => ({
  version: 1,
  realm: "expense-tracker",
  issuer: authEnv.OIDC_ISSUER,
  subject: "user-a",
  accessToken: "private-access",
  refreshToken: "private-refresh",
  idToken: "private-id",
  accessTokenExpiresAt: Date.now() + 30_000,
  createdAt: Date.now(),
  lastSeenAt: Date.now(),
  absoluteExpiresAt: Date.now() + 30 * 86_400_000,
});

describe("current server session refresh", () => {
  const setup = async () => {
    const sessions = new RedisSessionStore(new MemoryRedis(Date.now), {
      realm: "expense-tracker",
      encryptionKey: authEnv.SESSION_ENCRYPTION_KEY,
    });
    const id = await sessions.create(fixture());
    const request = new Request(`${authEnv.APP_ORIGIN}/api/status`, {
      headers: { cookie: `et_session=${id}` },
    });
    const refresh = vi.fn(async (session: AuthSession) => ({
      ...session,
      accessToken: "fresh-private-access",
      refreshToken: "fresh-private-refresh",
      accessTokenExpiresAt: Date.now() + 900_000,
    }));
    const oidc = { refresh } as unknown as OidcClient;
    return { sessions, id, request, refresh, oidc };
  };
  it("refreshes before expiry with CAS and renews only an opaque cookie", async () => {
    const { sessions, id, request, oidc } = await setup();
    const result = await resolveCurrentSession(request, authEnv, {
      sessions,
      oidc,
    });
    expect(result.session?.accessToken).toBe("fresh-private-access");
    expect((await sessions.read(id))?.version).toBe(2);
    const response = applyCurrentSessionCookie(
      new Response(null),
      request,
      authEnv,
    );
    expect(response.headers.get("set-cookie")).toContain(`et_session=${id}`);
    expect(response.headers.get("set-cookie")).not.toContain("private");
  });
  it("uses an unexpired session without contacting the provider", async () => {
    const { sessions, id, request, oidc, refresh } = await setup();
    await sessions.update(id, 1, {
      ...fixture(),
      accessTokenExpiresAt: Date.now() + 900_000,
    });
    expect(
      (await resolveCurrentSession(request, authEnv, { sessions, oidc }))
        .session?.accessToken,
    ).toBe("private-access");
    expect(refresh).not.toHaveBeenCalled();
  });
  it("clears the Redis record and response cookie on terminal refresh failure", async () => {
    const { sessions, id, request, oidc, refresh } = await setup();
    refresh.mockRejectedValueOnce(new OidcTerminalRefreshError());
    expect(
      (await resolveCurrentSession(request, authEnv, { sessions, oidc }))
        .session,
    ).toBeNull();
    expect(await sessions.read(id)).toBeNull();
    expect(
      applyCurrentSessionCookie(
        new Response(null),
        request,
        authEnv,
      ).headers.get("set-cookie"),
    ).toContain("Max-Age=0");
  });
  it("preserves the session and cookie when the identity provider is unavailable", async () => {
    const { sessions, id, request, oidc, refresh } = await setup();
    refresh.mockRejectedValueOnce(new OidcUnavailableError());

    await expect(
      resolveCurrentSession(request, authEnv, { sessions, oidc }),
    ).rejects.toBeInstanceOf(OidcUnavailableError);

    expect(await sessions.read(id)).not.toBeNull();
    expect(
      applyCurrentSessionCookie(
        new Response(null),
        request,
        authEnv,
      ).headers.get("set-cookie"),
    ).toBeNull();
  });
  it("preserves the session when a refresh failure is not confirmed terminal", async () => {
    const { sessions, id, request, oidc, refresh } = await setup();
    refresh.mockRejectedValueOnce(new Error("private-provider-detail"));

    await expect(
      resolveCurrentSession(request, authEnv, { sessions, oidc }),
    ).rejects.toThrow("private-provider-detail");

    expect(await sessions.read(id)).not.toBeNull();
    expect(
      applyCurrentSessionCookie(
        new Response(null),
        request,
        authEnv,
      ).headers.get("set-cookie"),
    ).toBeNull();
  });
  it("preserves the session and cookie when refreshed tokens cannot be stored", async () => {
    const { sessions, id, request, oidc } = await setup();
    vi.spyOn(sessions, "update").mockRejectedValueOnce(
      new Error("private-redis-detail"),
    );

    await expect(
      resolveCurrentSession(request, authEnv, { sessions, oidc }),
    ).rejects.toThrow("private-redis-detail");

    expect(await sessions.read(id)).not.toBeNull();
    expect(
      applyCurrentSessionCookie(
        new Response(null),
        request,
        authEnv,
      ).headers.get("set-cookie"),
    ).toBeNull();
  });
  it("shares concurrent refresh within this process", async () => {
    const { sessions, id, request, oidc, refresh } = await setup();
    const other = new Request(request.url, { headers: request.headers });
    const results = await Promise.all([
      resolveCurrentSession(request, authEnv, { sessions, oidc }),
      resolveCurrentSession(other, authEnv, { sessions, oidc }),
    ]);
    expect(results.map((result) => result.session?.accessToken)).toEqual([
      "fresh-private-access",
      "fresh-private-access",
    ]);
    expect(refresh).toHaveBeenCalledTimes(1);
    expect((await sessions.read(id))?.version).toBe(2);
  });
  it("preserves the browser cookie when terminal cleanup cannot be confirmed", async () => {
    const { sessions, id, request, oidc, refresh } = await setup();
    refresh.mockRejectedValueOnce(new OidcTerminalRefreshError());
    vi.spyOn(sessions, "deleteIfVersion").mockRejectedValueOnce(
      new Error("private-redis-detail"),
    );

    await expect(
      resolveCurrentSession(request, authEnv, { sessions, oidc }),
    ).rejects.toThrow("private-redis-detail");

    expect(await sessions.read(id)).not.toBeNull();
    expect(
      applyCurrentSessionCookie(
        new Response(null),
        request,
        authEnv,
      ).headers.get("set-cookie"),
    ).toBeNull();
  });
  it.each(["success", "failure"])(
    "uses only a fresh winning CAS record after refresh %s",
    async (outcome) => {
      const { sessions, id, request, oidc, refresh } = await setup();
      refresh.mockImplementationOnce(async (session) => {
        await sessions.update(id, 1, {
          ...session,
          accessToken: "winning-private-access",
          accessTokenExpiresAt: Date.now() + 900_000,
        });
        if (outcome === "failure") throw new Error("invalid_grant");
        return {
          ...session,
          accessToken: "losing-private-access",
          accessTokenExpiresAt: Date.now() + 900_000,
        };
      });
      expect(
        (await resolveCurrentSession(request, authEnv, { sessions, oidc }))
          .session?.accessToken,
      ).toBe("winning-private-access");
      expect((await sessions.read(id))?.accessToken).toBe(
        "winning-private-access",
      );
    },
  );
  it.each(["delete", "deleteAll"])(
    "never recreates a session removed during refresh by %s",
    async (kind) => {
      const { sessions, id, request, oidc, refresh } = await setup();
      refresh.mockImplementationOnce(async (session) => {
        if (kind === "delete") await sessions.delete(id);
        else await sessions.deleteAllForUser("expense-tracker", "user-a");
        return {
          ...session,
          accessToken: "stale-private-access",
          accessTokenExpiresAt: Date.now() + 900_000,
        };
      });
      expect(
        (await resolveCurrentSession(request, authEnv, { sessions, oidc }))
          .session,
      ).toBeNull();
      expect(await sessions.read(id)).toBeNull();
    },
  );
});
