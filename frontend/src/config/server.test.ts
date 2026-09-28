import { afterEach, describe, expect, it, vi } from "vitest";
import {
  PHASE_DEVELOPMENT_SERVER,
  PHASE_PRODUCTION_BUILD,
} from "next/constants";

import createNextConfig from "../../next.config";
import { readServerConfig } from "./server";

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
