import { afterEach, describe, expect, it, vi } from "vitest";
import {
  PHASE_DEVELOPMENT_SERVER,
  PHASE_PRODUCTION_BUILD,
} from "next/constants";

import createNextConfig from "../../next.config";
import { readAuthConfig, readServerConfig } from "./server";
import { authEnv } from "../test/auth-env";

afterEach(() => {
  vi.unstubAllEnvs();
});

describe("readServerConfig", () => {
  it.each([
    undefined,
    "",
    "   ",
    "/api",
    "api:8080",
    "ftp://api:8080",
    "http://user:password@api:8080",
    "http://api:8080?token=secret",
    "http://api:8080#fragment",
    "http://api:8080/api",
    "http://api:8080/gateway/api/",
  ])("rejects invalid API_BASE_URL %s", (value) => {
    expect(() =>
      readServerConfig({ ...process.env, API_BASE_URL: value }),
    ).toThrow(/API_BASE_URL/);
  });

  it.each(["http://api:8080", "http://api:8080/", "http://api:8080/gateway/"])(
    "normalizes trailing slashes in %s",
    (input) => {
      const { apiBaseUrl } = readServerConfig({
        ...process.env,
        API_BASE_URL: input,
      });

      expect(apiBaseUrl.pathname).toBe(
        input.includes("/gateway/") ? "/gateway" : "/",
      );
    },
  );
});

describe("Next configuration", () => {
  it("rejects missing API configuration in development without requiring it for builds", () => {
    vi.stubEnv("API_BASE_URL", undefined);
    expect(() => createNextConfig(PHASE_DEVELOPMENT_SERVER)).toThrow(
      /API_BASE_URL/,
    );
    expect(() => createNextConfig(PHASE_PRODUCTION_BUILD)).not.toThrow();
  });

  it("uses standalone output without freezing runtime API configuration", () => {
    const nextConfig = createNextConfig(PHASE_PRODUCTION_BUILD);
    expect(nextConfig.output).toBe("standalone");
    expect(nextConfig.rewrites).toBeUndefined();
  });

  it("does not serialize server API configuration into public environment configuration", () => {
    const nextConfig = createNextConfig(PHASE_PRODUCTION_BUILD);
    expect(JSON.stringify(nextConfig)).not.toContain("API_BASE_URL");
    expect(
      Object.keys(nextConfig.env ?? {}).filter((key) =>
        key.startsWith("NEXT_PUBLIC_API"),
      ),
    ).toEqual([]);
  });
});

describe("authentication startup configuration", () => {
  it.each(Object.keys(authEnv))("requires %s", (setting) => {
    expect(() => readAuthConfig({ ...authEnv, [setting]: undefined })).toThrow(
      setting,
    );
    expect(() => readAuthConfig({ ...authEnv, [setting]: "  " })).toThrow(
      setting,
    );
  });
  it.each([
    ["REDIS_URL", "https://redis.test"],
    ["REDIS_URL", "redis://redis:6379?private-token=x"],
    ["REDIS_URL", "redis://redis:6379/invalid"],
    ["REDIS_URL", "redis://redis:6379/1"],
    [
      "OIDC_ISSUER",
      "http://user:private-secret@localhost/realms/expense-tracker",
    ],
    [
      "OIDC_ISSUER",
      "http://localhost:8080/realms/expense-tracker?x=private-secret",
    ],
    ["OIDC_ISSUER", "http://localhost:8080/realms/"],
    ["OIDC_DISCOVERY_URL", "ftp://keycloak/metadata"],
    ["APP_ORIGIN", "http://localhost:3000/path"],
    ["OIDC_REDIRECT_URI", "http://elsewhere.test/auth/callback"],
    ["OIDC_REDIRECT_URI", "http://localhost:3000/other"],
    ["OIDC_CLIENT_SECRET", "__SET_IN_IGNORED_DOT_ENV__"],
    ["SESSION_ENCRYPTION_KEY", Buffer.alloc(32).toString("base64")],
    ["SESSION_ENCRYPTION_KEY", "zz".repeat(32)],
  ])("rejects malformed %s without exposing its value", (setting, value) => {
    expect(() => readAuthConfig({ ...authEnv, [setting]: value })).toThrow(
      setting,
    );
    expect(() => readAuthConfig({ ...authEnv, [setting]: value })).not.toThrow(
      /private-secret|private-token/,
    );
  });
  it("derives the realm and honors the 64-hex key contract", () => {
    expect(readAuthConfig(authEnv)).toMatchObject({
      realm: "expense-tracker",
      encryptionKey: "ab".repeat(32),
      clientId: "expense-tracker-web",
    });
  });
  it("allows Compose local HTTP origins even when Next uses production mode", () => {
    expect(() =>
      readAuthConfig({ ...authEnv, NODE_ENV: "production" }),
    ).not.toThrow();
  });
  it("requires HTTPS for nonlocal public origins and server discovery", () => {
    const deployed = {
      ...authEnv,
      APP_ORIGIN: "https://expense.test",
      OIDC_REDIRECT_URI: "https://expense.test/auth/callback",
      OIDC_ISSUER: "https://identity.test/realms/expense-tracker",
      OIDC_DISCOVERY_URL:
        "https://identity.test/realms/expense-tracker/.well-known/openid-configuration",
    };
    expect(() => readAuthConfig(deployed)).not.toThrow();
    for (const setting of [
      "APP_ORIGIN",
      "OIDC_ISSUER",
      "OIDC_DISCOVERY_URL",
    ] as const) {
      expect(() =>
        readAuthConfig({
          ...deployed,
          [setting]: deployed[setting].replace("https:", "http:"),
        }),
      ).toThrow(setting);
    }
  });
  it("validates authentication before development startup while builds remain secret-free", () => {
    vi.stubEnv("API_BASE_URL", "http://api:5000");
    vi.stubEnv("OIDC_ISSUER", undefined);
    expect(() => createNextConfig(PHASE_DEVELOPMENT_SERVER)).toThrow(
      /OIDC_ISSUER/,
    );
    expect(() => createNextConfig(PHASE_PRODUCTION_BUILD)).not.toThrow();
  });
});
