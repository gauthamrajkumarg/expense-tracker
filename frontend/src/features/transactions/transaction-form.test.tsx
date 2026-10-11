import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, expect, it, vi } from "vitest";
import {
  account,
  category,
  transaction,
  installTransactions,
} from "./test-fixtures";
import { TransactionForm } from "./transaction-form";
afterEach(() => vi.unstubAllGlobals());
it("derives currency from account and exposes only categories compatible with type", async () => {
  let body: unknown;
  installTransactions(async (request) => {
    if (request.method === "POST") {
      body = await request.json();
      return Response.json(transaction, { status: 201 });
    }
  });
  const saved: string[] = [];
  render(
    <TransactionForm mode="create" onSaved={(value) => saved.push(value.id)} />,
  );
  const accounts = await screen.findByRole("combobox", { name: "Account" });
  expect(
    screen.queryByRole("combobox", { name: /currency/i }),
  ).not.toBeInTheDocument();
  expect(
    screen.queryByRole("textbox", { name: /currency/i }),
  ).not.toBeInTheDocument();
  await userEvent.selectOptions(accounts, "usd");
  expect(screen.getByText("Account currency: USD")).toBeInTheDocument();
  expect(
    screen.queryByRole("option", { name: "Salary" }),
  ).not.toBeInTheDocument();
  await userEvent.selectOptions(
    screen.getByRole("combobox", { name: "Type" }),
    "income",
  );
  expect(
    screen.queryByRole("option", { name: "Food" }),
  ).not.toBeInTheDocument();
  await userEvent.selectOptions(
    screen.getByRole("combobox", { name: "Category" }),
    "salary",
  );
  await userEvent.type(screen.getByRole("textbox", { name: "Amount" }), "0.01");
  await userEvent.click(
    screen.getByRole("button", { name: "Save transaction" }),
  );
  await waitFor(() => expect(saved).toEqual([transaction.id]));
  expect(body).toMatchObject({
    accountId: "usd",
    categoryId: "salary",
    transactionType: "income",
    amount: "0.01",
    currency: "USD",
  });
});
it.each([400, 409, 0])(
  "retains every draft value after failure %s and focuses server-invalid amount",
  async (status) => {
    let fail = true;
    let version: unknown;
    installTransactions(async (request) => {
      if (request.method === "PATCH") {
        version = (await request.json()).version;
        if (fail) {
          if (!status) throw new Error("offline");
          return Response.json(
            {
              errors:
                status === 400 ? { amount: ["Must be positive."] } : undefined,
            },
            { status },
          );
        }
        return Response.json(transaction);
      }
      if (
        request.method === "GET" &&
        new URL(request.url).pathname.endsWith(transaction.id)
      )
        return Response.json({ ...transaction, version: 2 });
    });
    const saved: string[] = [];
    render(
      <TransactionForm
        mode="edit"
        initialDraft={transaction}
        onSaved={(value) => saved.push(value.id)}
      />,
    );
    await screen.findByRole("combobox", { name: "Account" });
    const amount = screen.getByRole("textbox", { name: "Amount" });
    await userEvent.clear(amount);
    await userEvent.type(amount, "42.17");
    await userEvent.clear(
      screen.getByRole("textbox", { name: "Note (optional)" }),
    );
    await userEvent.type(
      screen.getByRole("textbox", { name: "Note (optional)" }),
      "Unsaved note",
    );
    await userEvent.click(screen.getByRole("button", { name: "Save changes" }));
    await screen.findByRole("alert");
    expect(amount).toHaveValue("42.17");
    expect(
      screen.getByRole("textbox", { name: "Note (optional)" }),
    ).toHaveValue("Unsaved note");
    expect(screen.getByRole("combobox", { name: "Account" })).toHaveValue(
      account.id,
    );
    expect(screen.getByRole("combobox", { name: "Category" })).toHaveValue(
      category.id,
    );
    expect(screen.getByLabelText("Date")).toHaveValue("2026-10-11");
    if (status === 400) expect(amount).toHaveFocus();
    if (status === 409) {
      await userEvent.click(
        screen.getByRole("button", { name: "Reload latest version" }),
      );
      await screen.findByText(/Latest version loaded/);
      expect(amount).toHaveValue("42.17");
    }
    fail = false;
    await userEvent.click(screen.getByRole("button", { name: "Save changes" }));
    await waitFor(() => expect(saved).toEqual([transaction.id]));
    expect(version).toBe(status === 409 ? 2 : 1);
  },
);
it("focuses the first missing field without sending an incomplete draft", async () => {
  let sent = false;
  installTransactions(async (request) => {
    if (request.method === "POST") sent = true;
    return undefined;
  });
  render(<TransactionForm mode="create" onSaved={() => undefined} />);
  await screen.findByRole("combobox", { name: "Account" });
  await userEvent.click(
    screen.getByRole("button", { name: "Save transaction" }),
  );
  expect(screen.getByRole("textbox", { name: "Amount" })).toHaveFocus();
  expect(sent).toBe(false);
});
it("uses the new account currency when moving an existing transaction", async () => {
  let currency: unknown;
  installTransactions(async (request) => {
    if (request.method === "PATCH") {
      currency = (await request.json()).currency;
      return Response.json({
        ...transaction,
        accountId: "usd",
        currency: "USD",
      });
    }
  });
  render(
    <TransactionForm
      mode="edit"
      initialDraft={transaction}
      onSaved={() => undefined}
    />,
  );
  await userEvent.selectOptions(
    await screen.findByRole("combobox", { name: "Account" }),
    "usd",
  );
  await userEvent.click(screen.getByRole("button", { name: "Save changes" }));
  await waitFor(() => expect(currency).toBe("USD"));
});
it("focuses a server-invalid note and retains the capture currency hint for server consistency checking", async () => {
  let body: unknown;
  installTransactions(async (request) => {
    if (request.method === "POST") {
      body = await request.json();
      return Response.json(
        { errors: { note: ["Note is too long."] } },
        { status: 400 },
      );
    }
  });
  render(
    <TransactionForm
      mode="create"
      initialDraft={{ ...transaction, currency: "USD" }}
      onSaved={() => undefined}
    />,
  );
  await screen.findByRole("combobox", { name: "Account" });
  await userEvent.click(
    screen.getByRole("button", { name: "Save transaction" }),
  );
  await waitFor(() =>
    expect(
      screen.getByRole("textbox", { name: "Note (optional)" }),
    ).toHaveFocus(),
  );
  expect(body).toMatchObject({ currency: "USD", accountId: account.id });
});
