import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, expect, it, vi } from "vitest";
import {
  account,
  category,
  salary,
  transaction,
  usd,
  installTransactions,
} from "./test-fixtures";
import { TransactionForm } from "./transaction-form";
afterEach(() => vi.unstubAllGlobals());
it("assigns a UUID to a create submission and gives an explicit new draft a new UUID", async () => {
  const bodies: Record<string, unknown>[] = [];
  installTransactions(async (request) => {
    if (request.method === "POST") {
      bodies.push(await request.json());
      return Response.json(transaction, { status: 201 });
    }
  });
  const { unmount } = render(
    <TransactionForm
      mode="create"
      initialDraft={transaction}
      onSaved={() => undefined}
    />,
  );
  await screen.findByRole("combobox", { name: "Account" });
  await userEvent.click(
    screen.getByRole("button", { name: "Save transaction" }),
  );
  await waitFor(() => expect(bodies).toHaveLength(1));
  expect(bodies[0].operationId).toMatch(
    /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/,
  );
  unmount();
  render(
    <TransactionForm
      mode="create"
      initialDraft={transaction}
      onSaved={() => undefined}
    />,
  );
  await screen.findByRole("combobox", { name: "Account" });
  await userEvent.click(
    screen.getByRole("button", { name: "Save transaction" }),
  );
  await waitFor(() => expect(bodies).toHaveLength(2));
  expect(bodies[1].operationId).not.toBe(bodies[0].operationId);
});
it("merges only dirty fields onto concurrent server changes and shows the latest record", async () => {
  let fail = true;
  let sent: unknown;
  const latest = {
    ...transaction,
    accountId: "usd",
    categoryId: "salary",
    transactionType: "income",
    amount: "88.25",
    currency: "USD",
    occurredOn: "2026-10-10",
    version: 3,
  };
  installTransactions(async (request) => {
    if (request.method === "PATCH") {
      sent = await request.json();
      return fail ? Response.json({}, { status: 409 }) : Response.json(latest);
    }
    if (new URL(request.url).pathname.endsWith(transaction.id))
      return Response.json(latest);
    if (new URL(request.url).pathname === "/api/accounts")
      return Response.json([account, usd]);
    if (new URL(request.url).pathname === "/api/categories")
      return Response.json([category, salary]);
  });
  render(
    <TransactionForm
      mode="edit"
      initialDraft={transaction}
      accounts={[account]}
      categories={[category]}
      onSaved={() => undefined}
    />,
  );
  const note = await screen.findByRole("textbox", { name: "Note (optional)" });
  await userEvent.clear(note);
  await userEvent.type(note, "My draft note");
  await userEvent.click(screen.getByRole("button", { name: "Save changes" }));
  await userEvent.click(
    await screen.findByRole("button", { name: "Reload latest version" }),
  );
  expect(
    await screen.findByRole("region", { name: "Latest server values" }),
  ).toHaveTextContent("88.25");
  expect(screen.getByRole("textbox", { name: "Amount" })).toHaveValue("88.25");
  expect(screen.getByRole("combobox", { name: "Account" })).toHaveValue(usd.id);
  expect(screen.getByRole("combobox", { name: "Category" })).toHaveValue(
    salary.id,
  );
  expect(note).toHaveValue("My draft note");
  fail = false;
  await userEvent.click(screen.getByRole("button", { name: "Save changes" }));
  await waitFor(() =>
    expect(sent).toMatchObject({
      accountId: "usd",
      categoryId: "salary",
      transactionType: "income",
      amount: "88.25",
      currency: "USD",
      occurredOn: "2026-10-10",
      version: 3,
      note: "My draft note",
    }),
  );
});
it("sends merchant and note independently", async () => {
  let sent: unknown;
  installTransactions(async (request) => {
    if (request.method === "POST") {
      sent = await request.json();
      return Response.json(transaction, { status: 201 });
    }
  });
  render(
    <TransactionForm
      mode="create"
      initialDraft={transaction}
      onSaved={() => undefined}
    />,
  );
  await userEvent.type(
    await screen.findByRole("textbox", { name: "Merchant (optional)" }),
    "Cafe North",
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Save transaction" }),
  );
  await waitFor(() =>
    expect(sent).toMatchObject({
      merchant: "Cafe North",
      note: transaction.note,
    }),
  );
});
it("keeps a create blocked after reconciliation and passes the submitted draft", async () => {
  let releaseReconciliation!: () => void;
  const reconciliation = new Promise<void>((resolve) => {
    releaseReconciliation = resolve;
  });
  const onAmbiguousCreate = vi.fn(() => reconciliation);
  installTransactions(async (request) => {
    if (request.method === "POST") throw new Error("connection lost");
    return undefined;
  });
  render(
    <TransactionForm
      mode="create"
      initialDraft={transaction}
      onSaved={() => undefined}
      onAmbiguousCreate={onAmbiguousCreate}
    />,
  );
  await screen.findByRole("combobox", { name: "Account" });
  await userEvent.click(
    screen.getByRole("button", { name: "Save transaction" }),
  );
  await waitFor(() => expect(onAmbiguousCreate).toHaveBeenCalledOnce());
  expect(onAmbiguousCreate).toHaveBeenCalledWith({
    operationId: expect.any(String),
    accountId: account.id,
    categoryId: category.id,
    transactionType: "expense",
    amount: transaction.amount,
    occurredOn: "2026-10-11",
    currency: "THB",
    merchant: "",
    note: transaction.note,
  });
  expect(screen.getByRole("button", { name: "Saving…" })).toBeDisabled();
  expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  releaseReconciliation();
  expect(
    await screen.findByText(
      /could not confirm whether this transaction was saved/i,
    ),
  ).toBeInTheDocument();
  expect(
    screen.getByRole("button", { name: "Save transaction" }),
  ).toBeDisabled();
});
it("retains the unresolved create lock when the recovery lookup rejects", async () => {
  let creates = 0;
  installTransactions(async (request) => {
    if (request.method === "POST") {
      creates++;
      throw new Error("connection lost");
    }
    return undefined;
  });
  render(
    <TransactionForm
      mode="create"
      initialDraft={transaction}
      onSaved={() => undefined}
      onAmbiguousCreate={() => Promise.reject(new Error("lookup failed"))}
    />,
  );
  await screen.findByRole("combobox", { name: "Account" });
  await userEvent.click(
    screen.getByRole("button", { name: "Save transaction" }),
  );
  await screen.findByRole("alert");
  expect(
    screen.getByRole("button", { name: "Save transaction" }),
  ).toBeDisabled();
  await userEvent.click(
    screen.getByRole("button", { name: "Save transaction" }),
  );
  expect(creates).toBe(1);
});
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
