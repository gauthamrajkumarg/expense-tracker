import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, expect, it, vi } from "vitest";
import { account, installLedgerApi, profile } from "@/test/ledger-api";
import { OnboardingFlow } from "./onboarding-flow";

afterEach(() => vi.unstubAllGlobals());
it("maintains profile and account after onboarding with versioned writes and immutable account money", async () => {
  const writes: unknown[] = [];
  let current = { ...profile, displayName: "Sam", homeCurrency: "THB" };
  let accounts = [{ ...account }];
  installLedgerApi(async (request) => {
    const path = new URL(request.url).pathname;
    if (path === "/api/profile") {
      if (request.method === "PUT") {
        const body = await request.json();
        writes.push(body);
        current = { ...current, ...body, version: 2 };
      }
      return Response.json(current);
    }
    if (path === "/api/accounts") return Response.json(accounts);
    if (path === `/api/accounts/${account.id}`) {
      if (request.method === "PATCH") {
        const body = await request.json();
        writes.push(body);
        accounts = [{ ...accounts[0], ...body, version: 2 }];
      }
      if (request.method === "DELETE") {
        writes.push(new URL(request.url).search);
        accounts = [{ ...accounts[0], status: "archived", version: 3 }];
      }
      return Response.json(accounts[0]);
    }
    if (path === "/api/transactions")
      return Response.json({ items: [], nextCursor: null });
    if (path === "/api/transactions/summary")
      return Response.json({ accounts: [] });
  });
  render(<OnboardingFlow />);
  await userEvent.click(await screen.findByText("Edit profile"));
  await userEvent.clear(screen.getByRole("textbox", { name: "Display name" }));
  await userEvent.type(
    screen.getByRole("textbox", { name: "Display name" }),
    "Sam Updated",
  );
  await userEvent.click(screen.getByRole("button", { name: "Save profile" }));
  await screen.findByRole("heading", { name: "Your ledger, Sam Updated" });
  await userEvent.click(
    screen.getByRole("button", { name: "Manage Everyday" }),
  );
  const maintenance = within(
    screen.getByRole("form", { name: "Account maintenance" }),
  );
  expect(
    maintenance.queryByRole("textbox", { name: "Opening balance" }),
  ).not.toBeInTheDocument();
  expect(
    maintenance.queryByRole("textbox", { name: "Account currency" }),
  ).not.toBeInTheDocument();
  await userEvent.clear(
    maintenance.getByRole("textbox", { name: "Account name" }),
  );
  await userEvent.type(
    maintenance.getByRole("textbox", { name: "Account name" }),
    "Renamed",
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Save account name" }),
  );
  await screen.findByRole("heading", { name: "Renamed" });
  await userEvent.click(
    screen.getByRole("button", { name: "Archive account" }),
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Confirm archive" }),
  );
  await screen.findByText(
    "Account archived. Historical transactions keep their account label.",
  );
  expect(writes).toEqual([
    { displayName: "Sam Updated", homeCurrency: "THB", version: 1 },
    { name: "Renamed", version: 1 },
    "?version=2",
  ]);
});
it("refreshes workspace references after reloading a conflicting additional account", async () => {
  let accountReads = 0;
  installLedgerApi(async (request) => {
    const path = new URL(request.url).pathname;
    if (request.method === "GET" && path === "/api/profile")
      return Response.json({
        ...profile,
        displayName: "Sam",
        homeCurrency: "THB",
      });
    if (request.method === "POST" && path === "/api/accounts")
      return Response.json({}, { status: 409 });
    if (request.method === "GET" && path === "/api/accounts") {
      accountReads++;
      return Response.json([account]);
    }
    if (path === "/api/transactions")
      return Response.json({ items: [], nextCursor: null });
    if (path === "/api/transactions/summary")
      return Response.json({ accounts: [] });
  });
  render(<OnboardingFlow />);
  await screen.findByRole(
    "heading",
    { name: "Your ledger, Sam" },
    { timeout: 5_000 },
  );
  const before = accountReads;
  await userEvent.type(
    screen.getByRole("textbox", { name: "Account name" }),
    "Everyday",
  );
  await userEvent.click(screen.getByRole("button", { name: "Add account" }));
  await userEvent.click(
    await screen.findByRole("button", { name: "Reload accounts" }),
  );
  await waitFor(() => expect(accountReads).toBeGreaterThanOrEqual(before + 2));
}, 15_000);
it("keeps profile homeCurrency errors on the profile field", async () => {
  installLedgerApi(async (request) =>
    request.method === "PUT"
      ? Response.json(
          { errors: { homeCurrency: ["Home currency is not supported."] } },
          { status: 400 },
        )
      : undefined,
  );
  render(<OnboardingFlow />);
  const user = await fillSetup();
  await user.click(screen.getByRole("button", { name: "Start my ledger" }));
  const homeCurrency = screen.getByRole("textbox", { name: "Home currency" });
  await waitFor(() => expect(homeCurrency).toHaveFocus());
  expect(homeCurrency).toHaveAttribute("aria-invalid", "true");
  expect(homeCurrency).toHaveAccessibleDescription(
    /Home currency is not supported\./,
  );
  expect(
    screen.getByRole("textbox", { name: "Account currency" }),
  ).toHaveAttribute("aria-invalid", "false");
});
it("reconciles a conflicting first-account creation against latest owned accounts", async () => {
  let accountExists = false;
  const accountReloadQueries: Array<string | null> = [];
  installLedgerApi(async (request) => {
    const path = new URL(request.url).pathname;
    if (request.method === "PUT")
      return Response.json({
        ...profile,
        displayName: "Sam",
        homeCurrency: "THB",
        version: 2,
      });
    if (request.method === "POST") {
      accountExists = true;
      return Response.json({}, { status: 409 });
    }
    if (accountExists && path === "/api/accounts") {
      accountReloadQueries.push(
        new URL(request.url).searchParams.get("includeArchived"),
      );
      return Response.json([account]);
    }
    if (accountExists && path === "/api/profile")
      return Response.json({
        ...profile,
        displayName: "Sam",
        homeCurrency: "THB",
        version: 2,
      });
  });
  render(<OnboardingFlow />);
  const user = await fillSetup();
  await user.click(screen.getByRole("button", { name: "Start my ledger" }));
  accountReloadQueries.length = 0;
  await user.click(
    await screen.findByRole("button", { name: "Reload accounts" }),
  );
  expect(
    await screen.findByRole("heading", { name: "Your ledger, Sam" }),
  ).toHaveFocus();
  expect(accountReloadQueries.length).toBeGreaterThan(0);
  expect(accountReloadQueries).toEqual(accountReloadQueries.map(() => "true"));
});
it("reloads a profile conflict while preserving the draft and uses the latest version on explicit retry", async () => {
  let conflict = true;
  installLedgerApi(async (request) => {
    if (request.method === "PUT") {
      if (conflict) return Response.json({}, { status: 409 });
      expect(await request.json()).toEqual({
        displayName: "Sam",
        homeCurrency: "THB",
        version: 5,
      });
      return Response.json({
        ...profile,
        displayName: "Sam",
        homeCurrency: "THB",
        version: 6,
      });
    }
    if (request.method === "POST")
      return Response.json(account, { status: 201 });
    if (!conflict && new URL(request.url).pathname === "/api/profile")
      return Response.json({ ...profile, version: 5 });
  });
  render(<OnboardingFlow />);
  const user = await fillSetup();
  await user.click(screen.getByRole("button", { name: "Start my ledger" }));
  const reload = await screen.findByRole("button", {
    name: "Reload latest profile",
  });
  conflict = false;
  await user.click(reload);
  expect(screen.getByRole("textbox", { name: "Display name" })).toHaveValue(
    "Sam",
  );
  await user.click(screen.getByRole("button", { name: "Start my ledger" }));
  expect(
    await screen.findByRole("heading", { name: "Your ledger, Sam" }),
  ).toBeInTheDocument();
});
it("does not repeat a successful profile save when retrying a rejected first account", async () => {
  let profileWrites = 0;
  let fail = true;
  installLedgerApi(async (request) => {
    if (request.method === "PUT") {
      profileWrites++;
      return Response.json({
        ...profile,
        displayName: "Sam",
        homeCurrency: "THB",
        version: 2,
      });
    }
    if (request.method === "POST")
      return fail
        ? Response.json(
            { errors: { name: ["Name already exists."] } },
            { status: 400 },
          )
        : Response.json(account, { status: 201 });
  });
  render(<OnboardingFlow />);
  const user = await fillSetup();
  await user.click(screen.getByRole("button", { name: "Start my ledger" }));
  await waitFor(() =>
    expect(screen.getByRole("textbox", { name: "Account name" })).toHaveFocus(),
  );
  fail = false;
  await user.click(screen.getByRole("button", { name: "Start my ledger" }));
  await screen.findByRole("heading", { name: "Your ledger, Sam" });
  expect(profileWrites).toBe(1);
});
it("completes missing profile details without creating an extra account for returning users", async () => {
  installLedgerApi(async (request) => {
    if (request.method === "POST")
      throw new Error("Must not create an extra account");
    if (request.method === "PUT")
      return Response.json({
        ...profile,
        displayName: "Sam",
        homeCurrency: "THB",
        version: 2,
      });
    if (new URL(request.url).pathname === "/api/accounts")
      return Response.json([account]);
  });
  render(<OnboardingFlow />);
  await screen.findByRole("heading", { name: "Make yourself at home" });
  expect(
    screen.queryByRole("textbox", { name: "Account name" }),
  ).not.toBeInTheDocument();
  await userEvent.type(
    screen.getByRole("textbox", { name: "Display name" }),
    "Sam",
  );
  await userEvent.type(
    screen.getByRole("textbox", { name: "Home currency" }),
    "THB",
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Start my ledger" }),
  );
  expect(
    await screen.findByRole("heading", { name: "Your ledger, Sam" }),
  ).toHaveFocus();
});
async function fillSetup() {
  const user = userEvent.setup();
  await screen.findByRole("heading", { name: "Make yourself at home" });
  await user.type(screen.getByRole("textbox", { name: "Display name" }), "Sam");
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
  return user;
}
it("bootstraps an authenticated profile and exposes labeled accessible onboarding controls", async () => {
  installLedgerApi();
  const { container } = render(<OnboardingFlow />);
  await screen.findByRole("heading", { name: "Make yourself at home" });
  expect(screen.getByRole("combobox", { name: "Account type" })).toHaveValue(
    "bank",
  );
  expect(screen.getByRole("textbox", { name: "Opening balance" })).toHaveValue(
    "0",
  );
  for (const control of [
    ...screen.getAllByRole("textbox"),
    screen.getByRole("combobox"),
    screen.getByRole("button", { name: "Start my ledger" }),
  ]) {
    expect(control.className).toMatch(/min-h-11/);
    expect(control.className).toMatch(/min-w-11/);
  }
  expect((await axe(container)).violations).toEqual([]);
});
it("focuses the first required field and explains incomplete first-account input", async () => {
  installLedgerApi();
  render(<OnboardingFlow />);
  await userEvent.click(
    await screen.findByRole("button", { name: "Start my ledger" }),
  );
  expect(screen.getByRole("textbox", { name: "Display name" })).toHaveFocus();
  expect(screen.getByRole("alert")).toHaveTextContent(/review/i);
  expect(screen.getByRole("textbox", { name: "Account name" })).toHaveAttribute(
    "aria-invalid",
    "true",
  );
});
it("saves exact generated profile/account payloads and transitions to real workspace without reloading", async () => {
  installLedgerApi(async (request) => {
    if (request.method === "PUT") {
      expect(await request.json()).toEqual({
        displayName: "Sam",
        homeCurrency: "THB",
        version: 1,
      });
      return Response.json({
        ...profile,
        displayName: "Sam",
        homeCurrency: "THB",
        version: 2,
      });
    }
    if (request.method === "POST") {
      expect(await request.json()).toEqual({
        name: "Everyday",
        type: "bank",
        currency: "THB",
        openingBalance: "0",
      });
      return Response.json(account, { status: 201 });
    }
  });
  const { container } = render(<OnboardingFlow />);
  const user = await fillSetup();
  await user.click(screen.getByRole("button", { name: "Start my ledger" }));
  expect(
    await screen.findByRole("heading", { name: "Your ledger, Sam" }),
  ).toHaveFocus();
  expect(screen.getByText("Everyday")).toBeInTheDocument();
  expect(screen.queryByText("Demo data")).not.toBeInTheDocument();
  expect((await axe(container)).violations).toEqual([]);
});
it("preserves values and focuses the first server-invalid account field after profile has saved", async () => {
  let version = 1;
  installLedgerApi(async (request) => {
    if (request.method === "PUT") {
      version = 2;
      return Response.json({
        ...profile,
        displayName: "Sam",
        homeCurrency: "THB",
        version,
      });
    }
    if (request.method === "POST")
      return Response.json(
        {
          errors: {
            homeCurrency: ["Currency is not supported."],
            openingBalance: ["Use a valid decimal amount."],
          },
        },
        { status: 400 },
      );
  });
  render(<OnboardingFlow />);
  const user = await fillSetup();
  await user.click(screen.getByRole("button", { name: "Start my ledger" }));
  await waitFor(() =>
    expect(
      screen.getByRole("textbox", { name: "Account currency" }),
    ).toHaveFocus(),
  );
  expect(screen.getByRole("textbox", { name: "Display name" })).toHaveValue(
    "Sam",
  );
  expect(screen.getByRole("textbox", { name: "Account name" })).toHaveValue(
    "Everyday",
  );
  expect(screen.getByText("Currency is not supported.")).toBeInTheDocument();
  expect(
    screen.getByRole("textbox", { name: "Account currency" }),
  ).toHaveAttribute("aria-invalid", "true");
  expect(
    screen.getByRole("textbox", { name: "Home currency" }),
  ).toHaveAttribute("aria-invalid", "false");
  expect(
    screen.getByRole("textbox", { name: "Opening balance" }),
  ).toHaveAccessibleDescription(/Use a valid decimal amount\./);
});
it("keeps typed values after transport failure and lets the user retry", async () => {
  let fail = true;
  installLedgerApi(async (request) => {
    if (request.method === "PUT") {
      if (fail) throw new TypeError("network");
      return Response.json({
        ...profile,
        displayName: "Sam",
        homeCurrency: "THB",
        version: 2,
      });
    }
    if (request.method === "POST")
      return Response.json(account, { status: 201 });
  });
  render(<OnboardingFlow />);
  const user = await fillSetup();
  await user.click(screen.getByRole("button", { name: "Start my ledger" }));
  expect(await screen.findByRole("alert")).toHaveTextContent(/try again/i);
  expect(screen.getByRole("textbox", { name: "Home currency" })).toHaveValue(
    "THB",
  );
  fail = false;
  await user.click(screen.getByRole("button", { name: "Start my ledger" }));
  expect(
    await screen.findByRole("heading", { name: "Your ledger, Sam" }),
  ).toBeInTheDocument();
});
it("retries bootstrap and offers sign-in when the API session has expired", async () => {
  let status = 503;
  installLedgerApi(async (request) =>
    new URL(request.url).pathname === "/api/profile"
      ? Response.json({}, { status })
      : undefined,
  );
  render(<OnboardingFlow />);
  await userEvent.click(
    await screen.findByRole("button", { name: "Retry ledger" }),
  );
  expect(await screen.findByRole("alert")).toHaveTextContent(/try again/i);
  status = 401;
  await userEvent.click(screen.getByRole("button", { name: "Retry ledger" }));
  expect(
    await screen.findByRole("link", { name: "Sign in again" }),
  ).toHaveAttribute("href", "/auth/login");
});
it("loads completed profiles straight into the workspace and preserves separate currencies", async () => {
  installLedgerApi(async (request) => {
    const path = new URL(request.url).pathname;
    if (path === "/api/profile")
      return Response.json({
        ...profile,
        displayName: "Sam",
        homeCurrency: "THB",
      });
    if (path === "/api/accounts")
      return Response.json([
        account,
        {
          ...account,
          id: "account-2",
          name: "Travel",
          currency: "USD",
          openingBalance: "15.50",
        },
      ]);
  });
  render(<OnboardingFlow />);
  expect(
    await screen.findByRole("heading", { name: "Your ledger, Sam" }),
  ).toBeInTheDocument();
  expect(screen.getByText("USD 15.50")).toBeInTheDocument();
  expect(screen.getByText("THB 0")).toBeInTheDocument();
  expect(
    screen.queryByRole("button", { name: "Start my ledger" }),
  ).not.toBeInTheDocument();
});
