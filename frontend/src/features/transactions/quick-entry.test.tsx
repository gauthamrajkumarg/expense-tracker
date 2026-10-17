import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import type { components } from "@/lib/api/generated/schema";
import {
  account,
  category,
  installTransactions,
  transaction,
} from "./test-fixtures";
import { TransactionWorkspace } from "./transaction-workspace";

type Draft = components["schemas"]["TransactionDraft"];
const explicit = (value: string) => ({
  value,
  source: "explicit",
  confidence: "high",
  warning: null,
});
const unresolved = {
  value: null,
  source: "unresolved",
  confidence: "none",
  warning: "Choose a value.",
};
const draft: Draft = {
  amount: explicit("12.5"),
  currency: {
    value: "THB",
    source: "default",
    confidence: "low",
    warning: "Verify home currency.",
  },
  transactionType: explicit("expense"),
  occurredOn: explicit("2026-10-06"),
  accountId: {
    ...explicit(account.id),
    source: "rule",
    confidence: "medium",
    warning: "Verify account.",
  },
  categoryId: {
    ...explicit(category.id),
    source: "history",
    confidence: "medium",
    warning: "Verify category.",
  },
  merchant: explicit("Cafe"),
  requiresReview: true,
  unsupported: false,
  warnings: ["Review every field. Nothing is saved until you confirm."],
};
beforeEach(() => window.history.replaceState(null, "", "/"));
afterEach(() => vi.unstubAllGlobals());

it("keeps manual entry usable while interpretation is pending and does not open a late competing preview", async () => {
  let release: ((response: Response) => void) | undefined;
  installTransactions(async (request) => {
    if (new URL(request.url).pathname.endsWith("/interpret"))
      return new Promise<Response>((resolve) => {
        release = resolve;
      });
  });
  render(<TransactionWorkspace />);
  await screen.findByRole("table");
  await userEvent.type(
    screen.getByRole("textbox", { name: "Quick Entry" }),
    "spent 12 THB",
  );
  await userEvent.click(screen.getByRole("button", { name: "Review entry" }));
  await userEvent.click(
    screen.getByRole("button", { name: "Add transaction" }),
  );
  await act(async () => {
    release?.(Response.json(draft));
  });
  expect(
    screen.getByRole("dialog", { name: "Add transaction" }),
  ).toBeInTheDocument();
  expect(
    screen.queryByRole("dialog", { name: "Review Quick Entry" }),
  ).not.toBeInTheDocument();
  await userEvent.keyboard("{Escape}");
  expect(screen.getByRole("textbox", { name: "Quick Entry" })).toHaveValue(
    "spent 12 THB",
  );
  await waitFor(() =>
    expect(screen.getByRole("button", { name: "Review entry" })).toBeEnabled(),
  );
});

