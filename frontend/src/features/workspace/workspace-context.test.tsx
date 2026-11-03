import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, expect, it, vi } from "vitest";
import { account, installLedgerApi, profile } from "@/test/ledger-api";
import {
  WorkspaceProvider,
  useWorkspaceBoundary,
  useWorkspace,
} from "./workspace-context";

afterEach(() => vi.unstubAllGlobals());

function Probe() {
  const { workspace } = useWorkspaceBoundary();
  if (!workspace) return null;
  return <AccountChanges />;
}

function AccountChanges() {
  const { accounts, addAccount, updateAccount } = useWorkspace();
  return (
    <>
      <button
        onClick={() =>
          addAccount({ ...account, id: "account-2", name: "Travel" })
        }
      >
        Add travel
      </button>
      <button onClick={() => updateAccount({ ...account, name: "Renamed" })}>
        Rename everyday
      </button>
      <output>{accounts.map((item) => item.name).join(", ")}</output>
    </>
  );
}

it("composes account additions and updates against the latest shared state", async () => {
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
      <Probe />
    </WorkspaceProvider>,
  );

  const user = userEvent.setup();
  await user.click(await screen.findByRole("button", { name: "Add travel" }));
  await user.click(screen.getByRole("button", { name: "Rename everyday" }));

  expect(screen.getByRole("status")).toHaveTextContent("Renamed, Travel");
});
