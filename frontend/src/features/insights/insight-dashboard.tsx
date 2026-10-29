"use client";
import { useEffect, useState } from "react";
import { FormSummary } from "@/components/ui/field";
import { getBudget, getMonthlyInsight } from "./adapter";
import { BudgetCard } from "./budget-card";
import { CashFlowSummary } from "./cash-flow-summary";
import { MonthSelector } from "./month-selector";
import { RunwayCard } from "./runway-card";
import type { MonthlyBudget, MonthlyInsight } from "./types";
export function InsightDashboard({ initialMonth }: { initialMonth?: string }) {
  const [month, setMonth] = useState(
    initialMonth ?? new Date().toISOString().slice(0, 7),
  );
  const [manual, setManual] = useState<string>();
  const [insight, setInsight] = useState<MonthlyInsight>();
  const [budget, setBudget] = useState<MonthlyBudget | null>(null);
  const [error, setError] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    Promise.all([
      getMonthlyInsight(month, manual, controller.signal),
      getBudget(month, controller.signal),
    ])
      .then(([view, saved]) => {
        setInsight(view);
        setBudget(saved);
      })
      .catch((reason) => {
        if (reason?.name !== "AbortError") setError(reason.message);
      });
    return () => controller.abort();
  }, [month, manual]);
  return (
    <div className="min-w-0 space-y-5">
      <MonthSelector value={month} onChange={setMonth} />
      {error ? (
        <FormSummary>{error}</FormSummary>
      ) : !insight ? (
        <p role="status">Loading monthly view…</p>
      ) : (
        <>
          <CashFlowSummary insight={insight} />
          {insight.isPartial && (
            <FormSummary>
              {insight.excludedCount} transaction excluded because a stored
              home-currency rate is unavailable. Totals are partial.
            </FormSummary>
          )}
          <div className="grid min-w-0 gap-4 lg:grid-cols-2">
            <BudgetCard
              key={`${month}-${budget?.version ?? 0}`}
              month={month}
              expense={insight.expense}
              currency={insight.homeCurrency}
              initial={budget}
            />
            <RunwayCard insight={insight} onManual={setManual} />
          </div>
          <div className="grid min-w-0 gap-4 sm:grid-cols-2">
            <section>
              <h3 className="font-bold">By category</h3>
              <ul>
                {insight.categoryTotals.map((item) => (
                  <li key={item.key}>
                    {item.key}: {insight.homeCurrency} {item.expense}
                  </li>
                ))}
              </ul>
            </section>
            <section>
              <h3 className="font-bold">Original currencies</h3>
              <ul>
                {insight.originalCurrencyTotals.map((item) => (
                  <li key={item.currency}>
                    {item.currency}: income {item.income}, expense{" "}
                    {item.expense}
                  </li>
                ))}
              </ul>
            </section>
          </div>
        </>
      )}
    </div>
  );
}
