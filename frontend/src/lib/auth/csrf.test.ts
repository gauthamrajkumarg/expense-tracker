import { describe, expect, it, vi } from "vitest";
import { isSameOriginMutation, safeReturnTo, isAppRequest } from "./csrf";
vi.mock("server-only", () => ({}));

describe("auth request boundaries", () => {
  it.each(["/", "/expenses?month=10", "/reports#total"])(
    "accepts local navigation %s",
    (path) => {
      expect(safeReturnTo(path)).toBe(path);
    },
  );
  it.each([
    "https://evil.test",
    "//evil.test",
    "/\\evil.test",
    "/%2f%2fevil.test",
    "/%252f%252fevil.test",
    "/%5cevil.test",
    "/%00x",
    "/%0d%0ax",
    "/auth/login",
    "/AUTH/callback",
    "/a/../auth/logout",
    "/%61uth/session",
    "/auth",
    "/%zz",
    "/foo\nbar",
  ])("rejects unsafe navigation %s", (path) => {
    expect(safeReturnTo(path)).toBe("/");
  });
  it.each([
    ["http://localhost:3000", "same-origin", true],
    ["http://localhost:3000", null, true],
    ["https://evil.test", "same-origin", false],
    ["null", "same-origin", false],
    [null, "same-origin", false],
    ["http://localhost:3000", "cross-site", false],
    ["http://localhost:3000", "same-site", false],
  ])("validates exact Origin and Fetch Metadata", (origin, site, allowed) => {
    const headers = new Headers();
    if (origin) headers.set("origin", origin);
    if (site) headers.set("sec-fetch-site", site);
    expect(
      isSameOriginMutation(
        new Request("http://localhost:3000/auth/logout", {
          method: "POST",
          headers,
        }),
        "http://localhost:3000",
      ),
    ).toBe(allowed);
  });
  it("allows the production-built Compose loopback authority but rejects spoofed authority", () => {
    expect(
      isAppRequest(
        new Request("http://localhost:3000/auth/session"),
        "http://localhost:3000",
      ),
    ).toBe(true);
    expect(
      isAppRequest(
        new Request("http://evil.test/auth/session", {
          headers: { "x-forwarded-host": "localhost:3000" },
        }),
        "http://localhost:3000",
      ),
    ).toBe(false);
    expect(
      isSameOriginMutation(
        new Request("http://localhost:3000/auth/logout"),
        "http://localhost:3000",
      ),
    ).toBe(false);
  });
});
