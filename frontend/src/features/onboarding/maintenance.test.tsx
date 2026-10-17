import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, expect, it, vi } from "vitest";
import { account, profile, installLedgerApi } from "@/test/ledger-api";
import { ProfileMaintenance } from "./profile-maintenance";
import { AccountMaintenance } from "@/features/accounts/account-maintenance";
afterEach(() => vi.unstubAllGlobals());
it("keeps a profile draft across conflict and merges an untouched concurrent currency before retry", async () => {
  let fail = true;
  let sent: unknown;
  const current = { ...profile, displayName: "Sam", homeCurrency: "THB" };
  installLedgerApi(async (request) => {
    if (request.method === "PUT") {
      sent = await request.json();
      return fail
        ? Response.json({}, { status: 409 })
        : Response.json({ ...current, version: 4 });
    }
    return Response.json({
      ...current,
      displayName: "Concurrent",
      homeCurrency: "USD",
      version: 3,
    });
  });
  render(<ProfileMaintenance profile={current} onChanged={() => undefined} />);
  await userEvent.click(screen.getByText("Edit profile"));
  const name = screen.getByRole("textbox", { name: "Display name" });
  await userEvent.clear(name);
  await userEvent.type(name, "My draft");
  await userEvent.click(screen.getByRole("button", { name: "Save profile" }));
  await userEvent.click(
    await screen.findByRole("button", { name: "Reload latest profile" }),
  );
  await screen.findByText(/Latest profile: Concurrent, USD/);
  expect(name).toHaveValue("My draft");
  expect(screen.getByRole("textbox", { name: "Home currency" })).toHaveValue(
    "USD",
  );
  fail = false;
  await userEvent.click(screen.getByRole("button", { name: "Save profile" }));
  await waitFor(() =>
    expect(sent).toEqual({
      displayName: "My draft",
      homeCurrency: "USD",
      version: 3,
    }),
  );
});
it("focuses server-invalid profile currency and preserves typed values", async () => {
  installLedgerApi(async () =>
    Response.json(
      {
        errors: {
          homeCurrency: ["Choose a supported ISO 4217 currency code."],
        },
      },
      { status: 400 },
    ),
  );
  render(
    <ProfileMaintenance
      profile={{ ...profile, displayName: "Sam", homeCurrency: "BAD" }}
      onChanged={() => undefined}
    />,
  );
  await userEvent.click(screen.getByText("Edit profile"));
  await userEvent.click(screen.getByRole("button", { name: "Save profile" }));
  await waitFor(() =>
    expect(
      screen.getByRole("textbox", { name: "Home currency" }),
    ).toHaveFocus(),
  );
  expect(screen.getByRole("textbox", { name: "Display name" })).toHaveValue(
    "Sam",
  );
});
it("keeps account rename draft on conflict and retries with the fetched version only after review", async () => {
  let fail = true;
  let sent: unknown;
  installLedgerApi(async (request) => {
    if (request.method === "PATCH") {
      sent = await request.json();
      return fail
        ? Response.json({}, { status: 409 })
        : Response.json({ ...account, name: "Draft", version: 4 });
    }
    return Response.json([{ ...account, name: "Other name", version: 3 }]);
  });
  render(<AccountMaintenance account={account} onChanged={() => undefined} />);
  await userEvent.click(
    screen.getByRole("button", { name: "Manage Everyday" }),
  );
  const name = screen.getByRole("textbox", { name: "Account name" });
  await userEvent.clear(name);
  await userEvent.type(name, "Draft");
  await userEvent.click(
    screen.getByRole("button", { name: "Save account name" }),
  );
  await userEvent.click(
    await screen.findByRole("button", { name: "Reload account" }),
  );
  await screen.findByText(/Latest account name: Other name/);
  expect(name).toHaveValue("Draft");
  fail = false;
  await userEvent.click(
    screen.getByRole("button", { name: "Save account name" }),
  );
  await waitFor(() => expect(sent).toEqual({ name: "Draft", version: 3 }));
});