it("recovers the exact edited keyed Quick Entry draft after an uncertain save", async () => {
  let creates = 0;
  const submitted: Record<string, unknown>[] = [];
  installTransactions(async (request) => {
    const url = new URL(request.url);
    if (url.pathname.endsWith("/interpret")) return Response.json(draft);
    if (request.method === "POST") {
      creates++;
      submitted.push(await request.json());
      if (creates === 1) throw new Error("response lost");
      return Response.json(transaction, { status: 201 });
    }
  });
  render(<TransactionWorkspace />);
  await screen.findByRole("table");
  const input = screen.getByRole("textbox", { name: "Quick Entry" });
  await userEvent.type(input, "spent 12 THB");
  await userEvent.click(screen.getByRole("button", { name: "Review entry" }));
  const preview = await screen.findByRole("dialog", {
    name: "Review Quick Entry",
  });
  await userEvent.selectOptions(
    await within(preview).findByRole("combobox", { name: "Account" }),
    "usd",
  );
  await userEvent.clear(within(preview).getByLabelText("Date"));
  await userEvent.type(within(preview).getByLabelText("Date"), "2021-02-03");
  await userEvent.click(
    within(preview).getByRole("button", {
      name: "Confirm and save transaction",
    }),
  );
  const review = await screen.findByRole("region", {
    name: "Recover uncertain save",
  });
  await waitFor(() =>
    expect(
      within(review).getByRole("heading", { name: "Recover uncertain save" }),
    ).toHaveFocus(),
  );
  expect(submitted[0]).toMatchObject({
    operationId: expect.any(String),
    accountId: "usd",
    currency: "USD",
    occurredOn: "2021-02-03",
  });
  expect(review).toHaveTextContent("USD 12.5");
  expect(input).toHaveValue("spent 12 THB");
  expect(input).toBeDisabled();
  expect(
    screen.getByRole("button", { name: "Add transaction" }),
  ).toBeDisabled();
  await userEvent.keyboard("{Escape}");
  expect(screen.getByRole("button", { name: "Review entry" })).toBeDisabled();
  expect(creates).toBe(1);
  await userEvent.click(
    within(review).getByRole("button", { name: "Retry same save" }),
  );
  await screen.findByText("Transaction saved.");
  expect(submitted[1]).toEqual(submitted[0]);
  expect(screen.getByRole("button", { name: "Add transaction" })).toBeEnabled();
});

it("focuses Quick Entry with Alt+Q, prefills editable review, and creates exactly once only after explicit confirmation", async () => {
  let creates = 0;
  let savedBody: unknown;
  let interpretedBody: unknown;
  installTransactions(async (request) => {
    if (new URL(request.url).pathname.endsWith("/interpret")) {
      interpretedBody = await request.json();
      return Response.json(draft);
    }
    if (request.method === "POST") {
      creates++;
      savedBody = await request.json();
      return Response.json(transaction, { status: 201 });
    }
  });
  render(<TransactionWorkspace />);
  await screen.findByRole("table");
  await userEvent.keyboard("{Alt>}q{/Alt}");
  const input = screen.getByRole("textbox", { name: "Quick Entry" });
  expect(input).toHaveFocus();
  await userEvent.type(input, "spent 12,50 at Cafe");
  await userEvent.keyboard("{Enter}");
  const preview = await screen.findByRole("dialog", {
    name: "Review Quick Entry",
  });
  expect(interpretedBody).toEqual({
    text: "spent 12,50 at Cafe",
    localDate: expect.stringMatching(/^\d{4}-\d{2}-\d{2}$/),
  });
  expect(creates).toBe(0);
  expect(
    within(preview).getByText(/Currency: default · low confidence/),
  ).toBeInTheDocument();
  expect(
    within(preview).getByText(/Category: history · medium confidence/),
  ).toBeInTheDocument();
  const amount = within(preview).getByRole("textbox", { name: "Amount" });
  expect(amount).toHaveValue("12.5");
  expect(
    within(preview).getByRole("combobox", { name: "Account" }),
  ).toHaveValue(account.id);
  expect(within(preview).getByLabelText("Date")).toHaveValue("2026-10-06");
  await userEvent.clear(amount);
  await userEvent.type(amount, "13.75{Enter}");
  expect(creates).toBe(0);
  await userEvent.dblClick(
    within(preview).getByRole("button", {
      name: "Confirm and save transaction",
    }),
  );
  await waitFor(() => expect(creates).toBe(1));
  expect(savedBody).toMatchObject({
    amount: "13.75",
    merchant: "Cafe",
    note: "",
    accountId: account.id,
    categoryId: category.id,
    currency: "THB",
  });
  await screen.findByText("Transaction saved.");
});

