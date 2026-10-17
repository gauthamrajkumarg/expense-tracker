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
beforeEach(() => window.history.replaceState(null, "", "/"));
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
    within(table).getByRole("columnheader", { name: "Amount" }),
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
it("reviews every scoped page for a backdated create before explicitly allowing another create", async () => {
  let createAttempted = false;
  let failNextPage = true;
  let summaryReads = 0;
  const transactionQueries: string[] = [];
  installTransactions(async (request) => {
    const url = new URL(request.url);
    if (request.method === "POST" && url.pathname === "/api/transactions") {
      createAttempted = true;
      throw new Error("response lost");
    }
    if (request.method === "GET" && url.pathname === "/api/transactions") {
      transactionQueries.push(url.search);
      if (createAttempted && url.searchParams.has("from")) {
        if (url.searchParams.has("cursor") && failNextPage) {
          failNextPage = false;
          throw new Error("next page unavailable");
        }
        return Response.json({
          items: url.searchParams.has("cursor")
            ? [{ ...transaction, note: "Possibly saved transaction" }]
            : [{ ...transaction, id: "other", note: "Earlier review page" }],
          nextCursor: url.searchParams.has("cursor") ? null : "older-page",
        });
      }
    }
    if (url.pathname === "/api/transactions/summary") {
      summaryReads++;
      return Response.json({ accounts: [] });
    }
  });
  window.history.replaceState(null, "", "/?query=old-filter");
  render(<TransactionWorkspace />);
  await screen.findByRole("table");
  await userEvent.click(
    screen.getByRole("button", { name: "Add transaction" }),
  );
  const dialog = screen.getByRole("dialog", { name: "Add transaction" });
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
  await userEvent.clear(within(dialog).getByLabelText("Date"));
  await userEvent.type(within(dialog).getByLabelText("Date"), "2020-01-05");
  await userEvent.click(
    within(dialog).getByRole("button", { name: "Save transaction" }),
  );
  const review = await screen.findByRole("region", {
    name: "Review uncertain save",
  });
  await within(review).findByText("Earlier review page");
  await waitFor(() =>
    expect(
      within(review).getByRole("heading", { name: "Review uncertain save" }),
    ).toHaveFocus(),
  );
  const scoped = new URLSearchParams(
    transactionQueries.find((query) => query.includes("from=")),
  );
  expect(Object.fromEntries(scoped)).toEqual({
    accountId: account.id,
    from: "2020-01-05",
    to: "2020-01-05",
    limit: "50",
  });
  expect(window.location.search).toBe("?query=old-filter");
  expect(
    screen.getByRole("button", { name: "Add transaction" }),
  ).toBeDisabled();
  expect(screen.getByRole("button", { name: "Review entry" })).toBeDisabled();
  const acknowledge = within(review).getByRole("button", {
    name: "I reviewed all pages; allow a new transaction",
  });
  expect(acknowledge).toBeDisabled();
  await userEvent.click(
    within(review).getByRole("button", { name: "Next review page" }),
  );
  await within(review).findByRole("button", { name: "Retry save review" });
  expect(acknowledge).toBeDisabled();
  expect(
    screen.getByRole("button", { name: "Add transaction" }),
  ).toBeDisabled();
  await userEvent.click(
    within(review).getByRole("button", { name: "Retry save review" }),
  );
  await within(review).findByText("Possibly saved transaction");
  const nextQuery = new URLSearchParams(
    transactionQueries.find((query) => query.includes("cursor=older-page")),
  );
  expect(Object.fromEntries(nextQuery)).toEqual({
    accountId: account.id,
    from: "2020-01-05",
    to: "2020-01-05",
    limit: "50",
    cursor: "older-page",
  });
  expect(
    screen.getByRole("button", { name: "Add transaction" }),
  ).toBeDisabled();
  await userEvent.click(acknowledge);
  expect(
    screen.queryByRole("region", { name: "Review uncertain save" }),
  ).not.toBeInTheDocument();
  expect(screen.getByRole("button", { name: "Add transaction" })).toBeEnabled();
  await waitFor(() => expect(summaryReads).toBeGreaterThanOrEqual(2));
});
it("keeps both create entry points blocked after a failed lookup until successful review and acknowledgment", async () => {
  let attempted = false;
  let failReview = true;
  let creates = 0;
  installTransactions(async (request) => {
    const url = new URL(request.url);
    if (request.method === "POST") {
      attempted = true;
      creates++;
      throw new Error("response lost");
    }
    if (
      attempted &&
      url.pathname === "/api/transactions" &&
      url.searchParams.has("from")
    ) {
      if (failReview) throw new Error("lookup offline");
      return Response.json({ items: [], nextCursor: null });
    }
  });
  render(<TransactionWorkspace />);
  await screen.findByRole("table");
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
  const retry = await screen.findByRole("button", {
    name: "Retry save review",
  });
  expect(
    screen.getByRole("button", { name: "Add transaction" }),
  ).toBeDisabled();
  expect(screen.getByRole("textbox", { name: "Quick Entry" })).toBeDisabled();
  expect(
    screen.getByRole("button", {
      name: "I reviewed all pages; allow a new transaction",
    }),
  ).toBeDisabled();
  failReview = false;
  await userEvent.click(retry);
  await screen.findByText("No transactions found for this account and date.");
  expect(
    screen.getByRole("button", { name: "Add transaction" }),
  ).toBeDisabled();
  await userEvent.click(
    screen.getByRole("button", {
      name: "I reviewed all pages; allow a new transaction",
    }),
  );
  expect(screen.getByRole("button", { name: "Add transaction" })).toBeEnabled();
  expect(creates).toBe(1);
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
