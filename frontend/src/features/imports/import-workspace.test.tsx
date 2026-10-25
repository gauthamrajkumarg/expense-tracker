import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, afterEach, expect, it, vi } from "vitest";
import {
  account,
  category,
  income,
  source,
  draft,
  row,
  job,
  installImports,
} from "./test-fixtures";
import { ImportWorkspace } from "./import-workspace";

beforeEach(() => sessionStorage.clear());
afterEach(() => {
  vi.unstubAllGlobals();
  vi.useRealTimers();
});
const props = {
  ownerId: "owner-a",
  accounts: [account],
  categories: [category, income],
};
async function upload() {
  await screen.findByRole("option", { name: source.label });
  await userEvent.selectOptions(
    await screen.findByLabelText("Import source"),
    source.id,
  );
  await userEvent.upload(
    screen.getByLabelText("CSV statement"),
    new File(["Value,Value\n2026-10-11,-12.50"], "synthetic.csv", {
      type: "text/csv",
    }),
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Upload statement" }),
  );
  await screen.findByRole("heading", { name: "Map your columns" });
}
async function preview() {
  await userEvent.selectOptions(screen.getByLabelText("Date column"), "0");
  await userEvent.selectOptions(screen.getByLabelText("Amount column"), "1");
  await userEvent.selectOptions(
    screen.getByLabelText("Date format"),
    "dd/MM/yyyy",
  );
  await userEvent.selectOptions(
    screen.getByLabelText("Number convention"),
    "deDeGrouping",
  );
  await userEvent.selectOptions(
    screen.getByLabelText("Amount mode"),
    "signedPositiveIncome",
  );
  await userEvent.selectOptions(
    screen.getByLabelText("Default income category"),
    income.id,
  );
  await userEvent.selectOptions(
    screen.getByLabelText("Default expense category"),
    category.id,
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Prepare preview" }),
  );
  await screen.findByRole("heading", { name: "Review statement" });
}
it("requires explicit formats/indexes/defaults and keeps original values before confirmation", async () => {
  const requests = installImports();
  render(<ImportWorkspace {...props} />);
  await upload();
  expect(
    screen.getByRole("heading", { name: "Map your columns" }),
  ).toHaveFocus();
  expect(
    within(screen.getByLabelText("Date column")).getByText("Value (Column 2)"),
  ).toHaveValue("1");
  expect(
    screen.getByRole("button", { name: "Prepare preview" }),
  ).toBeDisabled();
  await preview();
  expect(
    screen.getByRole("heading", { name: "Review statement" }),
  ).toHaveFocus();
  expect(screen.getByText("-12,50")).toBeVisible();
  expect(screen.getByText("THB 12.50")).toBeVisible();
  expect(screen.getAllByText("=Synthetic()").length).toBeGreaterThan(0);
  expect(
    requests.some((r) => new URL(r.url).pathname === "/api/transactions"),
  ).toBe(false);
  const body = await requests.find((r) => r.url.endsWith("/preview"))!.json();
  expect(body).toMatchObject({
    mapping: {
      dateColumn: "0",
      amountColumn: "1",
      dateFormat: "dd/MM/yyyy",
      numberConvention: "deDeGrouping",
      amountMode: "signedPositiveIncome",
    },
    incomeCategoryId: income.id,
    expenseCategoryId: category.id,
    acknowledgeDefaultCategory: false,
  });
  await userEvent.click(
    screen.getByLabelText(/I understand confirmed imports/),
  );
  await userEvent.click(screen.getByRole("button", { name: "Confirm import" }));
  expect(
    await screen.findByRole("heading", { name: "Import results" }),
  ).toHaveFocus();
});
it("requires deliberate possible duplicate acknowledgement and sends current row decisions with correction", async () => {
  let current = { ...row, candidateTransactionIds: ["candidate"], issues: [] };
  const requests = installImports(async (request) => {
    if (
      new URL(request.url).pathname.endsWith("/rows") &&
      request.method === "PATCH"
    ) {
      const body = await request.json();
      expect(body.rows[0]).toMatchObject({
        rowNumber: 1,
        duplicateDecision: "keep",
        excluded: false,
        financial: null,
        categoryId: null,
      });
      current = {
        ...current,
        duplicateDecision: "keep",
        correctionApplied: false,
      };
      return Response.json({ ...draft, version: 3, state: "prepared" });
    }
    if (new URL(request.url).pathname.endsWith("/rows"))
      return Response.json({
        draftId: draft.id,
        version: current.duplicateDecision === "keep" ? 3 : 2,
        rows: [current],
        continuation: null,
      });
  });
  render(<ImportWorkspace {...props} />);
  await upload();
  await preview();
  await userEvent.click(
    screen.getByLabelText(/I understand confirmed imports/),
  );
  expect(screen.getByRole("button", { name: "Confirm import" })).toBeDisabled();
  await userEvent.click(screen.getByText("Correct or review row 1"));
  const editor = screen.getByRole("group", { name: "Row 1 correction" });
  await userEvent.selectOptions(
    within(editor).getByLabelText("Duplicate decision"),
    "keep",
  );
  await userEvent.click(
    within(editor).getByRole("button", { name: "Save row review" }),
  );
  await waitFor(() =>
    expect(
      screen.getByText("Possible duplicate:", { exact: false }),
    ).toHaveTextContent("Acknowledged: keep"),
  );
  expect(
    screen.getByRole("heading", { name: "Review statement" }),
  ).toHaveFocus();
  expect(requests.filter((r) => r.method === "PATCH")).toHaveLength(1);
});
it.each([409, 410])(
  "shows safe conflict/expiry %s and offers explicit reload without resubmission",
  async (status) => {
    const requests = installImports(async (request) =>
      request.url.endsWith("/preview")
        ? Response.json({ title: "private filename.csv", status }, { status })
        : undefined,
    );
    render(<ImportWorkspace {...props} />);
    await upload();
    await userEvent.selectOptions(screen.getByLabelText("Date column"), "0");
    await userEvent.selectOptions(screen.getByLabelText("Amount column"), "1");
    await userEvent.selectOptions(
      screen.getByLabelText("Date format"),
      "yyyy-MM-dd",
    );
    await userEvent.selectOptions(
      screen.getByLabelText("Number convention"),
      "invariantDecimal",
    );
    await userEvent.selectOptions(
      screen.getByLabelText("Amount mode"),
      "signedPositiveIncome",
    );
    await userEvent.selectOptions(
      screen.getByLabelText("Default income category"),
      income.id,
    );
    await userEvent.selectOptions(
      screen.getByLabelText("Default expense category"),
      category.id,
    );
    await userEvent.click(
      screen.getByRole("button", { name: "Prepare preview" }),
    );
    const error = await screen.findByRole("alert");
    expect(error).toHaveFocus();
    expect(error).toHaveTextContent(status === 410 ? /expired/ : /changed/);
    expect(error).not.toHaveTextContent("private filename.csv");
    expect(requests.filter((r) => r.url.endsWith("/preview"))).toHaveLength(1);
  },
);
it("manually retries an ambiguous upload with the same UUID and stores only a pointer", async () => {
  let attempts = 0;
  const requests = installImports(async (request) => {
    if (request.url.endsWith("/uploads") && ++attempts === 1)
      throw new TypeError("private data");
    return undefined;
  });
  render(<ImportWorkspace {...props} />);
  await screen.findByRole("option", { name: source.label });
  await userEvent.selectOptions(
    await screen.findByLabelText("Import source"),
    source.id,
  );
  await userEvent.upload(
    screen.getByLabelText("CSV statement"),
    new File(["synthetic private bytes"], "private.csv", { type: "text/csv" }),
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Upload statement" }),
  );
  expect(await screen.findByRole("alert")).toHaveFocus();
  expect(attempts).toBe(1);
  const stored = JSON.stringify({ ...sessionStorage });
  expect(stored).not.toMatch(/private|base64|mapping|merchant|amount/);
  await userEvent.click(
    screen.getByRole("button", { name: "Retry same operation" }),
  );
  await screen.findByRole("heading", { name: "Map your columns" });
  const bodies = await Promise.all(
    requests.filter((r) => r.url.endsWith("/uploads")).map((r) => r.json()),
  );
  expect(bodies[0].operationId).toBe(bodies[1].operationId);
});
it("cancels an unconfirmed draft without confirming or writing ledger transactions", async () => {
  const requests = installImports();
  render(<ImportWorkspace {...props} />);
  await upload();
  await userEvent.click(screen.getByRole("button", { name: "Cancel draft" }));
  expect(
    await screen.findByRole("heading", { name: "Import a statement" }),
  ).toHaveFocus();
  expect(requests.some((r) => r.method === "DELETE")).toBe(true);
  expect(requests.some((r) => r.url.endsWith("/confirm"))).toBe(false);
});
it("fences a late upload response after an owner change", async () => {
  let finish!: (response: Response) => void;
  installImports(async (request) =>
    request.url.endsWith("/uploads")
      ? new Promise((resolve) => {
          finish = resolve;
        })
      : undefined,
  );
  const view = render(<ImportWorkspace {...props} />);
  await screen.findByRole("option", { name: source.label });
  await userEvent.selectOptions(
    await screen.findByLabelText("Import source"),
    source.id,
  );
  await userEvent.upload(
    screen.getByLabelText("CSV statement"),
    new File(["synthetic"], "synthetic.csv", { type: "text/csv" }),
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Upload statement" }),
  );
  await waitFor(() => expect(finish).toBeTypeOf("function"));
  view.rerender(<ImportWorkspace {...props} ownerId="owner-b" />);
  await act(async () => finish(Response.json(draft)));
  expect(
    screen.queryByRole("heading", { name: "Map your columns" }),
  ).not.toBeInTheDocument();
  expect(
    screen.getByRole("heading", { name: "Import a statement" }),
  ).toBeInTheDocument();
});
it("unlocks a definitively rejected upload so a corrected file can be selected", async () => {
  installImports(async (request) =>
    request.url.endsWith("/uploads")
      ? Response.json({ status: 400 }, { status: 400 })
      : undefined,
  );
  render(<ImportWorkspace {...props} />);
  await screen.findByRole("option", { name: source.label });
  await userEvent.selectOptions(
    screen.getByLabelText("Import source"),
    source.id,
  );
  await userEvent.upload(
    screen.getByLabelText("CSV statement"),
    new File(["invalid"], "synthetic.csv", { type: "text/csv" }),
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Upload statement" }),
  );
  await screen.findByRole("alert");
  expect(screen.getByLabelText("CSV statement")).toBeEnabled();
  expect(
    screen.queryByRole("button", { name: "Retry same operation" }),
  ).not.toBeInTheDocument();
});
it("fails closed when browser storage cannot restore a recovery pointer", async () => {
  installImports();
  const storage = vi
    .spyOn(Storage.prototype, "getItem")
    .mockImplementation(() => {
      throw new Error("storage unavailable");
    });
  render(<ImportWorkspace {...props} />);
  await screen.findByRole("alert");
  expect(screen.queryByLabelText("CSV statement")).not.toBeInTheDocument();
  storage.mockRestore();
});
it("restores only the same owner's uncertain confirmation pointer and manually replays the original UUID/version", async () => {
  let attempts = 0;
  const requests = installImports(async (request) => {
    if (request.url.endsWith("/confirm") && ++attempts === 1)
      throw new TypeError("synthetic lost response");
    return undefined;
  });
  const view = render(<ImportWorkspace {...props} />);
  await upload();
  await preview();
  await userEvent.click(
    screen.getByLabelText(/I understand confirmed imports/),
  );
  await userEvent.click(screen.getByRole("button", { name: "Confirm import" }));
  expect(await screen.findByRole("alert")).toHaveFocus();
  expect(attempts).toBe(1);
  view.unmount();
  const other = render(<ImportWorkspace {...props} ownerId="owner-b" />);
  expect(
    screen.queryByRole("button", { name: "Retry same operation" }),
  ).not.toBeInTheDocument();
  other.unmount();
  render(<ImportWorkspace {...props} />);
  await screen.findByRole("button", { name: "Retry same operation" });
  expect(attempts).toBe(1);
  expect(screen.queryByText("-12,50")).not.toBeInTheDocument();
  expect(screen.queryByLabelText("CSV statement")).not.toBeInTheDocument();
  await userEvent.click(
    screen.getByRole("button", { name: "Retry same operation" }),
  );
  await screen.findByRole("heading", { name: "Import results" });
  const bodies = await Promise.all(
    requests.filter((r) => r.url.endsWith("/confirm")).map((r) => r.json()),
  );
  expect(bodies[0]).toEqual(bodies[1]);
});
it("keeps accepted counts after partial failure and explicitly replays an uncertain retry", async () => {
  let retries = 0;
  const partial = {
    ...job,
    total: 2,
    pending: 1,
    state: "failed",
    partialSuccess: true,
    retryable: true,
  };
  const requests = installImports(async (request) => {
    if (request.url.endsWith("/confirm")) return Response.json(partial);
    if (request.url.endsWith("/retry")) {
      if (++retries === 1) throw new TypeError("lost retry");
      return Response.json({ ...job, total: 2, accepted: 2 });
    }
    return undefined;
  });
  render(<ImportWorkspace {...props} />);
  await upload();
  await preview();
  await userEvent.click(
    screen.getByLabelText(/I understand confirmed imports/),
  );
  await userEvent.click(screen.getByRole("button", { name: "Confirm import" }));
  expect(
    await screen.findByRole("heading", { name: "Import results" }),
  ).toHaveFocus();
  expect(screen.getByText("Import failed · Partial success")).toBeVisible();
  expect(screen.getByText(/Some entries were accepted/)).toBeVisible();
  await userEvent.click(
    screen.getByRole("button", { name: "Retry unfinished rows" }),
  );
  expect(await screen.findByRole("alert")).toHaveFocus();
  expect(retries).toBe(1);
  await userEvent.click(
    screen.getByRole("button", { name: "Retry same operation" }),
  );
  await waitFor(() => expect(retries).toBe(2));
  const bodies = await Promise.all(
    requests.filter((r) => r.url.endsWith("/retry")).map((r) => r.json()),
  );
  expect(bodies[0]).toEqual(bodies[1]);
});
it("requires every preview page, blocks unsaved edits and transmits exact financial strings with refreshed duplicate acknowledgement", async () => {
  let corrected = false;
  const requests = installImports(async (request) => {
    const url = new URL(request.url);
    if (url.pathname.endsWith("/preview"))
      return Response.json({
        ...draft,
        state: "prepared",
        version: 2,
        rowCount: 2,
      });
    if (url.pathname.endsWith("/rows")) {
      if (request.method === "PATCH") {
        corrected = true;
        return Response.json({
          ...draft,
          state: "prepared",
          version: 3,
          rowCount: 2,
        });
      }
      return Response.json({
        draftId: draft.id,
        version: corrected ? 3 : 2,
        rows: [url.searchParams.has("cursor") ? { ...row, rowNumber: 2 } : row],
        continuation: url.searchParams.has("cursor") ? null : "synthetic-next",
      });
    }
    return undefined;
  });
  render(<ImportWorkspace {...props} />);
  await upload();
  await preview();
  await userEvent.click(
    screen.getByLabelText(/I understand confirmed imports/),
  );
  expect(screen.getByRole("button", { name: "Confirm import" })).toBeDisabled();
  await userEvent.click(
    screen.getByRole("button", { name: "Next preview page" }),
  );
  await userEvent.click(
    screen.getByLabelText(/I understand confirmed imports/),
  );
  expect(screen.getByRole("button", { name: "Confirm import" })).toBeEnabled();
  await userEvent.click(screen.getByText("Correct or review row 2"));
  const amount = screen.getByLabelText("Corrected amount");
  await userEvent.clear(amount);
  await userEvent.type(amount, "12345678901234567890.1234");
  expect(screen.getByRole("button", { name: "Confirm import" })).toBeDisabled();
  await userEvent.click(
    screen.getByRole("button", { name: "Save row review" }),
  );
  await waitFor(() => expect(screen.getByText("Row 1")).toBeVisible());
  const body = await requests.find((r) => r.method === "PATCH")!.json();
  expect(body.rows[0]).toMatchObject({
    rowNumber: 2,
    financial: {
      amount: "12345678901234567890.1234",
      occurredOn: "2026-10-11",
    },
    excluded: false,
    duplicateDecision: "unreviewed",
  });
});
it("preserves a 401 upload pointer across sign-in and requires explicit original-file reselection", async () => {
  let attempts = 0;
  const requests = installImports(async (request) => {
    if (request.url.endsWith("/uploads") && ++attempts === 1)
      return Response.json({ status: 401 }, { status: 401 });
    return undefined;
  });
  const view = render(<ImportWorkspace {...props} />);
  await screen.findByRole("option", { name: source.label });
  await userEvent.selectOptions(
    screen.getByLabelText("Import source"),
    source.id,
  );
  const file = new File(["Synthetic original bytes"], "synthetic.csv", {
    type: "text/csv",
  });
  await userEvent.upload(screen.getByLabelText("CSV statement"), file);
  await userEvent.click(
    screen.getByRole("button", { name: "Upload statement" }),
  );
  await screen.findByRole("link", { name: "Sign in again" });
  view.unmount();
  render(<ImportWorkspace {...props} />);
  await screen.findByRole("button", { name: "Retry same operation" });
  expect(attempts).toBe(1);
  await userEvent.click(
    screen.getByRole("button", { name: "Retry same operation" }),
  );
  expect(await screen.findByRole("alert")).toHaveTextContent(
    "Select the original file again",
  );
  expect(attempts).toBe(1);
  await userEvent.upload(screen.getByLabelText("CSV statement"), file);
  await userEvent.click(
    screen.getByRole("button", { name: "Upload statement" }),
  );
  await screen.findByRole("heading", { name: "Map your columns" });
  const bodies = await Promise.all(
    requests.filter((r) => r.url.endsWith("/uploads")).map((r) => r.json()),
  );
  expect(bodies[0]).toEqual(bodies[1]);
});
