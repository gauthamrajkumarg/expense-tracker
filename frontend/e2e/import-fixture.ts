import { expect, type Page } from "@playwright/test";
import type { components } from "../src/lib/api/generated/schema";
import { accountId, categoryId, categoryName } from "./ledger-fixture";
type S = components["schemas"];
export const sourceId = "71000000-0000-4000-8000-000000000001";
export const draftId = "72000000-0000-4000-8000-000000000001";
export const jobId = "73000000-0000-4000-8000-000000000001";
export const incomeId = "74000000-0000-4000-8000-000000000001";
const stamp = "2026-10-11T00:00:00Z";
export async function installImportFixture(
  page: Page,
  mode: "workflow" | "same-file" = "workflow",
) {
  const writes: { path: string; body: unknown }[] = [];
  const unexpected: string[] = [];
  let version = 1;
  let state = "uploaded";
  let confirmed = false;
  let retried = false;
  let current: S["ImportPreviewRowResponse"][] = [
    {
      rowNumber: 1,
      original: {
        date: "11/10/2026",
        amount: "-12,50",
        debit: null,
        credit: null,
        currency: "THB",
        merchant: "=SyntheticCafe()",
        category: "Synthetic Food",
        externalId: "synthetic-1",
        note: "Synthetic original",
      },
      proposal: {
        occurredOn: "2026-10-11",
        amount: "12.50",
        transactionType: "expense",
        currency: "THB",
        merchant: "=SyntheticCafe()",
      },
      issues: [],
      correctionApplied: false,
      excluded: false,
      duplicateDecision: "unreviewed",
      fingerprintRevision: 1,
      candidateTransactionIds: ["75000000-0000-4000-8000-000000000001"],
      identityReview: null,
      categoryId,
      note: "Synthetic original",
    },
    {
      rowNumber: 2,
      original: {
        date: "11/10/2026",
        amount: "invalid",
        debit: null,
        credit: null,
        currency: null,
        merchant: "Synthetic invalid row",
        category: null,
        externalId: null,
        note: null,
      },
      proposal: null,
      issues: [{ code: "amount_invalid", field: "amount" }],
      correctionApplied: false,
      excluded: false,
      duplicateDecision: "unreviewed",
      fingerprintRevision: 0,
      candidateTransactionIds: [],
      identityReview: null,
      categoryId: null,
      note: null,
    },
    {
      rowNumber: 3,
      original: {
        date: "11/10/2026",
        amount: "-15.00",
        debit: null,
        credit: null,
        currency: null,
        merchant: "Synthetic known row",
        category: null,
        externalId: null,
        note: null,
      },
      proposal: {
        occurredOn: "2026-10-11",
        amount: "15.00",
        transactionType: "expense",
        currency: "THB",
        merchant: "Synthetic known row",
      },
      issues: [],
      correctionApplied: false,
      excluded: false,
      duplicateDecision: "unreviewed",
      fingerprintRevision: 1,
      candidateTransactionIds: [],
      identityReview: {
        code: "source_duplicate",
        transactionId: "75000000-0000-4000-8000-000000000002",
      },
      categoryId,
      note: null,
    },
    {
      rowNumber: 4,
      original: {
        date: "11/10/2026",
        amount: "-30.00",
        debit: null,
        credit: null,
        currency: null,
        merchant: "Synthetic conflicting row",
        category: null,
        externalId: "synthetic-conflict",
        note: null,
      },
      proposal: {
        occurredOn: "2026-10-11",
        amount: "30.00",
        transactionType: "expense",
        currency: "THB",
        merchant: "Synthetic conflicting row",
      },
      issues: [],
      correctionApplied: false,
      excluded: false,
      duplicateDecision: "unreviewed",
      fingerprintRevision: 1,
      candidateTransactionIds: [],
      identityReview: {
        code: "source_identity_conflict",
        transactionId: "75000000-0000-4000-8000-000000000003",
      },
      categoryId,
      note: null,
    },
  ];
  current.push({
    ...current[2],
    rowNumber: 5,
    original: { ...current[2].original, merchant: "Synthetic later match" },
    proposal: { ...current[2].proposal!, merchant: "Synthetic later match" },
    identityReview: null,
  });
  if (mode === "same-file")
    current = current.map((row) => ({
      ...row,
      issues: [],
      identityReview: {
        code: "source_duplicate",
        transactionId: "75000000-0000-4000-8000-000000000002",
      },
    }));
  const draft = (): S["ImportDraftResponse"] => ({
    id: draftId,
    sourceId,
    accountId,
    state,
    version,
    expiresAt: "2026-10-12T00:00:00Z",
    rowCount: 5,
    issueCount: current.filter((row) => row.issues.length && !row.excluded)
      .length,
    columns: [
      { index: 0, header: "Value", label: "Value (Column 1)" },
      { index: 1, header: "Value", label: "Value (Column 2)" },
      { index: 2, header: "Merchant", label: "Merchant (Column 3)" },
    ],
  });
  const job = (pending = false): S["ImportJobResponse"] => ({
    id: jobId,
    draftId,
    sourceId,
    accountId,
    state:
      mode === "same-file" || retried
        ? "completed"
        : pending
          ? "pending"
          : "failed",
    version: retried ? 3 : 2,
    total: 5,
    pending: mode === "same-file" || retried ? 0 : pending ? 5 : 1,
    accepted: mode === "same-file" || pending ? 0 : 1,
    duplicate: mode === "same-file" ? 5 : pending ? 0 : 3,
    rejected: retried ? 1 : 0,
    correctedAccepted: mode === "same-file" || pending ? 0 : 1,
    partialSuccess: mode !== "same-file" && !pending,
    retryable: mode !== "same-file" && !pending && !retried,
    expiresAt: mode === "same-file" || retried ? null : "2026-10-18T00:00:00Z",
  });
  await page.route(
    (url) =>
      url.origin === "http://127.0.0.1:3100" &&
      url.pathname === "/api/categories",
    async (route) => {
      if (route.request().method() !== "GET") {
        unexpected.push("unexpected category mutation");
        return route.abort();
      }
      return route.fulfill({
        json: [
          {
            id: categoryId,
            name: categoryName,
            transactionType: "expense",
            icon: "utensils",
            colorToken: "orange",
            isSystemDefault: false,
            status: "active",
            createdAt: stamp,
            updatedAt: stamp,
            version: 1,
          },
          {
            id: incomeId,
            name: "Synthetic salary",
            transactionType: "income",
            icon: "wallet",
            colorToken: "green",
            isSystemDefault: true,
            status: "active",
            createdAt: stamp,
            updatedAt: stamp,
            version: 1,
          },
        ],
      });
    },
  );
  await page.route("**/api/imports/**", async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    if (url.origin !== "http://127.0.0.1:3100") {
      unexpected.push("external import request");
      return route.abort();
    }
    const path = url.pathname;
    const method = request.method();
    const json = (body: unknown, status = 200) =>
      route.fulfill({
        status,
        contentType: "application/json",
        body: JSON.stringify(body),
      });
    if (method !== "GET")
      writes.push({
        path,
        body: method === "DELETE" ? null : request.postDataJSON(),
      });
    if (path === "/api/imports/sources" && method === "GET") {
      expect(url.searchParams.get("accountId")).toBe(accountId);
      return json([
        { id: sourceId, accountId, label: "Synthetic CSV bank", version: 1 },
      ] satisfies S["ImportSourceResponse"][]);
    }
    if (
      path === `/api/imports/sources/${sourceId}/profiles` &&
      method === "GET"
    )
      return json([]);
    if (path === "/api/imports/uploads" && method === "POST") {
      const body = request.postDataJSON() as S["ImportUploadRequest"];
      expect(body.sourceId).toBe(sourceId);
      expect(body.accountId).toBe(accountId);
      expect(Buffer.from(body.base64, "base64").toString("utf8")).toContain(
        "Synthetic",
      );
      return json(draft());
    }
    if (
      path === `/api/imports/drafts/${draftId}/preview` &&
      method === "POST"
    ) {
      const body = request.postDataJSON() as S["ImportPreviewRequest"];
      expect(body).toMatchObject({
        version,
        incomeCategoryId: incomeId,
        expenseCategoryId: categoryId,
        mapping: {
          dateColumn: "0",
          amountColumn: "1",
          dateFormat: "dd/MM/yyyy",
          numberConvention: "deDeGrouping",
          amountMode: "signedPositiveIncome",
        },
      });
      state = "prepared";
      version++;
      return json(draft());
    }
    if (path === `/api/imports/drafts/${draftId}/rows` && method === "GET") {
      expect(url.searchParams.get("limit")).toBe("50");
      return json({
        draftId,
        version,
        rows: current,
        continuation: null,
      } satisfies S["ImportRowsResponse"]);
    }
    if (path === `/api/imports/drafts/${draftId}/rows` && method === "PATCH") {
      const body = request.postDataJSON() as S["ImportCorrectionsRequest"];
      expect(body.version).toBe(version);
      expect(body.rows).toHaveLength(1);
      const correction = body.rows[0];
      current = current.map((row) =>
        String(row.rowNumber) === String(correction.rowNumber)
          ? {
              ...row,
              proposal: correction.financial ?? row.proposal,
              categoryId: correction.categoryId ?? row.categoryId,
              note: correction.note ?? row.note,
              excluded: correction.excluded,
              duplicateDecision: correction.duplicateDecision,
              correctionApplied:
                row.correctionApplied || !!correction.financial,
              issues: correction.financial ? [] : row.issues,
            }
          : row,
      );
      version++;
      return json(draft());
    }
    if (
      path === `/api/imports/drafts/${draftId}/confirm` &&
      method === "POST"
    ) {
      expect(confirmed).toBe(false);
      expect(
        (request.postDataJSON() as S["ImportOperationRequest"]).version,
      ).toBe(version);
      expect(
        current.every(
          (row) =>
            row.excluded ||
            row.identityReview?.code === "source_duplicate" ||
            (row.issues.length === 0 &&
              !row.identityReview &&
              (!row.candidateTransactionIds.length ||
                row.duplicateDecision !== "unreviewed")),
        ),
      ).toBe(true);
      confirmed = true;
      return json(job(true));
    }
    if (path === `/api/imports/jobs/${jobId}` && method === "GET") {
      expect(confirmed).toBe(true);
      return json(job());
    }
    if (path === `/api/imports/jobs/${jobId}/retry` && method === "POST") {
      expect(confirmed).toBe(true);
      retried = true;
      return json(job());
    }
    if (path === `/api/imports/jobs/${jobId}/rows` && method === "GET") {
      expect(confirmed).toBe(true);
      return json({
        jobId,
        version: job().version,
        continuation: null,
        rows: current.map((row) => ({
          rowNumber: row.rowNumber,
          outcome:
            mode === "same-file"
              ? "duplicate"
              : row.rowNumber === 1
                ? "accepted"
                : row.rowNumber === 5
                  ? retried
                    ? "rejected"
                    : "pending"
                  : "duplicate",
          correctionApplied: row.correctionApplied,
          reasonCode:
            mode === "same-file"
              ? "source_duplicate"
              : row.rowNumber === 5 && retried
                ? "review_changed"
                : row.excluded
                  ? "excluded"
                  : (row.identityReview?.code ?? null),
          transactionId:
            row.rowNumber === 1 && mode !== "same-file"
              ? "75000000-0000-4000-8000-000000000004"
              : null,
        })),
      } satisfies S["ImportResultsResponse"]);
    }
    unexpected.push(`${method} unknown import route`);
    return json({ status: 500, title: "Unexpected synthetic request" }, 500);
  });
  return { writes, unexpected };
}