it("Escape closes the preview and restores focus without losing source text; manual entry remains available", async () => {
  let creates = 0;
  installTransactions(async (request) => {
    if (new URL(request.url).pathname.endsWith("/interpret"))
      return Response.json(draft);
    if (request.method === "POST") creates++;
  });
  render(<TransactionWorkspace />);
  await screen.findByRole("table");
  const input = screen.getByRole("textbox", { name: "Quick Entry" });
  await userEvent.type(input, "spent 12 THB");
  await userEvent.click(screen.getByRole("button", { name: "Review entry" }));
  await screen.findByRole("dialog", { name: "Review Quick Entry" });
  await userEvent.keyboard("{Escape}");
  await waitFor(() => expect(input).toHaveFocus());
  expect(input).toHaveValue("spent 12 THB");
  expect(creates).toBe(0);
  await userEvent.click(
    screen.getByRole("button", { name: "Add transaction" }),
  );
  expect(
    screen.getByRole("dialog", { name: "Add transaction" }),
  ).toBeInTheDocument();
});

it.each([0, 400, 401, 429, 503])(
  "retains source text on interpretation failure %s and never creates",
  async (status) => {
    let creates = 0;
    installTransactions(async (request) => {
      if (new URL(request.url).pathname.endsWith("/interpret")) {
        if (status === 0) throw new Error("offline");
        return Response.json({}, { status });
      }
      if (request.method === "POST") creates++;
    });
    render(<TransactionWorkspace />);
    await screen.findByRole("table");
    const input = screen.getByRole("textbox", { name: "Quick Entry" });
    await userEvent.type(input, "spent 12 THB");
    await userEvent.click(screen.getByRole("button", { name: "Review entry" }));
    await screen.findByRole("alert");
    expect(input).toHaveValue("spent 12 THB");
    expect(creates).toBe(0);
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  },
);

it("shows unsupported input and unresolved labels with required manual fields blank", async () => {
  installTransactions(async (request) =>
    new URL(request.url).pathname.endsWith("/interpret")
      ? Response.json({
          ...draft,
          unsupported: true,
          amount: unresolved,
          currency: unresolved,
          transactionType: unresolved,
          occurredOn: unresolved,
          accountId: unresolved,
          categoryId: unresolved,
          merchant: unresolved,
        })
      : undefined,
  );
  render(<TransactionWorkspace />);
  await screen.findByRole("table");
  await userEvent.type(
    screen.getByRole("textbox", { name: "Quick Entry" }),
    "transfer $12",
  );
  await userEvent.click(screen.getByRole("button", { name: "Review entry" }));
  const preview = await screen.findByRole("dialog");
  expect(
    within(preview).getByText(/Unsupported or ambiguous entry/),
  ).toBeInTheDocument();
  expect(
    within(preview).getByText(/Amount: unresolved · none confidence/),
  ).toBeInTheDocument();
  expect(within(preview).getByRole("textbox", { name: "Amount" })).toHaveValue(
    "",
  );
  expect(within(preview).getByRole("combobox", { name: "Type" })).toHaveValue(
    "",
  );
  expect(within(preview).getByLabelText("Date")).toHaveValue("");
});

it("lets an explicit account edit correct the capture currency through the ordinary form", async () => {
  let saved: unknown;
  installTransactions(async (request) => {
    if (new URL(request.url).pathname.endsWith("/interpret"))
      return Response.json(draft);
    if (request.method === "POST") {
      saved = await request.json();
      return Response.json(transaction, { status: 201 });
    }
  });
  render(<TransactionWorkspace />);
  await screen.findByRole("table");
  await userEvent.type(
    screen.getByRole("textbox", { name: "Quick Entry" }),
    "spent 12",
  );
  await userEvent.click(screen.getByRole("button", { name: "Review entry" }));
  const preview = await screen.findByRole("dialog");
  await userEvent.selectOptions(
    within(preview).getByRole("combobox", { name: "Account" }),
    "usd",
  );
  await userEvent.click(
    within(preview).getByRole("button", {
      name: "Confirm and save transaction",
    }),
  );
  await waitFor(() =>
    expect(saved).toMatchObject({ accountId: "usd", currency: "USD" }),
  );
});
