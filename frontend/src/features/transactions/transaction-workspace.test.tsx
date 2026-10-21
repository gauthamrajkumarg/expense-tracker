import { render, screen, waitFor, within, act } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import {
  account,
  category,
  transaction,
  installTransactions,
} from "./test-fixtures";
import { TransactionWorkspace } from "./transaction-workspace";
import type { NewTransaction } from "./types";
const recoveryStorageKey = "expense-tracker:pending-create:owner-a";
const retainedCreate: NewTransaction = {
  operationId: "a11c8a84-6b94-42ab-af58-415386b226cf",
  accountId: account.id,
  categoryId: category.id,
  transactionType: "expense",
  currency: "THB",
  amount: "12",
  occurredOn: "2026-10-10",
  merchant: "Corner cafe",
  note: "Retained lunch",
};
beforeEach(() => {
  window.history.replaceState(null, "", "/");
  sessionStorage.clear();
});
afterEach(() => vi.unstubAllGlobals());
it("displays authoritative summaries independently of pages and refreshes after deletion", async () => {
  let removed = false;
  installTransactions(async (request) => {
    if (request.method === "DELETE") {
      removed = true;
      return new Response(null, { status: 204 });
    }
    if (new URL(request.url).pathname === "/api/transactions/summary")
      return Response.json({
        accounts: [
          {
            accountId: account.id,
            name: account.name,
            currency: "THB",
            status: "active",
            income: "100",
            expense: removed ? "0" : "51",
            available: removed ? "100" : "49",
          },
        ],
      });
  });
  render(<TransactionWorkspace />);
  const summary = await screen.findByRole("region", {
    name: "Ledger summaries",
  });
  await waitFor(() =>
    expect(within(summary).getByText("THB 49")).toBeInTheDocument(),
  );
  await userEvent.click(
    within(await screen.findByRole("table")).getByRole("button", {
      name: /Delete/,
    }),
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Delete transaction" }),
  );
  await waitFor(() =>
    expect(within(summary).getAllByText(/THB 100/).length).toBeGreaterThan(0),
  );
  expect(within(summary).queryByText("THB 49")).not.toBeInTheDocument();
});
it("keeps archived reference labels in history and filters but excludes them from new writes", async () => {
  installTransactions(async (request) => {
    const url = new URL(request.url);
    if (url.pathname === "/api/accounts")
      return Response.json(
        url.searchParams.get("includeArchived") === "true"
          ? [{ ...account, status: "archived" }]
          : [],
      );
    if (url.pathname === "/api/categories")
      return Response.json(
        url.searchParams.get("includeArchived") === "true"
          ? [{ ...category, status: "archived" }]
          : [],
      );
  });
  render(<TransactionWorkspace />);
  const table = await screen.findByRole("table");
  expect(within(table).getByText(account.name)).toBeInTheDocument();
  expect(within(table).getByText(category.name)).toBeInTheDocument();
  await userEvent.click(
    screen.getByRole("button", { name: "Add transaction" }),
  );
  const dialog = screen.getByRole("dialog");
  expect(
    within(dialog).queryByRole("option", { name: /Everyday/ }),
  ).not.toBeInTheDocument();
  expect(
    within(dialog).queryByRole("option", { name: "Food" }),
  ).not.toBeInTheDocument();
});
it("serializes and resets search with pagination and provides a keyboard filter sheet", async () => {
  installTransactions();
  window.history.replaceState(null, "", "/?query=cafe&cursor=old");
  render(<TransactionWorkspace />);
  const search = await screen.findByRole("searchbox", {
    name: "Search merchant or note",
  });
  expect(search).toHaveValue("cafe");
  await userEvent.clear(search);
  await userEvent.type(search, "tea");
  expect(new URLSearchParams(window.location.search).get("query")).toBe("tea");
  expect(new URLSearchParams(window.location.search).has("cursor")).toBe(false);
  const trigger = screen.getByRole("button", { name: "Open filters" });
  await userEvent.click(trigger);
  const sheet = screen.getByRole("dialog", { name: "Filter transactions" });
  expect(sheet.contains(document.activeElement)).toBe(true);
  await userEvent.click(
    within(sheet).getByRole("button", { name: "Clear filters" }),
  );
  expect(new URLSearchParams(window.location.search).has("query")).toBe(false);
  await userEvent.keyboard("{Escape}");
  await waitFor(() => expect(trigger).toHaveFocus());
});
it("shows loading then equivalent semantic table/cards with separate currencies and non-color cues", async () => {
  installTransactions(async (request) =>
    new URL(request.url).pathname === "/api/transactions"
      ? Response.json({
          items: [
            transaction,
            {
              ...transaction,
              id: "usd-income",
              currency: "USD",
              transactionType: "income",
              amount: "25.01",
            },
          ],
          nextCursor: "page2",
        })
      : undefined,
  );
  render(<TransactionWorkspace />);
  expect(screen.getByRole("status")).toHaveTextContent(/Loading/);
  const table = await screen.findByRole("table", {
    name: "Transaction history",
  });
  expect(
    within(table).getByRole("columnheader", { name: "Original" }),
  ).toBeInTheDocument();
  expect(
    within(table).getByRole("columnheader", { name: "Normalized" }),
  ).toBeInTheDocument();
  expect(
    within(table).getByLabelText("Expense: THB 12345678901234567890.12"),
  ).toBeInTheDocument();
  expect(within(table).getByLabelText("Income: USD 25.01")).toBeInTheDocument();
  const cards = screen.getByRole("list", { name: "Transaction cards" });
  expect(within(cards).getAllByText(transaction.note!)).toHaveLength(2);
  expect(within(cards).getByLabelText("Income: USD 25.01")).toHaveTextContent(
    "+ USD 25.01",
  );
  expect(within(table).getAllByRole("button", { name: /Edit/ })).toHaveLength(
    2,
  );
  expect(within(cards).getAllByRole("button", { name: /Edit/ })).toHaveLength(
    2,
  );
  expect(screen.getByRole("button", { name: "Next page" })).toBeInTheDocument();
});

