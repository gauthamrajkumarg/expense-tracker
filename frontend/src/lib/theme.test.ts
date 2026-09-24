import { describe, expect, it } from "vitest";
import { resolveTheme } from "./theme";

describe("resolveTheme", () => {
  it.each([
    ["light", true, "light"],
    ["dark", false, "dark"],
    [null, true, "dark"],
    ["unknown", false, "light"],
  ])("resolves %s with prefersDark=%s", (saved, prefersDark, expected) => {
    expect(resolveTheme(saved, prefersDark)).toBe(expected);
  });
});
