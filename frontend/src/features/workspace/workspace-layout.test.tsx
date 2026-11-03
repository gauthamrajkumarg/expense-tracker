import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ThemeProvider } from "@/components/theme/theme-provider";
import { account, installLedgerApi, profile } from "@/test/ledger-api";
import { WorkspaceLayout } from "./workspace-layout";

const navigation = vi.hoisted(() => ({
  pathname: "/transactions",
  replace: vi.fn(),
}));

vi.mock("next/navigation", () => ({
  usePathname: () => navigation.pathname,
  useRouter: () => ({ replace: navigation.replace }),
}));

beforeEach(() => {
  navigation.pathname = "/transactions";
  navigation.replace.mockReset();
});

afterEach(() => vi.unstubAllGlobals());

describe("WorkspaceLayout", () => {
  it("renders a ready signed-in workspace with its active location", async () => {
    installLedgerApi(async (request) => {
      const path = new URL(request.url).pathname;
      if (path === "/api/profile")
        return Response.json({
          ...profile,
          displayName: "Sam",
          homeCurrency: "THB",
        });
      if (path === "/api/accounts") return Response.json([account]);
    });

    render(
      <ThemeProvider>
        <WorkspaceLayout>
          <h1>Transaction page</h1>
        </WorkspaceLayout>
      </ThemeProvider>,
    );

    expect(
      await screen.findByRole("heading", { name: "Transaction page" }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("navigation", { name: "Breadcrumb" }),
    ).toHaveTextContent("HomeTransactions");
    expect(
      screen.getAllByRole("link", { name: "Transactions" })[0],
    ).toHaveAttribute("aria-current", "page");
  });

  it("redirects a confirmed anonymous user with a safe local return path", async () => {
    installLedgerApi(async (request) =>
      new URL(request.url).pathname === "/auth/session"
        ? Response.json({ authenticated: false })
        : undefined,
    );

    render(
      <ThemeProvider>
        <WorkspaceLayout>
          <h1>Private</h1>
        </WorkspaceLayout>
      </ThemeProvider>,
    );

    await waitFor(() =>
      expect(navigation.replace).toHaveBeenCalledWith(
        "/auth/login?returnTo=%2Ftransactions",
      ),
    );
    expect(screen.queryByRole("heading", { name: "Private" })).toBeNull();
  });

  it("returns an explicitly signed-out user to the public landing page", async () => {
    installLedgerApi(async (request) => {
      if (new URL(request.url).pathname === "/auth/logout")
        return new Response(null, { status: 303 });
    });

    render(
      <ThemeProvider>
        <WorkspaceLayout>
          <h1>Private</h1>
        </WorkspaceLayout>
      </ThemeProvider>,
    );

    await userEvent.click(
      await screen.findByText("Account", { selector: "summary" }),
    );
    await userEvent.click(
      screen.getByRole("button", { name: "Sign out this device" }),
    );

    await waitFor(() => expect(navigation.replace).toHaveBeenCalledWith("/"));
    expect(navigation.replace).not.toHaveBeenCalledWith(
      "/auth/login?returnTo=%2Ftransactions",
    );
  });

  it("keeps partial logout feedback while leaving for the public page", async () => {
    let authenticated = true;
    installLedgerApi(async (request) => {
      const path = new URL(request.url).pathname;
      if (path === "/auth/logout-all") {
        authenticated = false;
        throw new TypeError("provider unavailable");
      }
      if (path === "/auth/session") return Response.json({ authenticated });
    });

    render(
      <ThemeProvider>
        <WorkspaceLayout>
          <h1>Private</h1>
        </WorkspaceLayout>
      </ThemeProvider>,
    );

    await userEvent.click(
      await screen.findByText("Account", { selector: "summary" }),
    );
    await userEvent.click(
      screen.getByRole("button", { name: "Sign out all devices" }),
    );

    await waitFor(() => expect(navigation.replace).toHaveBeenCalledWith("/"));
    expect(
      await screen.findByText(
        "Signed out here. We could not confirm sign out of other sessions.",
      ),
    ).toBeInTheDocument();
  });

  it("keeps a failed session check retryable without redirecting", async () => {
    installLedgerApi(async (request) => {
      if (new URL(request.url).pathname === "/auth/session")
        throw new TypeError("network");
      return undefined;
    });

    render(
      <ThemeProvider>
        <WorkspaceLayout>
          <h1>Private</h1>
        </WorkspaceLayout>
      </ThemeProvider>,
    );

    expect(
      await screen.findByRole("button", { name: "Retry account status" }),
    ).toBeInTheDocument();
    expect(navigation.replace).not.toHaveBeenCalled();
  });

  it("offers sign-in again when authenticated bootstrap returns 401", async () => {
    installLedgerApi(async (request) =>
      new URL(request.url).pathname === "/api/profile"
        ? Response.json({}, { status: 401 })
        : undefined,
    );

    render(
      <ThemeProvider>
        <WorkspaceLayout>
          <h1>Private</h1>
        </WorkspaceLayout>
      </ThemeProvider>,
    );

    expect(
      await screen.findByRole("link", { name: "Sign in again" }),
    ).toHaveAttribute("href", "/auth/login?returnTo=%2Ftransactions");
  });

  it("gates an incomplete profile with onboarding", async () => {
    installLedgerApi();

    render(
      <ThemeProvider>
        <WorkspaceLayout>
          <h1>Private</h1>
        </WorkspaceLayout>
      </ThemeProvider>,
    );

    expect(
      await screen.findByRole("heading", { name: "Make yourself at home" }),
    ).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Private" })).toBeNull();
  });

  it("keeps completed users in the workspace when their only account is archived", async () => {
    installLedgerApi(async (request) => {
      const path = new URL(request.url).pathname;
      if (path === "/api/profile")
        return Response.json({
          ...profile,
          displayName: "Sam",
          homeCurrency: "THB",
        });
      if (path === "/api/accounts")
        return Response.json([{ ...account, status: "archived" }]);
    });

    render(
      <ThemeProvider>
        <WorkspaceLayout>
          <h1>Private</h1>
        </WorkspaceLayout>
      </ThemeProvider>,
    );

    expect(
      await screen.findByRole("heading", { name: "Private" }),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole("heading", { name: "Make yourself at home" }),
    ).toBeNull();
  });

  it("enters the dashboard after completing onboarding", async () => {
    let completed = false;
    installLedgerApi(async (request) => {
      const path = new URL(request.url).pathname;
      if (request.method === "PUT") {
        completed = true;
        return Response.json({
          ...profile,
          displayName: "Sam",
          homeCurrency: "THB",
          version: 2,
        });
      }
      if (request.method === "POST") {
        completed = true;
        return Response.json(account, { status: 201 });
      }
      if (completed && path === "/api/profile")
        return Response.json({
          ...profile,
          displayName: "Sam",
          homeCurrency: "THB",
          version: 2,
        });
      if (completed && path === "/api/accounts")
        return Response.json([account]);
    });

    render(
      <ThemeProvider>
        <WorkspaceLayout>
          <h1>Private</h1>
        </WorkspaceLayout>
      </ThemeProvider>,
    );

    const user = userEvent.setup();
    await user.type(
      await screen.findByRole("textbox", { name: "Display name" }),
      "Sam",
    );
    await user.type(
      screen.getByRole("textbox", { name: "Home currency" }),
      "THB",
    );
    await user.type(
      screen.getByRole("textbox", { name: "Account name" }),
      "Everyday",
    );
    await user.type(
      screen.getByRole("textbox", { name: "Account currency" }),
      "THB",
    );
    await user.click(screen.getByRole("button", { name: "Start my ledger" }));

    await waitFor(() =>
      expect(navigation.replace).toHaveBeenCalledWith("/dashboard"),
    );
  });
});
