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
it("a results 401 aborts delayed status work and rejects its late successful response", async () => {
  sessionStorage.setItem(
    "expense-tracker:import-pointer:owner-a",
    JSON.stringify({ kind: "job", resourceId: job.id }),
  );
  let finishResults!: (response: Response) => void;
  let finishStatus!: (response: Response) => void;
  let statusSignal: AbortSignal | undefined;
  let statuses = 0;
  let results = 0;
  installImports(async (request) => {
    const path = new URL(request.url).pathname;
    if (path.endsWith("/rows") && path.includes("/jobs/")) {
      results++;
      return new Promise((resolve) => {
        finishResults = resolve;
      });
    }
    if (path === `/api/imports/jobs/${job.id}`) {
      if (++statuses === 1) return Response.json({ ...job, state: "running" });
      statusSignal = request.signal;
      return new Promise((resolve) => {
        finishStatus = resolve;
      });
    }
    return undefined;
  });
  render(<ImportWorkspace {...props} />);
  await userEvent.click(
    await screen.findByRole("button", { name: "Restore previous import" }),
  );
  await waitFor(() => expect(finishStatus).toBeTypeOf("function"), {
    timeout: 2000,
  });
  await act(async () =>
    finishResults(Response.json({ status: 401 }, { status: 401 })),
  );
  await screen.findByRole("link", { name: "Sign in again" });
  expect(statusSignal?.aborted).toBe(true);
  await act(async () => finishStatus(Response.json({ ...job, accepted: 99 })));
  expect(screen.getByText("Import running")).toBeVisible();
  expect(results).toBe(1);
});
it("a delayed terminal result cannot overwrite the newer results after retry", async () => {
  sessionStorage.setItem(
    "expense-tracker:import-pointer:owner-a",
    JSON.stringify({ kind: "job", resourceId: job.id }),
  );
  let statuses = 0;
  let results = 0;
  let oldSignal: AbortSignal | undefined;
  let finishOld!: (response: Response) => void;
  const page = (rowNumber: number, version: number) =>
    Response.json({
      jobId: job.id,
      version,
      rows: [
        {
          rowNumber,
          outcome: "accepted",
          correctionApplied: false,
          reasonCode: null,
          transactionId: null,
        },
      ],
      continuation: null,
    });
  installImports(async (request) => {
    const path = new URL(request.url).pathname;
    if (path.endsWith("/rows") && path.includes("/jobs/")) {
      results++;
      if (results === 2) {
        oldSignal = request.signal;
        return new Promise((resolve) => {
          finishOld = resolve;
        });
      }
      return page(results === 1 ? 1 : 2, results === 1 ? 1 : 3);
    }
    if (path.endsWith("/retry")) return Response.json({ ...job, version: 3 });
    if (path === `/api/imports/jobs/${job.id}`)
      return Response.json(
        ++statuses === 1
          ? { ...job, state: "running" }
          : { ...job, state: "failed", version: 2, retryable: true },
      );
    return undefined;
  });
  render(<ImportWorkspace {...props} />);
  await userEvent.click(
    await screen.findByRole("button", { name: "Restore previous import" }),
  );
  await userEvent.click(
    await screen.findByRole(
      "button",
      { name: "Retry unfinished rows" },
      { timeout: 2000 },
    ),
  );
  await screen.findByText("Row 2 · accepted");
  expect(oldSignal?.aborted).toBe(true);
  await act(async () => finishOld(page(99, 2)));
  expect(screen.getByText("Row 2 · accepted")).toBeVisible();
  expect(screen.queryByText("Row 99 · accepted")).not.toBeInTheDocument();
});
it("a delayed old job result cannot overwrite a new job after reset", async () => {
  sessionStorage.setItem(
    "expense-tracker:import-pointer:owner-a",
    JSON.stringify({ kind: "job", resourceId: job.id }),
  );
  let statuses = 0;
  let results = 0;
  let finishOld!: (response: Response) => void;
  const newJobId = "90000000-0000-4000-8000-000000000001";
  const resultPage = (id: string, rowNumber: number, version: number) =>
    Response.json({
      jobId: id,
      version,
      rows: [
        {
          rowNumber,
          outcome: "accepted",
          correctionApplied: false,
          reasonCode: null,
          transactionId: null,
        },
      ],
      continuation: null,
    });
  installImports(async (request) => {
    const path = new URL(request.url).pathname;
    if (path === `/api/imports/jobs/${job.id}/rows`) {
      if (++results === 2)
        return new Promise((resolve) => {
          finishOld = resolve;
        });
      return resultPage(job.id, 1, 1);
    }
    if (path === `/api/imports/jobs/${job.id}`)
      return Response.json(
        ++statuses === 1
          ? { ...job, state: "running" }
          : { ...job, version: 2 },
      );
    if (path.endsWith("/confirm"))
      return Response.json({ ...job, id: newJobId });
    if (path === `/api/imports/jobs/${newJobId}/rows`)
      return resultPage(newJobId, 2, 1);
    return undefined;
  });
  render(<ImportWorkspace {...props} />);
  await userEvent.click(
    await screen.findByRole("button", { name: "Restore previous import" }),
  );
  await waitFor(() => expect(finishOld).toBeTypeOf("function"), {
    timeout: 2000,
  });
  await userEvent.click(
    screen.getByRole("button", { name: "Start another statement" }),
  );
  await upload();
  await preview();
  await userEvent.click(
    screen.getByLabelText(/I understand confirmed imports/),
  );
  await userEvent.click(screen.getByRole("button", { name: "Confirm import" }));
  await screen.findByText("Row 2 · accepted");
  await act(async () => finishOld(resultPage(job.id, 99, 2)));
  expect(screen.getByText("Row 2 · accepted")).toBeVisible();
  expect(screen.queryByText("Row 99 · accepted")).not.toBeInTheDocument();
});
it("allows only one row's unsaved edits and keeps the other editor disabled", async () => {
  installImports(async (request) =>
    new URL(request.url).pathname.endsWith("/rows")
      ? Response.json({
          draftId: draft.id,
          version: 2,
          rows: [row, { ...row, rowNumber: 2 }],
          continuation: null,
        })
      : undefined,
  );
  render(<ImportWorkspace {...props} />);
  await upload();
  await preview();
  await userEvent.click(screen.getByText("Correct or review row 1"));
  await userEvent.click(screen.getByText("Correct or review row 2"));
  const first = screen.getByRole("group", { name: "Row 1 correction" });
  const second = screen.getByRole("group", { name: "Row 2 correction" });
  await userEvent.type(
    within(first).getByLabelText("Corrected note"),
    " edited",
  );
  expect(within(first).getByLabelText("Corrected note")).toBeEnabled();
  expect(within(second).getByLabelText("Corrected note")).toBeDisabled();
  expect(
    within(second).getByRole("button", { name: "Save row review" }),
  ).toBeDisabled();
  expect(screen.getByRole("button", { name: "Change mapping" })).toBeDisabled();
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

it.each([false, true])(
  "recovers an HTTP 200 expired upload replay (restored pending upload: %s)",
  async (restored) => {
    let attempts = 0;
    const requests = installImports(async (request) => {
      if (request.url.endsWith("/uploads")) {
        if (++attempts === 1) throw new TypeError("lost response");
        return Response.json({ ...draft, state: "expired" });
      }
      return undefined;
    });
    const view = render(<ImportWorkspace {...props} />);
    await screen.findByRole("option", { name: source.label });
    await userEvent.selectOptions(
      screen.getByLabelText("Import source"),
      source.id,
    );
    const file = new File(["Synthetic CSV"], "synthetic.csv", {
      type: "text/csv",
    });
    await userEvent.upload(screen.getByLabelText("CSV statement"), file);
    await userEvent.click(
      screen.getByRole("button", { name: "Upload statement" }),
    );
    await screen.findByRole("alert");
    if (restored) {
      view.unmount();
      render(<ImportWorkspace {...props} />);
      await screen.findByRole("button", { name: "Retry same operation" });
      await userEvent.upload(screen.getByLabelText("CSV statement"), file);
      await userEvent.click(
        screen.getByRole("button", { name: "Upload statement" }),
      );
    } else {
      await userEvent.click(
        screen.getByRole("button", { name: "Retry same operation" }),
      );
    }
    expect(await screen.findByRole("alert")).toHaveTextContent(/expired/);
    expect(
      screen.queryByRole("heading", { name: "Review statement" }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByText("Statement uploaded. Map your columns."),
    ).not.toBeInTheDocument();
    expect(
      requests.filter((r) => new URL(r.url).pathname.endsWith("/rows")),
    ).toHaveLength(0);
    expect(JSON.stringify({ ...sessionStorage })).not.toContain(draft.id);
    const bodies = await Promise.all(
      requests.filter((r) => r.url.endsWith("/uploads")).map((r) => r.json()),
    );
    expect(bodies[0]).toEqual(bodies[1]);
    await userEvent.click(
      screen.getByRole("button", { name: "Start another statement" }),
    );
    expect(
      screen.getByRole("button", { name: "Upload statement" }),
    ).toBeVisible();
  },
);

it.each([false, true])(
  "lets a blocked hard duplicate be settled without editing a valid new row (exclude: %s)",
  async (exclude) => {
    let settled = false;
    const requests = installImports(async (request) => {
      const path = new URL(request.url).pathname;
      if (path.endsWith("/preview"))
        return Response.json({
          ...draft,
          state: "prepared",
          version: 2,
          rowCount: 2,
          issueCount: 1,
        });
      if (path.endsWith("/rows") && request.method === "PATCH") {
        const body = await request.json();
        expect(body.rows).toHaveLength(1);
        expect(body.rows[0]).toMatchObject({
          rowNumber: 1,
          excluded: exclude,
          categoryId: exclude ? null : category.id,
        });
        settled = true;
        return Response.json({
          ...draft,
          state: "prepared",
          version: 3,
          rowCount: 2,
          issueCount: 0,
        });
      }
      if (path.endsWith("/rows"))
        return Response.json({
          draftId: draft.id,
          version: settled ? 3 : 2,
          rows: [
            {
              ...row,
              categoryId: settled && !exclude ? category.id : null,
              excluded: settled && exclude,
              issues:
                settled && !exclude
                  ? []
                  : [{ code: "category_unresolved", field: "category" }],
              identityReview: {
                code: "source_duplicate",
                transactionId: "existing",
              },
            },
            { ...row, rowNumber: 2 },
          ],
          continuation: null,
        });
      return undefined;
    });
    render(<ImportWorkspace {...props} />);
    await upload();
    await preview();
    await userEvent.click(
      screen.getByLabelText(/I understand confirmed imports/),
    );
    expect(
      screen.getByRole("button", { name: "Confirm import" }),
    ).toBeDisabled();
    const first = screen.getByRole("article", { name: "Statement row 1" });
    await userEvent.click(within(first).getByText("Correct or review row 1"));
    if (exclude)
      await userEvent.click(
        within(first).getByLabelText("Exclude this row from the import"),
      );
    else
      await userEvent.selectOptions(
        within(first).getByLabelText("Corrected category"),
        category.id,
      );
    await userEvent.click(
      within(first).getByRole("button", { name: "Save row review" }),
    );
    await screen.findByText("Row review saved. Review the updated preview.");
    await userEvent.click(
      screen.getByLabelText(/I understand confirmed imports/),
    );
    await waitFor(() =>
      expect(
        screen.getByRole("button", { name: "Confirm import" }),
      ).toBeEnabled(),
    );
    expect(requests.filter((r) => r.method === "PATCH")).toHaveLength(1);
  },
);
