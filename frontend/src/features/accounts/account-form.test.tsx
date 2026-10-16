import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, expect, it, vi } from "vitest";
import { account, installLedgerApi } from "@/test/ledger-api";
import { AccountForm } from "./account-form";
afterEach(() => vi.unstubAllGlobals());
it.each([
  {
    label: "actual backend homeCurrency key",
    currencyErrors: undefined,
    description: /Currency is not supported\./,
  },
  {
    label: "existing currency messages too",
    currencyErrors: ["Choose the account currency."],
    description: /Choose the account currency\. Currency is not supported\./,
  },
])(
  "maps account currency errors while preserving messages and other errors: $label",
  async ({ currencyErrors, description }) => {
    installLedgerApi(async (request) =>
      request.method === "POST"
        ? Response.json(
            {
              errors: {
                homeCurrency: ["Currency is not supported."],
                ...(currencyErrors ? { currency: currencyErrors } : {}),
                openingBalance: ["Use a valid decimal amount."],
              },
            },
            { status: 400 },
          )
        : undefined,
    );
    render(<AccountForm initialCurrency="XYZ" onCreated={() => undefined} />);
    await userEvent.type(
      screen.getByRole("textbox", { name: "Account name" }),
      "Everyday",
    );
    await userEvent.click(screen.getByRole("button", { name: "Add account" }));
    const currency = screen.getByRole("textbox", { name: "Account currency" });
    await waitFor(() => expect(currency).toHaveFocus());
    expect(currency).toHaveValue("XYZ");
    expect(currency).toHaveAttribute("aria-invalid", "true");
    expect(currency).toHaveAccessibleDescription(description);
    expect(
      screen.getByRole("textbox", { name: "Opening balance" }),
    ).toHaveAccessibleDescription(/Use a valid decimal amount\./);
    expect(screen.getByRole("textbox", { name: "Account name" })).toHaveValue(
      "Everyday",
    );
  },
);
it("reloads conflicting accounts without discarding the current creation draft", async () => {
  installLedgerApi(async (request) => {
    if (request.method === "POST") return Response.json({}, { status: 409 });
    const url = new URL(request.url);
    if (url.pathname === "/api/accounts") {
      expect(url.searchParams.get("includeArchived")).toBe("true");
      return Response.json([
        account,
        { ...account, id: "archived", name: "Old account", status: "archived" },
      ]);
    }
  });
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
  expect(latest).toEqual(["Everyday", "Old account"]);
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
