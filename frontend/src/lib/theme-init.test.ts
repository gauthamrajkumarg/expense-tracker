import { afterEach, describe, expect, it, vi } from "vitest";
import { THEME_INIT_SCRIPT } from "./theme-init";

describe("THEME_INIT_SCRIPT", () => {
  afterEach(() => {
    localStorage.clear();
    document.documentElement.className = "";
    vi.unstubAllGlobals();
  });

  it("applies a saved dark theme before hydration", () => {
    localStorage.setItem("expense-tracker-theme", "dark");
    Function(THEME_INIT_SCRIPT)();
    expect(document.documentElement).toHaveClass("dark");
  });

  it("applies the dark system preference when no choice is saved", () => {
    vi.stubGlobal("matchMedia", vi.fn().mockReturnValue({ matches: true }));
    Function(THEME_INIT_SCRIPT)();
    expect(document.documentElement).toHaveClass("dark");
  });
});
