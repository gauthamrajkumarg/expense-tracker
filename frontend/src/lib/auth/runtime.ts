import "server-only";
import { readAuthConfig } from "../../config/server";
import { createAuthRedis, RedisSessionStore } from "./session-store";
import { createOidcClient, type OidcClient } from "./oidc";
import {
  RedisLoginTransactions,
  type LoginTransactions,
} from "./login-transactions";
import type { SessionStore } from "./types";

export interface AuthServices {
  sessions: SessionStore;
  transactions: LoginTransactions;
  oidc: OidcClient;
  fetcher: typeof fetch;
}
let cached: { key: string; services: AuthServices } | undefined;
export function getAuthServices(env: NodeJS.ProcessEnv): AuthServices {
  const config = readAuthConfig(env);
  const key = JSON.stringify(config);
  if (cached?.key === key) return cached.services;
  const redis = createAuthRedis(env);
  const services: AuthServices = {
    sessions: new RedisSessionStore(redis, {
      realm: config.realm,
      encryptionKey: config.encryptionKey,
    }),
    transactions: new RedisLoginTransactions(
      redis,
      config.realm,
      config.encryptionKey,
    ),
    oidc: createOidcClient(env),
    fetcher: fetch,
  };
  cached = { key, services };
  return services;
}
