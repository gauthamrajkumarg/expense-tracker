// @vitest-environment node
import { describe, expect, it, vi } from "vitest";
import { resolveCurrentSession } from "./current-session";
import { RedisSessionStore } from "./session-store";
import { MemoryRedis } from "./redis-test-double.mjs";
import { authEnv } from "../../test/auth-env";
import type { AuthSession } from "./types";
import { OidcTerminalRefreshError, type OidcClient } from "./oidc";
vi.mock("server-only", () => ({}));

function barrier() {
  let release!: () => void;
  const promise = new Promise<void>((resolve) => {
    release = resolve;
  });
  return { promise, release };
}
async function setup() {
  const redis = new MemoryRedis(Date.now);
  const options = {
    realm: "expense-tracker",
    encryptionKey: authEnv.SESSION_ENCRYPTION_KEY,
  };
  const a = new RedisSessionStore(redis, options);
  const b = new RedisSessionStore(redis, options);
  const now = Date.now();
  const session: AuthSession = {
    version: 1,
    realm: options.realm,
    issuer: authEnv.OIDC_ISSUER,
    subject: "user-a",
    accessToken: "old-private-access",
    refreshToken: "old-private-refresh",
    idToken: "private-id",
    accessTokenExpiresAt: now + 30_000,
    createdAt: now,
    lastSeenAt: now,
    absoluteExpiresAt: now + 30 * 86_400_000,
  };
  const id = await a.create(session);
  const request = () =>
    new Request(`${authEnv.APP_ORIGIN}/api/status`, {
      headers: { cookie: `et_session=${id}` },
    });
  const replacement = (current: AuthSession) => ({
    ...current,
    accessToken: "winning-private-access",
    refreshToken: "winning-private-refresh",
    accessTokenExpiresAt: Date.now() + 900_000,
  });
  return { redis, a, b, id, request, replacement, session };
}
describe("cross-instance refresh ownership and conditional cleanup", () => {
  it("never lets a competing refresh failure delete a pending successful owner", async () => {
    const { a, b, id, request, replacement } = await setup();
    const reached = barrier();
    const held = barrier();
    const inspected = barrier();
    const firstRefresh = vi.fn(async (session: AuthSession) => {
      reached.release();
      await held.promise;
      return replacement(session);
    });
    const losingRefresh = vi.fn(async () => {
      throw new OidcTerminalRefreshError();
    });
    const originalRead = b.read.bind(b);
    vi.spyOn(b, "read").mockImplementation(async (key) => {
      const result = await originalRead(key);
      inspected.release();
      return result;
    });
    const first = resolveCurrentSession(request(), authEnv, {
      sessions: a,
      oidc: { refresh: firstRefresh } as unknown as OidcClient,
    });
    await reached.promise;
    const second = resolveCurrentSession(request(), authEnv, {
      sessions: b,
      oidc: { refresh: losingRefresh } as unknown as OidcClient,
    });
    try {
      await inspected.promise;
      await new Promise((resolve) => setTimeout(resolve, 25));
      expect(await a.read(id)).not.toBeNull();
    } finally {
      held.release();
    }
    const results = await Promise.all([first, second]);
    expect(results.map((result) => result.session?.accessToken)).toEqual([
      "winning-private-access",
      "winning-private-access",
    ]);
    expect(firstRefresh).toHaveBeenCalledTimes(1);
    expect(losingRefresh).not.toHaveBeenCalled();
    expect((await a.read(id))?.version).toBe(2);
  });
  it("re-reads a fresh winner committed between failure inspection and atomic cleanup", async () => {
    const { redis, a, b, id, request, replacement, session } = await setup();
    const originalEval = redis.eval.bind(redis);
    let committed = false;
    vi.spyOn(redis, "eval").mockImplementation(
      async (
        script: string,
        options: { keys: string[]; arguments: string[] },
      ) => {
        if (
          !committed &&
          script.includes("'SREM'") &&
          !script.includes("'SET'")
        ) {
          committed = true;
          redis.beforeEval = async () => {
            await a.update(id, 1, replacement(session));
          };
        }
        return originalEval(script, options);
      },
    );
    const result = await resolveCurrentSession(request(), authEnv, {
      sessions: b,
      oidc: {
        refresh: async () => {
          throw new OidcTerminalRefreshError();
        },
      } as unknown as OidcClient,
    });
    expect(committed).toBe(true);
    expect(result.session?.accessToken).toBe("winning-private-access");
    expect((await a.read(id))?.accessToken).toBe("winning-private-access");
  });
  it("fences an expired owner from deleting or updating a replacement owner's record", async () => {
    let now = Date.now();
    const redis = new MemoryRedis(() => now);
    const options = {
      realm: "expense-tracker",
      encryptionKey: authEnv.SESSION_ENCRYPTION_KEY,
      now: () => now,
    };
    const a = new RedisSessionStore(redis, options);
    const b = new RedisSessionStore(redis, options);
    const { session, replacement } = await setup();
    const id = await a.create(session);
    const first = (await a.acquireRefresh(id, 1))!;
    expect(first).toMatch(/^[A-Za-z0-9_-]{43}$/);
    expect(await b.acquireRefresh(id, 1)).toBeNull();
    now += 30_001;
    const next = (await b.acquireRefresh(id, 1))!;
    expect(next).not.toBe(first);
    await expect(a.update(id, 1, replacement(session), first)).rejects.toThrow(
      "Session changed or expired",
    );
    expect(await a.deleteIfVersion(id, 1, first)).toBe(false);
    await a.releaseRefresh(id, first);
    expect(redis.values.get(`auth:expense-tracker:session:${id}:refresh`)).toBe(
      next,
    );
    expect(await a.read(id)).not.toBeNull();
    expect((await b.update(id, 1, replacement(session), next)).version).toBe(2);
    expect(await a.deleteIfVersion(id, 1, next)).toBe(false);
    await b.releaseRefresh(id, next);
    expect(redis.values.has(`auth:expense-tracker:session:${id}:refresh`)).toBe(
      false,
    );
  });
  it.each(["delete", "deleteAll"])(
    "cannot claim or recreate a record after explicit %s during an owned refresh",
    async (kind) => {
      const { a, b, id, session, replacement } = await setup();
      const owner = (await a.acquireRefresh(id, 1))!;
      if (kind === "delete") await b.delete(id);
      else await b.deleteAllForUser("expense-tracker", "user-a");
      expect(await b.acquireRefresh(id, 1)).toBeNull();
      await expect(
        a.update(id, 1, replacement(session), owner),
      ).rejects.toThrow("Session changed or expired");
      expect(await a.deleteIfVersion(id, 1, owner)).toBe(false);
      expect(await a.read(id)).toBeNull();
      await a.releaseRefresh(id, owner);
    },
  );
});
