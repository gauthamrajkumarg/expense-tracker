import { render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import Home from "./page";
import { ThemeProvider } from "@/components/theme/theme-provider";
beforeEach(() =>
  vi.stubGlobal(
    "fetch",
    vi.fn(async () => Response.json({ authenticated: false })),
  ),
);
afterEach(() => vi.unstubAllGlobals());

describe("Home", () => {
  it("identifies the product and its cross-border purpose with account access", async () => {
    render(
      <ThemeProvider>
        <Home />
      </ThemeProvider>,
    );

    expect(
      screen.getByRole("heading", { name: /expense tracker/i }),
    ).toBeInTheDocument();
    expect(
      await screen.findByRole("link", { name: "Sign in" }),
    ).toHaveAttribute("href", "/auth/login");
    expect(
      screen.getByText(/cross-border personal finance/i),
    ).toBeInTheDocument();
  });
});
