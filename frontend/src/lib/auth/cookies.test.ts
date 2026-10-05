import { describe, expect, it, vi } from "vitest";
import {
  clearSessionCookie,
  readSessionCookie,
  sessionCookie,
} from "./cookies";
vi.mock("server-only", () => ({}));
const id = "a".repeat(43);
describe("opaque session cookie", () => {
  it.each([
    ["http://localhost:3000", false],
    ["http://127.0.0.1:3000", false],
    ["http://[::1]:3000", false],
    ["https://localhost:3000", true],
    ["https://expense.test", true],
    ["http://expense.test", true],
  ])("sets security attributes for %s", (origin, secure) => {
    expect(sessionCookie(id, origin)).toEqual({
      name: "et_session",
      value: id,
      httpOnly: true,
      secure,
      sameSite: "lax",
      path: "/",
      maxAge: 604800,
    });
  });
  it("clears with identical scope and security attributes", () => {
    expect(clearSessionCookie("https://expense.test")).toEqual({
      ...sessionCookie(id, "https://expense.test"),
      value: "",
      maxAge: 0,
    });
  });
  it("accepts only one valid opaque identifier from the request", () => {
    expect(
      readSessionCookie(
        new Request("https://expense.test", {
          headers: { cookie: `other=x; et_session=${id}` },
        }),
      ),
    ).toBe(id);
    for (const cookie of [
      "",
      "et_session=oauth.token.data",
      `et_session=${id}; et_session=${id}`,
      "et_session=%61".repeat(43),
    ]) {
      expect(
        readSessionCookie(
          new Request("https://expense.test", { headers: { cookie } }),
        ),
      ).toBeNull();
    }
    expect(() =>
      sessionCookie("oauth.token.data", "https://expense.test"),
    ).toThrow(/identifier/i);
  });
});
