import { beforeEach, describe, expect, it, vi } from "vitest";
import { MemoryRedis } from "./redis-test-double.mjs";
import { authEnv } from "../../test/auth-env";
import { createSessionStore } from "./session-store";
import type { AuthSession } from "./types";

const transport = vi.hoisted(() => ({ createClient: vi.fn() }));
vi.mock("server-only", () => ({}));
vi.mock("redis", () => transport);

describe("official Redis transport boundary", () => {
  let memory: MemoryRedis;
  let connections: number;
  let deadlines: AbortSignal[];
  let failNextConnection: boolean;
  beforeEach(() => {
    memory = new MemoryRedis(Date.now);
    connections = 0;
    deadlines = [];
    failNextConnection = false;
    const client = {
      isReady: false,
      on: () => client,
      connect: async () => {
        connections++;
        if (failNextConnection) {
          failNextConnection = false;
          throw new Error("private-redis-password");
        }
        client.isReady = true;
        return client;
      },
      withAbortSignal: (signal: AbortSignal) => {
        deadlines.push(signal);
        return { get: memory.get.bind(memory), eval: memory.eval.bind(memory) };
      },
    };
    transport.createClient.mockReset();
    transport.createClient.mockReturnValue(client);
  });
  const session = (): AuthSession => ({
    version: 1,
    realm: "expense-tracker",
    issuer: authEnv.OIDC_ISSUER,
    subject: "user-a",
    accessToken: "private-access",
    refreshToken: "private-refresh",
    idToken: "private-id",
    accessTokenExpiresAt: Date.now() + 900_000,
    createdAt: Date.now(),
    lastSeenAt: Date.now(),
    absoluteExpiresAt: Date.now() + 2_592_000_000,
  });
  it("opens lazily, shares concurrent connection initialization and bounds every command", async () => {
    const store = createSessionStore({ ...process.env, ...authEnv });
    expect(connections).toBe(0);
    const ids = await Promise.all([
      store.create(session()),
      store.create(session()),
    ]);
    expect(connections).toBe(1);
    expect(await store.read(ids[0])).toMatchObject({
      accessToken: "private-access",
    });
    expect(deadlines.length).toBeGreaterThan(0);
    expect(deadlines.every((signal) => signal instanceof AbortSignal)).toBe(
      true,
    );
    expect(transport.createClient).toHaveBeenCalledWith({
      url: authEnv.REDIS_URL,
      disableOfflineQueue: true,
      socket: { connectTimeout: 5_000, reconnectStrategy: false },
    });
  });
  it("sanitizes a failed connection and allows the next request to retry", async () => {
    const store = createSessionStore({ ...process.env, ...authEnv });
    failNextConnection = true;
    await expect(store.create(session())).rejects.toThrow(
      "Session storage unavailable",
    );
    const id = await store.create(session());
    expect(await store.read(id)).toMatchObject({ subject: "user-a" });
    expect(connections).toBe(2);
  });
});
