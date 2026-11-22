import { account, category, installLedgerApi } from "@/test/ledger-api";
import type { components } from "@/lib/api/generated/schema";
export { account, category };
export const transaction: components["schemas"]["TransactionResponse"] = {
  id: "transaction-1",
  accountId: account.id,
  categoryId: category.id,
  transactionType: "expense",
  amount: "12345678901234567890.12",
  currency: "THB",
  occurredOn: "2026-10-11",
  note: "Lunch with a very long descriptive note",
  merchant: null,
  normalization: null,
  createdAt: "2026-10-11T00:00:00Z",
  updatedAt: "2026-10-11T00:00:00Z",
  version: 1,
  isTaxDeductible: false,
  isReimbursable: false,
  categoryAssignmentSource: "manual",
  appliedRuleId: null,
  correctionCount: 0,
};
export const salary = {
  ...category,
  id: "salary",
  name: "Salary",
  transactionType: "income",
};
export const usd = {
  ...account,
  id: "usd",
  name: "US savings",
  currency: "USD",
};
export function installTransactions(
  handler?: (request: Request) => Promise<Response | undefined>,
) {
  installLedgerApi(async (request) => {
    const response = await handler?.(request);
    if (response) return response;
    const path = new URL(request.url).pathname;
    if (path === "/api/accounts") return Response.json([account, usd]);
    if (path === "/api/categories") return Response.json([category, salary]);
    if (path === "/api/transactions/summary")
      return Response.json({ accounts: [] });
    if (path === "/api/transactions")
      return Response.json({ items: [transaction], nextCursor: null });
    if (path === `/api/transactions/${transaction.id}`)
      return Response.json(transaction);
  });
}