it("shows an old THB basis distinctly from current USD and offers confirmed recalculation", async () => {
  installTransactions(async (request) =>
    new URL(request.url).pathname === "/api/transactions"
      ? Response.json({
          items: [
            {
              ...transaction,
              normalization: {
                id: "snapshot",
                operationId: "operation",
                transactionVersion: 1,
                originalAmount: transaction.amount,
                sourceCurrency: "THB",
                normalizedAmount: "123.45",
                targetCurrency: "THB",
                rate: "1",
                provider: "Synthetic fixtures",
                dataSetVersion: "v1",
                effectiveDate: "2026-10-11",
                effectiveAt: null,
                retrievedAt: "2026-10-12T00:00:00Z",
                createdAt: "2026-10-12T00:00:00Z",
                roundingRule: "midpoint-to-even",
                scale: 2,
                status: "same_currency",
                reason: null,
                derivation: null,
                basisChanged: true,
                transactionVersionCurrent: true,
              },
            },
          ],
          nextCursor: null,
        })
      : undefined,
  );
  render(<TransactionWorkspace homeCurrency="USD" ownerId="owner-a" />);
  const table = await screen.findByRole("table", {
    name: "Transaction history",
  });
  expect(
    within(table).getByLabelText("Previous basis: THB 123.45"),
  ).toBeInTheDocument();
  expect(
    within(table).getByText(/Current home currency: USD/),
  ).toBeInTheDocument();
  expect(
    screen.getByRole("region", { name: "Recalculate normalized values" }),
  ).toBeInTheDocument();
});
it("retries an unavailable list and presents a useful empty state", async () => {
  let fail = true;
  installTransactions(async (request) => {
    if (new URL(request.url).pathname === "/api/transactions") {
      if (fail) throw new Error("offline");
      return Response.json({ items: [], nextCursor: null });
    }
  });
  render(<TransactionWorkspace />);
  await screen.findByRole("button", { name: "Retry transactions" });
  fail = false;
  await userEvent.click(
    screen.getByRole("button", { name: "Retry transactions" }),
  );
  expect(await screen.findByText(/No transactions/)).toBeInTheDocument();
});
it("opens editor, traps focus, closes with Escape and returns focus to its trigger", async () => {
  installTransactions();
  render(<TransactionWorkspace />);
  const trigger = await screen.findByRole("button", {
    name: "Add transaction",
  });
  await userEvent.click(trigger);
  const dialog = screen.getByRole("dialog", { name: "Add transaction" });
  expect(dialog.contains(document.activeElement)).toBe(true);
  await userEvent.keyboard("{Escape}");
  await waitFor(() => expect(trigger).toHaveFocus());
  expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
});
it("retries the exact keyed create after repeated lost responses and unlocks only on the authoritative result", async () => {
  const bodies: Record<string, unknown>[] = [];
  let confirmed = false;
  installTransactions(async (request) => {
    if (
      request.method === "POST" &&
      new URL(request.url).pathname === "/api/transactions"
    ) {
      bodies.push(await request.json());
      if (!confirmed) throw new Error("response lost");
      return Response.json(transaction, { status: 201 });
    }
    if (new URL(request.url).pathname === "/api/transactions")
      return Response.json({ items: [], nextCursor: null });
  });
  render(<TransactionWorkspace />);
  await waitFor(() =>
    expect(
      screen.getByRole("button", { name: "Add transaction" }),
    ).toBeEnabled(),
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Add transaction" }),
  );
  const dialog = screen.getByRole("dialog");
  await userEvent.selectOptions(
    within(dialog).getByRole("combobox", { name: "Account" }),
    account.id,
  );
  await userEvent.selectOptions(
    within(dialog).getByRole("combobox", { name: "Category" }),
    category.id,
  );
  await userEvent.type(
    within(dialog).getByRole("textbox", { name: "Amount" }),
    "12",
  );
  await userEvent.click(
    within(dialog).getByRole("button", { name: "Save transaction" }),
  );
  const recovery = await screen.findByRole("region", {
    name: "Recover uncertain save",
  });
  await waitFor(() =>
    expect(within(recovery).getByRole("heading")).toHaveFocus(),
  );
  expect(bodies).toHaveLength(1);
  expect(bodies[0].operationId).toEqual(expect.any(String));
  expect(
    screen.getByRole("button", { name: "Add transaction" }),
  ).toBeDisabled();
  expect(screen.getByRole("textbox", { name: "Quick Entry" })).toBeDisabled();
  expect(
    screen.queryByRole("button", { name: /allow a new transaction/ }),
  ).not.toBeInTheDocument();
  await userEvent.click(
    within(recovery).getByRole("button", { name: "Retry same save" }),
  );
  await waitFor(() => expect(bodies).toHaveLength(2));
  expect(bodies[1]).toEqual(bodies[0]);
  expect(
    screen.getByRole("button", { name: "Add transaction" }),
  ).toBeDisabled();
  confirmed = true;
  await userEvent.click(
    within(recovery).getByRole("button", { name: "Retry same save" }),
  );
  await screen.findByText("Transaction saved.");
  expect(bodies).toHaveLength(3);
  expect(bodies[2]).toEqual(bodies[0]);
  expect(
    screen.queryByRole("region", { name: "Recover uncertain save" }),
  ).not.toBeInTheDocument();
  expect(screen.getByRole("button", { name: "Add transaction" })).toBeEnabled();
  await userEvent.click(
    screen.getByRole("button", { name: "Add transaction" }),
  );
  const newDialog = screen.getByRole("dialog");
  await userEvent.selectOptions(
    within(newDialog).getByRole("combobox", { name: "Account" }),
    account.id,
  );
  await userEvent.selectOptions(
    within(newDialog).getByRole("combobox", { name: "Category" }),
    category.id,
  );
  await userEvent.type(
    within(newDialog).getByRole("textbox", { name: "Amount" }),
    "12",
  );
  await userEvent.click(
    within(newDialog).getByRole("button", { name: "Save transaction" }),
  );
  await waitFor(() => expect(bodies).toHaveLength(4));
  expect(bodies[3].operationId).not.toBe(bodies[0].operationId);
});
it("retains an unresolved request across remounts and isolates it by authenticated profile", async () => {
  const submitted: Record<string, unknown>[] = [];
  let confirm = false;
  installTransactions(async (request) => {
    if (request.method === "POST") {
      submitted.push(await request.json());
      if (!confirm) throw new Error("response lost");
      return Response.json(transaction, { status: 201 });
    }
  });
  const first = render(<TransactionWorkspace ownerId="owner-a" />);
  await screen.findByRole("table");
  await userEvent.click(
    screen.getByRole("button", { name: "Add transaction" }),
  );
  const form = screen.getByRole("dialog");
  await userEvent.selectOptions(
    within(form).getByRole("combobox", { name: "Account" }),
    account.id,
  );
  await userEvent.selectOptions(
    within(form).getByRole("combobox", { name: "Category" }),
    category.id,
  );
  await userEvent.type(
    within(form).getByRole("textbox", { name: "Amount" }),
    "12",
  );
  await userEvent.click(
    within(form).getByRole("button", { name: "Save transaction" }),
  );
  await screen.findByRole("region", { name: "Recover uncertain save" });
  first.unmount();
  const other = render(<TransactionWorkspace ownerId="owner-b" />);
  await screen.findByRole("table");
  expect(
    screen.queryByRole("region", { name: "Recover uncertain save" }),
  ).not.toBeInTheDocument();
  expect(screen.getByRole("button", { name: "Add transaction" })).toBeEnabled();
  other.unmount();
  const resumed = render(<TransactionWorkspace ownerId="owner-a" />);
  const recovery = await screen.findByRole("region", {
    name: "Recover uncertain save",
  });
  expect(
    screen.getByRole("button", { name: "Add transaction" }),
  ).toBeDisabled();
  expect(screen.getByRole("textbox", { name: "Quick Entry" })).toBeDisabled();
  confirm = true;
  await userEvent.click(
    within(recovery).getByRole("button", { name: "Retry same save" }),
  );
  await screen.findByText("Transaction saved.");
  expect(submitted[1]).toEqual(submitted[0]);
  resumed.unmount();
  render(<TransactionWorkspace ownerId="owner-a" />);
  await screen.findByRole("table");
  expect(
    screen.queryByRole("region", { name: "Recover uncertain save" }),
  ).not.toBeInTheDocument();
});
it.each([400, 404])(
  "reopens a restored create rejected with %s for correction using a fresh operation ID",
  async (status) => {
    const bodies: NewTransaction[] = [];
    let accountReads = 0;
    let categoryReads = 0;
    installTransactions(async (request) => {
      const path = new URL(request.url).pathname;
      if (path === "/api/accounts") accountReads++;
      if (path === "/api/categories") categoryReads++;
      if (request.method === "POST") {
        bodies.push(await request.json());
        return bodies.length === 1
          ? Response.json(
              {
                errors:
                  status === 400 ? { amount: ["Correct the amount."] } : {},
              },
              { status },
            )
          : Response.json(transaction, { status: 201 });
      }
    });
    sessionStorage.setItem(recoveryStorageKey, JSON.stringify(retainedCreate));
    const workspace = render(<TransactionWorkspace ownerId="owner-a" />);
    await screen.findByRole("table");
    const readsBeforeRetry = { accountReads, categoryReads };
    await userEvent.click(
      screen.getByRole("button", { name: "Retry same save" }),
    );
    const form = await screen.findByRole("dialog", { name: "Add transaction" });
    expect(sessionStorage.getItem(recoveryStorageKey)).toBeNull();
    expect(
      screen.queryByRole("region", { name: "Recover uncertain save" }),
    ).not.toBeInTheDocument();
    expect(within(form).getByRole("alert")).toHaveTextContent(
      /review|correct/i,
    );
    expect(within(form).getByRole("combobox", { name: "Type" })).toHaveValue(
      "expense",
    );
    expect(within(form).getByRole("textbox", { name: "Amount" })).toHaveValue(
      "12",
    );
    expect(within(form).getByRole("combobox", { name: "Account" })).toHaveValue(
      account.id,
    );
    expect(
      within(form).getByRole("combobox", { name: "Category" }),
    ).toHaveValue(category.id);
    expect(within(form).getByLabelText("Date")).toHaveValue("2026-10-10");
    expect(
      within(form).getByRole("textbox", { name: "Merchant (optional)" }),
    ).toHaveValue("Corner cafe");
    expect(
      within(form).getByRole("textbox", { name: "Note (optional)" }),
    ).toHaveValue("Retained lunch");
    if (status === 400)
      expect(within(form).getByText("Correct the amount.")).toBeInTheDocument();
    await waitFor(() => {
      expect(accountReads).toBeGreaterThan(readsBeforeRetry.accountReads);
      expect(categoryReads).toBeGreaterThan(readsBeforeRetry.categoryReads);
    });
    await userEvent.selectOptions(
      within(form).getByRole("combobox", { name: "Account" }),
      "usd",
    );
    await userEvent.click(
      within(form).getByRole("button", { name: "Save transaction" }),
    );
    await screen.findByText("Transaction saved.");
    expect(bodies[0]).toEqual(retainedCreate);
    expect(bodies[1]).toEqual({
      ...retainedCreate,
      operationId: expect.any(String),
      accountId: "usd",
      currency: "USD",
    });
    expect(bodies[1].operationId).not.toBe(retainedCreate.operationId);
    expect(
      screen.getByRole("button", { name: "Add transaction" }),
    ).toBeEnabled();
    expect(screen.getByRole("textbox", { name: "Quick Entry" })).toBeEnabled();
    workspace.unmount();
    render(<TransactionWorkspace ownerId="owner-a" />);
    await screen.findByRole("table");
    expect(
      screen.queryByRole("region", { name: "Recover uncertain save" }),
    ).not.toBeInTheDocument();
    expect(
      screen.getByRole("button", { name: "Add transaction" }),
    ).toBeEnabled();
  },
);
it.each([400, 404])(
  "clears a restored create rejected with %s after unmount so remount is unlocked",
  async (status) => {
    let rejectSave!: (response: Response) => void;
    installTransactions(async (request) => {
      if (request.method === "POST")
        return new Promise<Response>((resolve) => {
          rejectSave = resolve;
        });
    });
    sessionStorage.setItem(recoveryStorageKey, JSON.stringify(retainedCreate));
    const workspace = render(<TransactionWorkspace ownerId="owner-a" />);
    await screen.findByRole("table");
    await userEvent.click(
      screen.getByRole("button", { name: "Retry same save" }),
    );
    expect(
      screen.getByRole("button", { name: "Confirming save…" }),
    ).toBeDisabled();
    workspace.unmount();
    await act(async () => rejectSave(Response.json({}, { status })));
    await waitFor(() =>
      expect(sessionStorage.getItem(recoveryStorageKey)).toBeNull(),
    );
    render(<TransactionWorkspace ownerId="owner-a" />);
    await screen.findByRole("table");
    expect(
      screen.queryByRole("region", { name: "Recover uncertain save" }),
    ).not.toBeInTheDocument();
    expect(
      screen.getByRole("button", { name: "Add transaction" }),
    ).toBeEnabled();
    expect(screen.getByRole("textbox", { name: "Quick Entry" })).toBeEnabled();
  },
);
it.each(["network", 500, 409, "malformed success", 401] as const)(
  "retains the exact restored request and lock after %s, including remount",
  async (outcome) => {
    const bodies: NewTransaction[] = [];
    installTransactions(async (request) => {
      if (request.method === "POST") {
        bodies.push(await request.json());
        if (outcome === "network") throw new Error("response lost");
        return Response.json(
          {},
          { status: outcome === "malformed success" ? 201 : outcome },
        );
      }
    });
    const stored = JSON.stringify(retainedCreate);
    sessionStorage.setItem(recoveryStorageKey, stored);
    const workspace = render(<TransactionWorkspace ownerId="owner-a" />);
    await screen.findByRole("table");
    await userEvent.click(
      screen.getByRole("button", { name: "Retry same save" }),
    );
    await screen.findByText(/The save remains unresolved/);
    if (outcome === 401)
      expect(
        screen.getByRole("link", { name: "Sign in again" }),
      ).toHaveAttribute("href", "/auth/login");
    expect(sessionStorage.getItem(recoveryStorageKey)).toBe(stored);
    expect(
      screen.getByRole("button", { name: "Add transaction" }),
    ).toBeDisabled();
    expect(screen.getByRole("textbox", { name: "Quick Entry" })).toBeDisabled();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    workspace.unmount();
    render(<TransactionWorkspace ownerId="owner-a" />);
    await screen.findByRole("region", { name: "Recover uncertain save" });
    expect(
      screen.getByRole("button", { name: "Add transaction" }),
    ).toBeDisabled();
    await userEvent.click(
      screen.getByRole("button", { name: "Retry same save" }),
    );
    await screen.findByText(/The save remains unresolved/);
    expect(bodies).toEqual([retainedCreate, retainedCreate]);
    expect(sessionStorage.getItem(recoveryStorageKey)).toBe(stored);
  },
);
it("does not send a create when its recovery request cannot be retained", async () => {
  let creates = 0;
  installTransactions(async (request) => {
    if (request.method === "POST") creates++;
    return undefined;
  });
  render(<TransactionWorkspace ownerId="owner-a" />);
  await screen.findByRole("table");
  await userEvent.click(
    screen.getByRole("button", { name: "Add transaction" }),
  );
  const form = screen.getByRole("dialog");
  await userEvent.selectOptions(
    within(form).getByRole("combobox", { name: "Account" }),
    account.id,
  );
  await userEvent.selectOptions(
    within(form).getByRole("combobox", { name: "Category" }),
    category.id,
  );
  await userEvent.type(
    within(form).getByRole("textbox", { name: "Amount" }),
    "12",
  );
  const storage = vi
    .spyOn(Storage.prototype, "setItem")
    .mockImplementation(() => {
      throw new Error("Storage unavailable");
    });
  try {
    await userEvent.click(
      within(form).getByRole("button", { name: "Save transaction" }),
    );
    await screen.findByText(/No request was sent/);
    expect(creates).toBe(0);
  } finally {
    storage.mockRestore();
  }
});
it("requires delete confirmation, uses current version and restores focus after cancellation", async () => {
  let deleted = false;
  installTransactions(async (request) => {
    if (request.method === "DELETE") {
      expect(new URL(request.url).searchParams.get("version")).toBe("1");
      deleted = true;
      return new Response(null, { status: 204 });
    }
  });
  render(<TransactionWorkspace />);
  const table = await screen.findByRole("table");
  const trigger = within(table).getByRole("button", { name: /Delete/ });
  await userEvent.click(trigger);
  expect(deleted).toBe(false);
  await userEvent.click(
    screen.getByRole("button", { name: "Keep transaction" }),
  );
  await waitFor(() => expect(trigger).toHaveFocus());
  await userEvent.click(trigger);
  await userEvent.click(
    screen.getByRole("button", { name: "Delete transaction" }),
  );
  await waitFor(() => expect(deleted).toBe(true));
  expect(await screen.findByText("Transaction deleted.")).toBeInTheDocument();
});
it("reconciles history and summaries after an ambiguous delete", async () => {
  let deleteAttempted = false;
  let summaryReads = 0;
  installTransactions(async (request) => {
    const url = new URL(request.url);
    if (request.method === "DELETE") {
      deleteAttempted = true;
      return new Response(null, { status: 500 });
    }
    if (request.method === "GET" && url.pathname === "/api/transactions")
      return Response.json({
        items: deleteAttempted ? [] : [transaction],
        nextCursor: null,
      });
    if (
      request.method === "GET" &&
      url.pathname === `/api/transactions/${transaction.id}` &&
      deleteAttempted
    )
      return Response.json({}, { status: 404 });
    if (url.pathname === "/api/transactions/summary") {
      summaryReads++;
      return Response.json({ accounts: [] });
    }
  });
  render(<TransactionWorkspace />);
  const table = await screen.findByRole("table");
  await userEvent.click(within(table).getByRole("button", { name: /Delete/ }));
  await userEvent.click(
    screen.getByRole("button", { name: "Delete transaction" }),
  );
  expect(
    await screen.findByText(/Recent transactions reloaded/),
  ).toBeInTheDocument();
  expect(
    screen.queryByRole("dialog", { name: /Delete/ }),
  ).not.toBeInTheDocument();
  expect(await screen.findByText(/No transactions/)).toBeInTheDocument();
  await waitFor(() => expect(summaryReads).toBeGreaterThanOrEqual(2));
});
it("keeps an ambiguously deleted transaction open when its id still exists outside the refreshed page", async () => {
  let deleteAttempted = false;
  installTransactions(async (request) => {
    const url = new URL(request.url);
    if (request.method === "DELETE") {
      deleteAttempted = true;
      return new Response(null, { status: 500 });
    }
    if (
      deleteAttempted &&
      request.method === "GET" &&
      url.pathname === "/api/transactions"
    )
      return Response.json({ items: [], nextCursor: null });
    if (
      deleteAttempted &&
      request.method === "GET" &&
      url.pathname === `/api/transactions/${transaction.id}`
    )
      return Response.json({ ...transaction, version: 2 });
  });
  render(<TransactionWorkspace />);
  await userEvent.click(
    within(await screen.findByRole("table")).getByRole("button", {
      name: /Delete/,
    }),
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Delete transaction" }),
  );
  const dialog = await screen.findByRole("dialog", { name: /Delete/ });
  expect(within(dialog).getByText(/could not confirm/i)).toBeInTheDocument();
  expect(
    within(dialog).getByRole("button", { name: "Delete transaction" }),
  ).toBeEnabled();
});
it("keeps server filters and pagination in URL and restores them on browser navigation", async () => {
  const queries: string[] = [];
  installTransactions(async (request) => {
    if (new URL(request.url).pathname === "/api/transactions") {
      queries.push(new URL(request.url).search);
      return Response.json({ items: [transaction], nextCursor: "cursor + /" });
    }
  });
  window.history.replaceState(
    null,
    "",
    "/?currency=THB&from=2026-10-01&unrelated=keep",
  );
  render(<TransactionWorkspace />);
  await screen.findByRole("table");
  expect(screen.getByRole("combobox", { name: "Filter currency" })).toHaveValue(
    "THB",
  );
  await userEvent.selectOptions(
    screen.getByRole("combobox", { name: "Filter type" }),
    "income",
  );
  await waitFor(() =>
    expect(
      new URLSearchParams(window.location.search).get("transactionType"),
    ).toBe("income"),
  );
  await userEvent.click(
    await screen.findByRole("button", { name: "Next page" }),
  );
  await waitFor(() =>
    expect(new URLSearchParams(window.location.search).get("cursor")).toBe(
      "cursor + /",
    ),
  );
  expect(new URLSearchParams(window.location.search).get("unrelated")).toBe(
    "keep",
  );
  act(() => {
    window.history.replaceState(null, "", "/?accountId=usd");
    window.dispatchEvent(new PopStateEvent("popstate"));
  });
  await waitFor(() =>
    expect(
      screen.getByRole("combobox", { name: "Filter account" }),
    ).toHaveValue("usd"),
  );
  await waitFor(() => expect(queries.at(-1)).toContain("accountId=usd"));
  expect(queries.at(-1)).not.toContain("cursor");
});
it("ignores stale responses and aborts old requests after filter changes", async () => {
  let release: ((response: Response) => void) | undefined;
  let staleSignal: AbortSignal | undefined;
  installTransactions(async (request) => {
    if (new URL(request.url).pathname === "/api/transactions") {
      if (!new URL(request.url).searchParams.has("transactionType")) {
        staleSignal = request.signal;
        return new Promise<Response>((resolve) => {
          release = resolve;
        });
      }
      return Response.json({
        items: [{ ...transaction, note: "Newest result" }],
        nextCursor: null,
      });
    }
  });
  render(<TransactionWorkspace />);
  await userEvent.selectOptions(
    await screen.findByRole("combobox", { name: "Filter type" }),
    "income",
  );
  await screen.findAllByText("Newest result");
  expect(staleSignal?.aborted).toBe(true);
  await act(async () =>
    release?.(
      Response.json({
        items: [{ ...transaction, note: "Stale result" }],
        nextCursor: null,
      }),
    ),
  );
  expect(screen.queryByText("Stale result")).not.toBeInTheDocument();
});
it("refreshes selectable accounts/categories when the editor opens after reference data changes", async () => {
  let changed = false;
  installTransactions(async (request) => {
    if (changed && new URL(request.url).pathname === "/api/categories")
      return Response.json([
        {
          id: "fresh",
          name: "Fresh category",
          transactionType: "expense",
          status: "active",
          icon: null,
          colorToken: null,
          isSystemDefault: false,
          version: 1,
          createdAt: "2026-10-11T00:00:00Z",
          updatedAt: "2026-10-11T00:00:00Z",
        },
      ]);
  });
  render(<TransactionWorkspace />);
  await screen.findByRole("table");
  changed = true;
  await userEvent.click(
    screen.getByRole("button", { name: "Add transaction" }),
  );
  expect(
    await within(screen.getByRole("dialog")).findByRole("option", {
      name: "Fresh category",
    }),
  ).toBeInTheDocument();
});
it("returns focus to an available workspace control after successful edit refresh removes the row", async () => {
  let saved = false;
  let accountReads = 0;
  installTransactions(async (request) => {
    if (
      request.method === "GET" &&
      new URL(request.url).pathname === "/api/accounts"
    )
      accountReads++;
    if (request.method === "PATCH") {
      saved = true;
      return Response.json(transaction);
    }
    if (saved && new URL(request.url).pathname === "/api/transactions")
      return Response.json({ items: [], nextCursor: null });
  });
  render(<TransactionWorkspace />);
  const table = await screen.findByRole("table");
  await userEvent.click(within(table).getByRole("button", { name: /Edit/ }));
  await waitFor(() => expect(accountReads).toBeGreaterThanOrEqual(2));
  const accountReadsBeforeSave = accountReads;
  await userEvent.click(screen.getByRole("button", { name: "Save changes" }));
  await screen.findByText("Transaction saved.");
  await waitFor(() =>
    expect(accountReads).toBeGreaterThan(accountReadsBeforeSave),
  );
  await waitFor(() =>
    expect(
      screen.getByRole("button", { name: "Add transaction" }),
    ).toHaveFocus(),
  );
});
it("retains delete details after conflict and reloads current version before explicit retry", async () => {
  let fail = true;
  let sentVersion: string | null = null;
  installTransactions(async (request) => {
    if (request.method === "DELETE") {
      sentVersion = new URL(request.url).searchParams.get("version");
      return fail
        ? Response.json({}, { status: 409 })
        : new Response(null, { status: 204 });
    }
    if (new URL(request.url).pathname.endsWith(transaction.id))
      return Response.json({
        ...transaction,
        version: 3,
        note: "Changed elsewhere",
      });
  });
  render(<TransactionWorkspace />);
  const table = await screen.findByRole("table");
  await userEvent.click(within(table).getByRole("button", { name: /Delete/ }));
  await userEvent.click(
    screen.getByRole("button", { name: "Delete transaction" }),
  );
  expect(
    await screen.findByRole("button", { name: "Reload before deleting" }),
  ).toBeInTheDocument();
  expect(
    within(screen.getByRole("dialog")).getByText(transaction.note!),
  ).toBeInTheDocument();
  await userEvent.click(
    screen.getByRole("button", { name: "Reload before deleting" }),
  );
  await screen.findByText("Changed elsewhere");
  fail = false;
  await userEvent.click(
    screen.getByRole("button", { name: "Delete transaction" }),
  );
  await screen.findByText("Transaction deleted.");
  expect(sentVersion).toBe("3");
});
it.each(["Edit", "Delete"])(
  "falls back to Add transaction when browser navigation removes the open %s dialog's trigger",
  async (action) => {
    installTransactions(async (request) => {
      const url = new URL(request.url);
      if (
        url.pathname === "/api/transactions" &&
        url.searchParams.has("accountId")
      )
        return Response.json({ items: [], nextCursor: null });
    });
    render(<TransactionWorkspace />);
    const table = await screen.findByRole("table");
    const trigger = within(table).getByRole("button", {
      name: new RegExp(action),
    });
    const fallback = screen.getByRole("button", { name: "Add transaction" });
    await userEvent.click(trigger);
    act(() => {
      window.history.replaceState(null, "", "/?accountId=usd");
      window.dispatchEvent(new PopStateEvent("popstate"));
    });
    await waitFor(() => expect(trigger).not.toBeInTheDocument());
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    await userEvent.keyboard("{Escape}");
    await waitFor(() => expect(fallback).toHaveFocus());
  },
);
it.each([
  {
    label: "hidden ancestor",
    hide: (element: HTMLElement) => {
      element.hidden = true;
    },
  },
  {
    label: "display-none ancestor",
    hide: (element: HTMLElement) => {
      element.style.display = "none";
    },
  },
  {
    label: "visibility-hidden ancestor",
    hide: (element: HTMLElement) => {
      element.style.visibility = "hidden";
    },
  },
])(
  "falls back to Add transaction when the original action has a $label",
  async ({ hide }) => {
    installTransactions();
    render(<TransactionWorkspace />);
    const table = await screen.findByRole("table");
    const trigger = within(table).getByRole("button", { name: /Edit/ });
    const fallback = screen.getByRole("button", { name: "Add transaction" });
    await userEvent.click(trigger);
    // Model a surface becoming hidden; actual breakpoint/reflow proof belongs to Task 7.
    act(() => hide(table));
    expect(trigger.isConnected).toBe(true);
    await userEvent.click(screen.getByRole("button", { name: "Close editor" }));
    await waitFor(() => expect(fallback).toHaveFocus());
  },
);
