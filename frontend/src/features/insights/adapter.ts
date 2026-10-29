import { apiClient } from "@/lib/api/client";
import type { MonthlyBudget, MonthlyInsight } from "./types";

export class InsightError extends Error {
  constructor(public status: number) {
    super(
      status === 400
        ? "Review the selected month and values."
        : "We could not load your monthly view. Try again.",
    );
  }
}
const options = (signal?: AbortSignal) => ({
  cache: "no-store" as const,
  signal: signal ?? AbortSignal.timeout(20_000),
});
export async function getMonthlyInsight(
  month: string,
  runwayExpense?: string,
  signal?: AbortSignal,
): Promise<MonthlyInsight> {
  const result = await apiClient.GET("/api/insights/monthly", {
    ...options(signal),
    params: { query: { month, runwayExpense } },
  });
  if (!result.response.ok || !result.data)
    throw new InsightError(result.response.status);
  return result.data;
}
export async function getBudget(
  month: string,
  signal?: AbortSignal,
): Promise<MonthlyBudget | null> {
  const result = await apiClient.GET("/api/budgets/{month}", {
    ...options(signal),
    params: { path: { month } },
  });
  if (result.response.status === 404) return null;
  if (!result.response.ok || !result.data)
    throw new InsightError(result.response.status);
  return result.data;
}
export async function saveBudget(
  month: string,
  amount: string,
  current: MonthlyBudget | null,
): Promise<MonthlyBudget> {
  const result = await apiClient.PUT("/api/budgets/{month}", {
    ...options(),
    params: { path: { month } },
    body: { amount, version: current?.version ?? null },
  });
  if (!result.response.ok || !result.data)
    throw new InsightError(result.response.status);
  return result.data;
}
