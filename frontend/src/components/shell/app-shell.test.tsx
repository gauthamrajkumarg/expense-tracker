import { render, screen } from "@testing-library/react";
import { axe } from "vitest-axe";
import { describe, expect, it } from "vitest";
import { AppShell } from "./app-shell";
import { ThemeProvider } from "@/components/theme/theme-provider";

describe("AppShell", () => {
  it("renders the accessible cross-border overview and representative states", async () => {
    const { container } = render(
      <ThemeProvider>
        <AppShell />
      </ThemeProvider>,
    );
    expect(screen.getByRole("main")).toBeInTheDocument();
    expect(
      screen.getByRole("heading", { level: 1, name: /expense tracker/i }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("link", { name: /skip to content/i }),
    ).toHaveAttribute("href", "#main-content");
    expect(screen.getByText("+ USD 6,200.00")).toBeInTheDocument();
    expect(screen.getByText("− EUR 850.00")).toBeInTheDocument();
    expect(
      screen.getByRole("heading", { name: "Loading" }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("heading", { name: "Nothing imported yet" }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("heading", { name: "Connection interrupted" }),
    ).toBeInTheDocument();
    expect((await axe(container)).violations).toEqual([]);
  });

  it("keeps mobile navigation available at 320px", () => {
    window.innerWidth = 320;
    window.dispatchEvent(new Event("resize"));
    render(
      <ThemeProvider>
        <AppShell />
      </ThemeProvider>,
    );
    expect(
      screen.getByRole("button", { name: "Open navigation" }),
    ).toBeInTheDocument();
  });
});
