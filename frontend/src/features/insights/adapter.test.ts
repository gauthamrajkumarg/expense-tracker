import { afterEach, expect, it, vi } from "vitest";
import { installLedgerApi } from "@/test/ledger-api";
import { getBudget, getMonthlyInsight, saveBudget } from "./adapter";

afterEach(() => vi.unstubAllGlobals());

it("sends typed month, runway, and versioned budget requests without recomputing totals", async () => {
  const requests: Request[] = [];
  installLedgerApi(async (request) => {
    requests.push(request);
    const path = new URL(request.url).pathname;
    if (path.startsWith("/api/insights"))
      return Response.json({
        month: "2026-10",
        homeCurrency: "THB",
        income: "1000",
        expense: "200",
        net: "800",
        categoryTotals: [],
        originalCurrencyTotals: [],
        isPartial: false,
        excludedCount: 0,
        runway: {
          liquidBalance: "300",
          monthlyExpense: "100",
          months: 3,
          sampleMonthCount: 0,
          requiresManualExpense: false,
        },
      });
    return Response.json({
      id: "budget-1",
      month: "2026-10",
      amount: "500",
      currency: "THB",
      updatedAt: "2026-10-01T00:00:00Z",
      version: 2,
    });
  });
  const insight = await getMonthlyInsight("2026-10", "100");
  const budget = await getBudget("2026-10");
  await saveBudget("2026-10", "600", budget);
  expect(insight.net).toBe("800");
  expect(new URL(requests[0].url).searchParams.get("runwayExpense")).toBe(
    "100",
  );
  expect(await requests[2].clone().json()).toEqual({
    amount: "600",
    version: 2,
  });
});
