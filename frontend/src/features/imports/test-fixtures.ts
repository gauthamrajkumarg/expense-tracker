import { installLedgerApi, account, category } from "@/test/ledger-api";
import type { components } from "@/lib/api/generated/schema";
export { account, category };
type S = components["schemas"];
export const income = {
  ...category,
  id: "income",
  name: "Salary",
  transactionType: "income",
};
export const source: S["ImportSourceResponse"] = {
  id: "10000000-0000-4000-8000-000000000001",
  accountId: account.id,
  label: "Synthetic bank export",
  version: 1,
};
export const draft: S["ImportDraftResponse"] = {
  id: "20000000-0000-4000-8000-000000000001",
  sourceId: source.id,
  accountId: account.id,
  state: "uploaded",
  version: 1,
  expiresAt: "2026-10-26T00:00:00Z",
  rowCount: 1,
  issueCount: 0,
  columns: [
    { index: 0, header: "Value", label: "Value (Column 1)" },
    { index: 1, header: "Value", label: "Value (Column 2)" },
  ],
};
export const row: S["ImportPreviewRowResponse"] = {
  rowNumber: 1,
  original: {
    date: "11/10/2026",
    amount: "-12,50",
    debit: null,
    credit: null,
    currency: "THB",
    merchant: "=Synthetic()",
    category: "Food",
    externalId: null,
    note: "Original note",
  },
  proposal: {
    occurredOn: "2026-10-11",
    transactionType: "expense",
    amount: "12.50",
    currency: "THB",
    merchant: "=Synthetic()",
  },
  issues: [],
  correctionApplied: false,
  excluded: false,
  duplicateDecision: "unreviewed",
  fingerprintRevision: 1,
  candidateTransactionIds: [],
  identityReview: null,
  categoryId: category.id,
  note: "Original note",
};
export const job: S["ImportJobResponse"] = {
  id: "30000000-0000-4000-8000-000000000001",
  draftId: draft.id,
  sourceId: source.id,
  accountId: account.id,
  state: "completed",
  version: 1,
  total: 1,
  pending: 0,
  accepted: 1,
  duplicate: 0,
  rejected: 0,
  correctedAccepted: 0,
  partialSuccess: false,
  retryable: false,
  expiresAt: null,
};
export function installImports(
  handler?: (request: Request) => Promise<Response | undefined>,
) {
  const requests: Request[] = [];
  installLedgerApi(async (request) => {
    requests.push(request.clone());
    const override = await handler?.(request);
    if (override) return override;
    const path = new URL(request.url).pathname;
    if (path === "/api/imports/sources") return Response.json([source]);
    if (path.endsWith("/profiles")) return Response.json([]);
    if (path === "/api/imports/uploads") return Response.json(draft);
    if (path.endsWith("/preview"))
      return Response.json({ ...draft, state: "prepared", version: 2 });
    if (path.endsWith("/confirm")) return Response.json(job);
    if (path.includes("/drafts/") && path.endsWith("/rows"))
      return Response.json({
        draftId: draft.id,
        version: 2,
        rows: [row],
        continuation: null,
      });
    if (path.includes("/jobs/") && path.endsWith("/rows"))
      return Response.json({
        jobId: job.id,
        version: 1,
        rows: [
          {
            rowNumber: 1,
            outcome: "accepted",
            correctionApplied: false,
            reasonCode: null,
            transactionId: "transaction-1",
          },
        ],
        continuation: null,
      });
    if (path.includes("/jobs/")) return Response.json(job);
    if (path.includes("/drafts/"))
      return request.method === "DELETE"
        ? new Response(null, { status: 204 })
        : Response.json(draft);
    throw new Error("Unexpected synthetic import request");
  });
  return requests;
}
