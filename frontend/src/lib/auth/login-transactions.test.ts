// @vitest-environment node
import { describe, expect, it, vi } from "vitest";
import { RedisLoginTransactions } from "./login-transactions";
import { MemoryRedis } from "./redis-test-double.mjs";
vi.mock("server-only", () => ({}));

describe("Redis login transactions", () => {
  it("encrypts browser-bound transactions and consumes them only once even concurrently", async () => {
    const redis = new MemoryRedis(Date.now);
    const store = new RedisLoginTransactions(
      redis,
      "expense-tracker",
      "ab".repeat(32),
    );
    const tx = {
      state: "private-state",
      nonce: "private-nonce",
      codeVerifier: "private-verifier",
      createdAt: Date.now(),
      returnTo: "/expenses",
    };
    const handle = await store.save(tx);
    expect(handle).toMatch(/^[A-Za-z0-9_-]{43}$/);
    expect([...redis.values.values()].join()).not.toContain("private-");
    const consumed = await Promise.all([
      store.consume(handle),
      store.consume(handle),
    ]);
    expect(consumed.filter(Boolean)).toEqual([tx]);
    expect(await store.consume(handle)).toBeNull();
  });
  it("expires transactions and fails closed on tampering", async () => {
    let now = Date.now();
    const redis = new MemoryRedis(() => now);
    const store = new RedisLoginTransactions(
      redis,
      "expense-tracker",
      "ab".repeat(32),
      () => now,
    );
    const tx = {
      state: "s",
      nonce: "n",
      codeVerifier: "v",
      createdAt: now,
      returnTo: "/",
    };
    const handle = await store.save(tx);
    now += 300_001;
    expect(await store.consume(handle)).toBeNull();
    const next = await store.save({ ...tx, createdAt: now });
    redis.values.set(`auth:expense-tracker:login:${next}`, "tampered");
    expect(await store.consume(next)).toBeNull();
  });
  it("atomically limits the unidentified-client partition to ten starts per minute", async () => {
    let now = Date.now();
    const redis = new MemoryRedis(() => now);
    const store = new RedisLoginTransactions(
      redis,
      "expense-tracker",
      "ab".repeat(32),
      () => now,
    );
    expect(
      (
        await Promise.all(Array.from({ length: 12 }, () => store.allowLogin()))
      ).filter(Boolean),
    ).toHaveLength(10);
    expect(redis.values.size).toBe(1);
    now += 60_001;
    expect(await store.allowLogin()).toBe(true);
  });
});
