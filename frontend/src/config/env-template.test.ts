// @vitest-environment node
import { readFileSync } from "node:fs";
import { randomBytes } from "node:crypto";
import { afterEach, describe, expect, it, vi } from "vitest";
import { PHASE_DEVELOPMENT_SERVER } from "next/constants";
import createNextConfig from "../../next.config";
import { readAuthConfig, readServerConfig } from "./server";

const privateSettings = {
  OIDC_CLIENT_SECRET: "synthetic-template-test-only",
  REDIS_URL: "redis://:synthetic-template-test-only@localhost:6379/0",
  SESSION_ENCRYPTION_KEY: randomBytes(32).toString("hex"),
};

afterEach(() => vi.unstubAllEnvs());

function verifyStartup(settings: Record<string, string>) {
  // Only these private settings should need replacement after copying the template.
  for (const name of Object.keys(privateSettings)) {
    expect(settings[name], name).toBe("__SET_IN_IGNORED_DOT_ENV__");
  }
  const completed = { ...settings, ...privateSettings };
  const auth = readAuthConfig(completed);
  expect(auth.issuer.href).toBe("http://localhost:8080/realms/expense-tracker");
  expect(auth.discoveryUrl.href).toBe(
    "http://localhost:8080/realms/expense-tracker/.well-known/openid-configuration",
  );
  expect(auth.appOrigin.origin).toBe("http://localhost:3000");
  expect(auth.redirectUri.href).toBe("http://localhost:3000/auth/callback");
  expect(auth.clientId).toBe("expense-tracker-web");
  expect(
    readServerConfig({ ...completed, NODE_ENV: "development" }).apiBaseUrl.href,
  ).toBe("http://localhost:5000/");
  for (const [name, value] of Object.entries(completed))
    vi.stubEnv(name, value);
  const contact = vi.spyOn(globalThis, "fetch").mockImplementation(() => {
    throw new Error("Startup validation must not contact dependencies");
  });
  try {
    expect(() => createNextConfig(PHASE_DEVELOPMENT_SERVER)).not.toThrow();
    expect(contact).not.toHaveBeenCalled();
  } finally {
    contact.mockRestore();
  }
}

describe("standalone web configuration contract", () => {
  it("starts development using the copied template after replacing only private placeholders", () => {
    const template = readFileSync(
      new URL("../../.env.example", import.meta.url),
      "utf8",
    );
    const settings = Object.fromEntries(
      template
        .split(/\r?\n/)
        .filter((line) => /^[A-Z_]+=/.test(line))
        .map((line) => {
          const equals = line.indexOf("=");
          return [line.slice(0, equals), line.slice(equals + 1)];
        }),
    );
    verifyStartup(settings);
    expect(() => readAuthConfig(settings)).toThrow("OIDC_CLIENT_SECRET");
  });

  it("validates the configuration guide's standalone examples with the same private replacements", () => {
    const guide = readFileSync(
      new URL("../../../docs/configuration.md", import.meta.url),
      "utf8",
    );
    const table = guide
      .split("## Frontend")[1]
      .split("## Keycloak development realm")[0];
    const settings = Object.fromEntries(
      [...table.matchAll(/^\| `([A-Z_]+)` \|[^\n]*?\| `([^`]+)` \|/gm)].map(
        (match) => [match[1], match[2]],
      ),
    );
    verifyStartup(settings);
  });
});
