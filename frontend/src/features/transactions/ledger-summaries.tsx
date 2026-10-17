"use client";
import { useEffect, useState } from "react";
import { Button } from "@/components/ui/button";
import { FinancialAmount } from "@/components/ui/financial-amount";
import type { components } from "@/lib/api/generated/schema";
import { transactionApi } from "./adapter";
export function LedgerSummaries({ revision }: { revision: string }) {
  const [result, setResult] = useState<{
    key: string;
    data?: components["schemas"]["LedgerSummary"];
    failed?: boolean;
  }>();
  const [retry, setRetry] = useState(0);
  const key = `${revision}:${retry}`;
  useEffect(() => {
    const controller = new AbortController();
    transactionApi
      .summary(controller.signal)
      .then((data) => {
        if (!controller.signal.aborted) setResult({ key, data });
      })
      .catch(() => {
        if (!controller.signal.aborted) setResult({ key, failed: true });
      });
    return () => controller.abort();
  }, [key]);
  return (
    <section aria-label="Ledger summaries" className="space-y-3">
      <h3 className="font-bold">All-time ledger by account</h3>
      <p className="text-muted-foreground text-sm">
        Income and expense include all recorded transactions. Available is
        opening balance plus income minus expense, before future commitments.
        Filters do not change these totals.
      </p>
      {result?.key !== key ? (
        <p>Loading summaries…</p>
      ) : result.failed ? (
        <div>
          <p role="alert">Could not load ledger summaries.</p>
          <Button onClick={() => setRetry((value) => value + 1)}>
            Retry summaries
          </Button>
        </div>
      ) : (
        <ul className="grid min-w-0 gap-4 sm:grid-cols-2 xl:grid-cols-3">
          {result.data?.accounts.map((account) => (
            <li
              key={account.accountId}
              className="bg-card min-w-0 rounded-2xl border p-4 break-words"
            >
              <h4 className="font-bold">
                {account.name}
                {account.status === "archived" ? " (archived)" : ""}
              </h4>
              <dl>
                {(
                  [
                    ["Income", account.income, "income"],
                    ["Expense", account.expense, "expense"],
                    ["Available", account.available, "neutral"],
                  ] as const
                ).map(([label, amount, direction]) => (
                  <div key={label} className="mt-2">
                    <dt>{label}</dt>
                    <dd>
                      <FinancialAmount
                        amount={amount}
                        currency={account.currency}
                        direction={direction}
                        className="break-all"
                      />
                    </dd>
                  </div>
                ))}
              </dl>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
