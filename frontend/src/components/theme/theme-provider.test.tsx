import { act, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { renderToString } from "react-dom/server";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ThemeProvider, useTheme } from "./theme-provider";
import { ThemeToggle } from "./theme-toggle";

function Probe() {
  const { theme, setTheme } = useTheme();
  return <button onClick={() => setTheme("dark")}>{theme}</button>;
}

describe("ThemeProvider", () => {
  afterEach(() => {
    localStorage.clear();
    document.documentElement.className = "";
    vi.unstubAllGlobals();
  });

  it("renders the same server markup regardless of saved browser preference", () => {
    localStorage.removeItem("expense-tracker-theme");
    const defaultMarkup = renderToString(
      <ThemeProvider>
        <ThemeToggle />
      </ThemeProvider>,
    );
    localStorage.setItem("expense-tracker-theme", "dark");
    const savedDarkMarkup = renderToString(
      <ThemeProvider>
        <ThemeToggle />
      </ThemeProvider>,
    );
    expect(savedDarkMarkup).toBe(defaultMarkup);
  });

  it("switches a system-dark appearance to light on the first click", async () => {
    vi.stubGlobal(
      "matchMedia",
      vi.fn().mockReturnValue({
        matches: true,
        addEventListener: vi.fn(),
        removeEventListener: vi.fn(),
      }),
    );
    const user = userEvent.setup();
    render(
      <ThemeProvider>
        <ThemeToggle />
      </ThemeProvider>,
    );
    const toggle = await screen.findByRole("button", {
      name: "Use light theme",
    });
    await user.click(toggle);
    expect(localStorage.getItem("expense-tracker-theme")).toBe("light");
    expect(document.documentElement).toHaveClass("light");
  });

  it("tracks system color-scheme changes while using system mode", () => {
    let onChange: (() => void) | undefined;
    const mediaQuery = {
      matches: false,
      addEventListener: vi.fn(
        (_event: string, listener: () => void) => (onChange = listener),
      ),
      removeEventListener: vi.fn(),
    };
    vi.stubGlobal("matchMedia", vi.fn().mockReturnValue(mediaQuery));
    render(
      <ThemeProvider>
        <ThemeToggle />
      </ThemeProvider>,
    );
    expect(document.documentElement).toHaveClass("light");
    mediaQuery.matches = true;
    act(() => onChange?.());
    expect(document.documentElement).toHaveClass("dark");
    expect(
      screen.getByRole("button", { name: "Use light theme" }),
    ).toBeInTheDocument();
  });

  it("falls back to light when matchMedia is unavailable", () => {
    render(
      <ThemeProvider>
        <Probe />
      </ThemeProvider>,
    );
    expect(screen.getByRole("button")).toHaveTextContent("system");
    expect(document.documentElement).toHaveClass("light");
  });

  it("stores and applies a selected theme", async () => {
    const user = userEvent.setup();
    render(
      <ThemeProvider>
        <Probe />
      </ThemeProvider>,
    );
    await act(() => user.click(screen.getByRole("button")));
    expect(localStorage.getItem("expense-tracker-theme")).toBe("dark");
    expect(document.documentElement).toHaveClass("dark");
  });
});
