import "server-only";
import { readAuthConfig } from "../../config/server";
import { createAuthRedis, type SessionRedis } from "./session-store";
import { createOidcClient } from "./oidc";
let cached: { key: string; redis: SessionRedis } | undefined;

export async function checkAuthReadiness(
  env: Record<string, string | undefined>,
  redis?: Pick<SessionRedis, "eval">,
  provider?: (signal: AbortSignal) => Promise<void>,
  signal?: AbortSignal,
): Promise<boolean> {
  try {
    const settings = readAuthConfig(env);
    if (!redis) {
      const key = JSON.stringify(settings);
      if (cached?.key !== key)
        cached = { key, redis: createAuthRedis(env as NodeJS.ProcessEnv) };
      redis = cached.redis;
    }
    const deadline = AbortSignal.timeout(5_000);
    const operationSignal = signal
      ? AbortSignal.any([signal, deadline])
      : deadline;
    operationSignal.throwIfAborted();
    const checkProvider = provider ?? createOidcClient(env).ready;
    const checks = Promise.all([
      redis
        .eval("return redis.call('PING')", { keys: [], arguments: [] })
        .then((result) => {
          if (result !== "PONG") throw new Error("Unavailable");
        }),
      checkProvider(operationSignal),
    ]);
    // The Redis adapter actively closes stalled handshakes and aborts commands.
    // Racing also bounds injected/non-cooperating dependencies at this boundary.
    await new Promise<void>((resolve, reject) => {
      const abort = () => reject(new Error("Unavailable"));
      operationSignal.addEventListener("abort", abort, { once: true });
      checks
        .then(
          () => resolve(),
          () => reject(new Error("Unavailable")),
        )
        .finally(() => operationSignal.removeEventListener("abort", abort));
    });
    return true;
  } catch {
    return false;
  }
}
