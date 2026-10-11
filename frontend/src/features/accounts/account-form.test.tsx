import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, expect, it, vi } from "vitest";
import { account, installLedgerApi } from "@/test/ledger-api";
import { AccountForm } from "./account-form";
afterEach(() => vi.unstubAllGlobals());
it("reloads conflicting accounts without discarding the current creation draft", async () => {
  installLedgerApi(async (request) =>
    request.method === "POST"
      ? Response.json({}, { status: 409 })
      : new URL(request.url).pathname === "/api/accounts"
        ? Response.json([account])
        : undefined,
  );
  const latest: string[] = [];
  render(
    <AccountForm
      initialCurrency="THB"
      onCreated={() => undefined}
      onReloaded={(accounts) =>
        latest.push(...accounts.map((item) => item.name))
      }
    />,
  );
  await userEvent.type(
    screen.getByRole("textbox", { name: "Account name" }),
    "Everyday",
  );
  await userEvent.click(screen.getByRole("button", { name: "Add account" }));
  await userEvent.click(
    await screen.findByRole("button", { name: "Reload accounts" }),
  );
  expect(screen.getByRole("textbox", { name: "Account name" })).toHaveValue(
    "Everyday",
  );
  expect(latest).toEqual(["Everyday"]);
  expect(screen.getByRole("status")).toHaveTextContent(/review/i);
});
it("keeps account currency explicit and retains server-invalid values before successful creation", async () => {
  let fail = true;
  installLedgerApi(async (request) =>
    request.method === "POST"
      ? fail
        ? Response.json(
            { errors: { openingBalance: ["Use a valid decimal amount."] } },
            { status: 400 },
          )
        : Response.json(account, { status: 201 })
      : undefined,
  );
  const created: string[] = [];
  render(
    <AccountForm
      initialCurrency="THB"
      onCreated={(value) => created.push(value.name)}
    />,
  );
  await userEvent.type(
    screen.getByRole("textbox", { name: "Account name" }),
    "Everyday",
  );
  await userEvent.click(screen.getByRole("button", { name: "Add account" }));
  await waitFor(() =>
    expect(
      screen.getByRole("textbox", { name: "Opening balance" }),
    ).toHaveFocus(),
  );
  expect(screen.getByRole("textbox", { name: "Account name" })).toHaveValue(
    "Everyday",
  );
  fail = false;
  await userEvent.click(screen.getByRole("button", { name: "Add account" }));
  expect(await screen.findByRole("status")).toHaveTextContent("Account added.");
  expect(created).toEqual(["Everyday"]);
});
