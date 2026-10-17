import { installLedgerApi } from "@/test/ledger-api";
import { render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import Home from "./page";
import { ThemeProvider } from "@/components/theme/theme-provider";
import userEvent from "@testing-library/user-event";
beforeEach(() =>
  vi.stubGlobal(
    "fetch",
    vi.fn(async () => Response.json({ authenticated: false })),
  ),
);
afterEach(() => vi.unstubAllGlobals());

describe("Home", () => {
  it("removes ledger data after sign-out while retaining the existing account feedback", async () => {
    let signedIn = true;
    installLedgerApi(async (request) => {
      if (new URL(request.url).pathname === "/auth/session")
        return Response.json({ authenticated: signedIn });
      if (new URL(request.url).pathname === "/auth/logout") {
        signedIn = false;
        return new Response(null, { status: 303 });
      }
    });
    render(
      <ThemeProvider>
        <Home />
      </ThemeProvider>,
    );
    await screen.findByRole("heading", { name: "Make yourself at home" });
    await userEvent.click(screen.getByText("Account", { selector: "summary" }));
    await userEvent.click(
      screen.getByRole("button", { name: "Sign out this device" }),
    );
    expect(await screen.findByRole("link", { name: "Sign in" })).toHaveFocus();
    expect(
      screen.queryByRole("textbox", { name: "Display name" }),
    ).not.toBeInTheDocument();
    expect(screen.getByRole("status")).toHaveTextContent("Signed out.");
  });
  it("connects the signed-in entry to profile bootstrap instead of static demo content", async () => {
    installLedgerApi();
    render(
      <ThemeProvider>
        <Home />
      </ThemeProvider>,
    );
    expect(
      await screen.findByRole("heading", { name: "Make yourself at home" }),
    ).toBeInTheDocument();
    expect(screen.queryByText("Demo data")).not.toBeInTheDocument();
  });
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
