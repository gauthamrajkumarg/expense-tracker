import { vi } from "vitest";
import type { components } from "@/lib/api/generated/schema";

// Keep the generated client real; supply browser-relative Request behavior and
// an external transport double because Node Request requires absolute URLs.
vi.mock("@/lib/api/client", async () => {
  const { default: createClient } = await import("openapi-fetch");
  class BrowserRequest extends Request {
    constructor(input: RequestInfo | URL, init?: RequestInit) {
      super(new URL(String(input), "https://web.example"), init);
    }
  }
  return {
    apiClient: createClient({
      baseUrl: "",
      Request: BrowserRequest,
      fetch: (input: RequestInfo | URL, init?: RequestInit) =>
        globalThis.fetch(input, init),
    }),
  };
});

export const profile: components["schemas"]["UserProfileResponse"] = {
  id: "profile-1",
  displayName: null,
  email: "person@example.test",
  homeCurrency: null,
  createdAt: "2026-10-01T00:00:00Z",
  updatedAt: "2026-10-01T00:00:00Z",
  version: 1,
};
export const account: components["schemas"]["FinancialAccountResponse"] = {
  id: "account-1",
  name: "Everyday",
  type: "bank",
  currency: "THB",
  openingBalance: "0",
  status: "active",
  createdAt: "2026-10-01T00:00:00Z",
  updatedAt: "2026-10-01T00:00:00Z",
  version: 1,
};
export const category: components["schemas"]["CategoryResponse"] = {
  id: "category-1",
  name: "Food",
  transactionType: "expense",
  icon: "utensils",
  colorToken: "orange",
  isSystemDefault: true,
  status: "active",
  createdAt: "2026-10-01T00:00:00Z",
  updatedAt: "2026-10-01T00:00:00Z",
  version: 1,
};
export function installLedgerApi(
  handler?: (request: Request) => Promise<Response | undefined>,
) {
  class BrowserRequest extends Request {
    constructor(input: RequestInfo | URL, init?: RequestInit) {
      super(new URL(String(input), "https://web.example"), init);
    }
  }
  vi.stubGlobal(
    "fetch",
    async (input: RequestInfo | URL, init?: RequestInit) => {
      const request =
        input instanceof Request ? input : new BrowserRequest(input, init);
      const override = await handler?.(request);
      if (override) return override;
      switch (new URL(request.url).pathname) {
        case "/auth/session":
          return Response.json({ authenticated: true });
        case "/api/profile":
          return Response.json(profile);
        case "/api/accounts":
          return Response.json([]);
        case "/api/categories":
          return Response.json([category]);
        case "/api/categorization-rules":
          return Response.json([]);
        case "/api/insights/monthly":
          return Response.json({
            month: "2026-10",
            homeCurrency: "THB",
            income: "0",
            expense: "0",
            net: "0",
            categoryTotals: [],
            originalCurrencyTotals: [],
            isPartial: false,
            excludedCount: 0,
            runway: {
              liquidBalance: "0",
              monthlyExpense: null,
              months: null,
              sampleMonthCount: 0,
              requiresManualExpense: true,
            },
          });
        case "/api/imports/sources":
          return Response.json([]);
        case "/api/transactions/summary":
          return Response.json({ accounts: [] });
        default:
          if (new URL(request.url).pathname.startsWith("/api/budgets/"))
            return Response.json({}, { status: 404 });
          throw new Error("Unexpected test endpoint");
      }
    },
  );
}
