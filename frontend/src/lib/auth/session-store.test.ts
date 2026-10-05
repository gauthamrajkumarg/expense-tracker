import { beforeEach, describe, expect, it, vi } from "vitest";
import { MemoryRedis } from "./redis-test-double.mjs";
import { RedisSessionStore, SessionConflictError } from "./session-store";
import { decryptSession, encryptSession } from "./session-crypto";
import type { AuthSession } from "./types";

vi.mock("server-only", () => ({}));
const key = "ab".repeat(32);
const day = 86_400_000;
const start = 1_800_000_000_000;
const fixture = (): AuthSession => ({
  version: 1,
  realm: "expense-tracker",
  issuer: "https://identity.test/realms/expense-tracker",
  subject: "user-a",
  accessToken: "private-access-token",
  refreshToken: "private-refresh-token",
  idToken: "private-id-token",
  accessTokenExpiresAt: start + 900_000,
  createdAt: start,
  lastSeenAt: start,
  absoluteExpiresAt: start + 30 * day,
});

describe("encrypted Redis sessions", () => {
  let now: number;
  let redis: MemoryRedis;
  let store: RedisSessionStore;
  beforeEach(() => {
    now = start;
    redis = new MemoryRedis(() => now);
    store = new RedisSessionStore(redis, {
      realm: "expense-tracker",
      encryptionKey: key,
      now: () => now,
    });
  });
  it("encrypts every token using a randomized authenticated versioned payload", () => {
    const session = fixture();
    const encrypted = encryptSession(session, key, "record-a");
    expect(encrypted).toMatch(/^v1\./);
    expect(encrypted).not.toContain("private-");
    expect(encryptSession(session, key, "record-a")).not.toBe(encrypted);
    expect(decryptSession(encrypted, key, "record-a")).toEqual(session);
    expect(decryptSession(encrypted, "cd".repeat(32), "record-a")).toBeNull();
    expect(decryptSession(encrypted, key, "record-b")).toBeNull();
    expect(
      decryptSession(encrypted.replace("v1.", "v2."), key, "record-a"),
    ).toBeNull();
    const parts = encrypted.split(".");
    parts[3] = (parts[3][0] === "A" ? "B" : "A") + parts[3].slice(1);
    expect(decryptSession(parts.join("."), key, "record-a")).toBeNull();
  });
  it.each([
    "",
    "ab".repeat(31),
    "ab".repeat(33),
    "zz".repeat(32),
    Buffer.alloc(32).toString("base64"),
  ])("rejects a non-hex or incorrectly sized encryption key", (invalid) => {
    expect(() => encryptSession(fixture(), invalid, "record")).toThrow(
      /SESSION_ENCRYPTION_KEY/,
    );
  });
  it("creates opaque unique IDs and exact shared Redis indexes without token plaintext", async () => {
    const ids = await Promise.all([
      store.create(fixture()),
      store.create(fixture()),
    ]);
    expect(new Set(ids).size).toBe(2);
    for (const id of ids) {
      expect(id).toMatch(/^[A-Za-z0-9_-]{43}$/);
      const raw = await redis.get(`auth:expense-tracker:session:${id}`);
      expect(raw).not.toMatch(/private-|user-a|identity\.test/);
      expect(await store.read(id)).toEqual(fixture());
    }
    expect(
      redis
        .command("SMEMBERS", "auth:expense-tracker:user:user-a:sessions")
        .sort(),
    ).toEqual(ids.sort());
  });
  it("expires at exactly seven days of inactivity", async () => {
    const id = await store.create(fixture());
    now += 7 * day;
    expect(await store.read(id)).toBeNull();
  });
  it("renews inactivity on reads while preserving the absolute 30-day ceiling", async () => {
    const id = await store.create({
      ...fixture(),
      absoluteExpiresAt: start + 365 * day,
    });
    for (const elapsed of [6, 12, 18, 24, 29]) {
      now = start + elapsed * day;
      const session = await store.read(id);
      expect(session?.lastSeenAt).toBe(now);
      expect(session?.absoluteExpiresAt).toBe(start + 30 * day);
    }
    expect(redis.command("PTTL", `auth:expense-tracker:session:${id}`)).toBe(
      day,
    );
    now = start + 30 * day;
    expect(await store.read(id)).toBeNull();
  });
  it("rotates atomically to a new identifier and keeps the original lifetime", async () => {
    const id = await store.create(fixture());
    now += day;
    const rotated = await store.rotate(id, 1, {
      ...fixture(),
      accessToken: "new-access",
      createdAt: now,
      absoluteExpiresAt: now + 30 * day,
    });
    expect(rotated).not.toBe(id);
    expect(await store.read(id)).toBeNull();
    expect(await store.read(rotated)).toMatchObject({
      version: 2,
      accessToken: "new-access",
      createdAt: start,
      absoluteExpiresAt: start + 30 * day,
    });
    expect(
      redis.command("SMEMBERS", "auth:expense-tracker:user:user-a:sessions"),
    ).toEqual([rotated]);
  });
  it("allows only one concurrent refresh to replace tokens", async () => {
    const id = await store.create(fixture());
    const results = await Promise.allSettled([
      store.update(id, 1, { ...fixture(), accessToken: "winner-a" }),
      store.update(id, 1, { ...fixture(), accessToken: "winner-b" }),
    ]);
    expect(
      results.filter((result) => result.status === "fulfilled"),
    ).toHaveLength(1);
    const loser = results.find((result) => result.status === "rejected");
    expect(loser?.status === "rejected" && loser.reason).toBeInstanceOf(
      SessionConflictError,
    );
    const winner = results.find((result) => result.status === "fulfilled");
    expect(await store.read(id)).toMatchObject({
      version: 2,
      accessToken:
        winner?.status === "fulfilled" ? winner.value.accessToken : undefined,
    });
  });

  it("rejects rotation after a newer token version has committed", async () => {
    const id = await store.create(fixture());
    await store.update(id, 1, { ...fixture(), accessToken: "fresh-access" });
    await expect(store.rotate(id, 1, fixture())).rejects.toBeInstanceOf(
      SessionConflictError,
    );
    expect(await store.read(id)).toMatchObject({
      version: 2,
      accessToken: "fresh-access",
    });
    expect(
      redis.command("SMEMBERS", "auth:expense-tracker:user:user-a:sessions"),
    ).toEqual([id]);
  });

  it("allows only one concurrent identifier rotation", async () => {
    const id = await store.create(fixture());
    const results = await Promise.allSettled([
      store.rotate(id, 1, fixture()),
      store.rotate(id, 1, fixture()),
    ]);
    expect(
      results.filter((result) => result.status === "fulfilled"),
    ).toHaveLength(1);
    const winner = results.find((result) => result.status === "fulfilled");
    const rotated = winner?.status === "fulfilled" ? winner.value : "";
    expect(await store.read(id)).toBeNull();
    expect(await store.read(rotated)).toMatchObject({ version: 2 });
    expect(
      redis.command("SMEMBERS", "auth:expense-tracker:user:user-a:sessions"),
    ).toEqual([rotated]);
  });
  it("retries a sliding read after a refresh without overwriting fresh tokens", async () => {
    const id = await store.create(fixture());
    now += day;
    redis.beforeEval = async () => {
      await store.update(id, 1, { ...fixture(), accessToken: "fresh-access" });
    };
    expect(await store.read(id)).toMatchObject({
      accessToken: "fresh-access",
      version: 2,
      lastSeenAt: now,
    });
    expect(await store.read(id)).toMatchObject({
      accessToken: "fresh-access",
      version: 2,
    });
  });
  it.each(["update", "rotate"] as const)(
    "cannot recreate a revoked session during %s",
    async (operation) => {
      const id = await store.create(fixture());
      redis.beforeEval = async () => {
        await store.deleteAllForUser("expense-tracker", "user-a");
      };
      await expect(store[operation](id, 1, fixture())).rejects.toBeInstanceOf(
        SessionConflictError,
      );
      expect(await store.read(id)).toBeNull();
      expect(redis.values.size).toBe(0);
    },
  );
  it("cannot recreate a revoked session during a sliding read", async () => {
    const id = await store.create(fixture());
    now += day;
    redis.beforeEval = async () => {
      await store.delete(id);
    };
    expect(await store.read(id)).toBeNull();
    expect(redis.values.size).toBe(0);
  });
  it("deletes all user sessions including rotated IDs while isolating other users", async () => {
    const first = await store.create(fixture());
    const second = await store.create(fixture());
    const rotated = await store.rotate(second, 1, fixture());
    const other = await store.create({ ...fixture(), subject: "user-b" });
    await store.deleteAllForUser("expense-tracker", "user-a");
    await store.deleteAllForUser("expense-tracker", "user-a");
    expect(await store.read(first)).toBeNull();
    expect(await store.read(rotated)).toBeNull();
    expect(await store.read(other)).toMatchObject({ subject: "user-b" });
    expect(redis.values.has("auth:expense-tracker:user:user-a:sessions")).toBe(
      false,
    );
    await store.delete(other);
    await store.delete(other);
    expect(redis.values.size).toBe(0);
  });
  it("retains the user index until its longest lived session has expired", async () => {
    await store.create(fixture());
    now += day;
    const later = await store.create(fixture());
    expect(redis.expires.get("auth:expense-tracker:user:user-a:sessions")).toBe(
      start + 31 * day,
    );
    await store.deleteAllForUser("expense-tracker", "user-a");
    expect(await store.read(later)).toBeNull();
  });
  it("rejects identity changes on refresh and out-of-realm deletion", async () => {
    const id = await store.create(fixture());
    await expect(
      store.update(id, 1, { ...fixture(), subject: "user-b" }),
    ).rejects.toThrow(/identity/i);
    await expect(
      store.create({ ...fixture(), realm: "other" }),
    ).rejects.toThrow(/identity/i);
    await expect(store.deleteAllForUser("other", "user-a")).rejects.toThrow(
      /identity/i,
    );
    expect(await store.read(id)).toMatchObject({
      subject: "user-a",
      version: 1,
    });
  });
  it("fails closed for copied, corrupted and malformed records and IDs", async () => {
    const id = await store.create(fixture());
    const second = await store.create(fixture());
    redis.values.set(
      `auth:expense-tracker:session:${second}`,
      await redis.get(`auth:expense-tracker:session:${id}`),
    );
    expect(await store.read(second)).toBeNull();
    redis.values.set(
      `auth:expense-tracker:session:${id}`,
      "broken-private-token",
    );
    expect(await store.read(id)).toBeNull();
    expect(await store.read("../../user:user-a:sessions")).toBeNull();
  });
  it("sanitizes dependency errors without retaining token-bearing inner errors", async () => {
    const unavailable = {
      get: async () => {
        throw new Error("private-token");
      },
      eval: async () => {
        throw new Error("private-password");
      },
    };
    const failing = new RedisSessionStore(unavailable, {
      realm: "expense-tracker",
      encryptionKey: key,
      now: () => now,
    });
    await expect(failing.create(fixture())).rejects.toThrow(
      "Session storage unavailable",
    );
    await expect(failing.read("a".repeat(43))).rejects.not.toThrow(/private/);
  });
});
