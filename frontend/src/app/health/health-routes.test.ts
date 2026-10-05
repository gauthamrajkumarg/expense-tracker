// @vitest-environment node
import { afterEach, describe, expect, it, vi } from "vitest";
import { authEnv } from "../../test/auth-env";
vi.mock("server-only", () => ({}));
import { GET as live } from "./live/route";
import { GET as ready } from "./ready/route";
import { checkAuthReadiness } from "../../lib/auth/readiness";

afterEach(() => vi.unstubAllEnvs());
describe("web health", () => {
  it("serves process liveness with no external configuration or credentials", async () => {
    const response = await live();
    expect(response.status).toBe(200);
    expect(await response.json()).toEqual({ status: "live" });
    expect(response.headers.get("cache-control")).toBe("no-store");
  });
  it("fails readiness safely for missing configuration", async () => {
    vi.stubEnv("OIDC_ISSUER", "");
    const response = await ready(
      new Request("http://localhost:3000/health/ready"),
    );
    expect(response.status).toBe(503);
    expect(await response.json()).toEqual({ status: "unavailable" });
  });
  it("requires a working Redis probe and provider and recovers on the next call", async () => {
    let healthy = false;
    const redis = {
      eval: async () => {
        if (!healthy) throw new Error("private-password");
        return "PONG";
      },
    };
    const provider = async () => {};
    expect(await checkAuthReadiness(authEnv, redis, provider)).toBe(false);
    healthy = true;
    expect(await checkAuthReadiness(authEnv, redis, provider)).toBe(true);
    expect(
      await checkAuthReadiness(authEnv, redis, async () => {
        throw new Error("private-provider-body");
      }),
    ).toBe(false);
  });
});
