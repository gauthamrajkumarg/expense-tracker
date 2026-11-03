import { render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { account, installLedgerApi, profile } from "@/test/ledger-api";
import {
  WorkspaceProvider,
  useWorkspaceBoundary,
} from "./workspace-context";
import {
  AccountsPage,
  CategoriesPage,
  DashboardPage,
  ExportsPage,
  ImportsPage,
  ProfilePage,
  RulesPage,
  TransactionsPage,
} from "./workspace-pages";

afterEach(() => vi.unstubAllGlobals());

function Ready({ children }: { children: React.ReactNode }) {
  const { workspace } = useWorkspaceBoundary();
  return workspace ? children : null;
}

function renderPage(page: React.ReactNode) {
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
    <WorkspaceProvider>
      <Ready>{page}</Ready>
    </WorkspaceProvider>,
  );
}

describe.each([
  ["Dashboard", <DashboardPage />],
  ["Transactions", <TransactionsPage />],
  ["Imports", <ImportsPage />],
  ["Accounts", <AccountsPage />],
  ["Categories", <CategoriesPage />],
  ["Rules", <RulesPage />],
  ["Exports", <ExportsPage />],
  ["Profile", <ProfilePage />],
] as const)("%s workspace page", (heading, page) => {
  it("renders only its own page-level heading", async () => {
    renderPage(page);

    expect(
      await screen.findByRole("heading", { level: 1, name: heading }),
    ).toBeInTheDocument();
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
  });
});
