import { render, screen } from "@testing-library/react";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import userEvent from "@testing-library/user-event";
import { AccountMenu } from "@/components/auth/account-menu";
import { AppShell } from "./app-shell";
import { ThemeProvider } from "@/components/theme/theme-provider";

const fetcher = vi.fn<typeof fetch>();
beforeEach(() => {
  fetcher
    .mockReset()
    .mockResolvedValue(Response.json({ authenticated: false }));
  vi.stubGlobal("fetch", fetcher);
});
afterEach(() => vi.unstubAllGlobals());

describe("AppShell", () => {
  it("renders the accessible cross-border overview and representative states", async () => {
    const { container } = render(
      <ThemeProvider>
        <AppShell accountControls={<AccountMenu />} />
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
    expect(
      await screen.findByRole("link", { name: "Sign in" }),
    ).toBeInTheDocument();
    expect((await axe(container)).violations).toEqual([]);
  });

  it("keeps mobile navigation and account controls available at 320px", async () => {
    window.innerWidth = 320;
    window.dispatchEvent(new Event("resize"));
    render(
      <ThemeProvider>
        <AppShell accountControls={<AccountMenu />} />
      </ThemeProvider>,
    );
    expect(
      screen.getByRole("button", { name: "Open navigation" }),
    ).toBeInTheDocument();
    expect(
      await screen.findByRole("link", { name: "Sign in" }),
    ).toBeInTheDocument();
  });

  it("keeps signed-in account actions alongside the accessible financial demo", async () => {
    fetcher.mockResolvedValueOnce(Response.json({ authenticated: true }));
    const { container } = render(
      <ThemeProvider>
        <AppShell accountControls={<AccountMenu />} />
      </ThemeProvider>,
    );
    await userEvent.click(
      await screen.findByText("Account", { selector: "summary" }),
    );
    expect(
      screen.getByRole("button", { name: "Sign out this device" }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("button", { name: "Sign out all devices" }),
    ).toBeInTheDocument();
    expect(screen.getByText("Demo data")).toBeInTheDocument();
    expect((await axe(container)).violations).toEqual([]);
  });
});
