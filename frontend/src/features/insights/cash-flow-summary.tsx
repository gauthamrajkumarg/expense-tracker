import { Card } from "@/components/ui/card";
import { FinancialAmount } from "@/components/ui/financial-amount";
import type { MonthlyInsight } from "./types";
const money = (value: string) =>
  Number(value).toLocaleString(undefined, {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  });
export function CashFlowSummary({ insight }: { insight: MonthlyInsight }) {
  return (
    <div className="grid min-w-0 gap-3 sm:grid-cols-3">
      <Card>
        <h3 className="text-sm font-semibold">Income</h3>
        <FinancialAmount
          amount={money(insight.income)}
          currency={insight.homeCurrency}
          direction="income"
        />
      </Card>
      <Card>
        <h3 className="text-sm font-semibold">Expense</h3>
        <FinancialAmount
          amount={money(insight.expense)}
          currency={insight.homeCurrency}
          direction="expense"
        />
      </Card>
      <Card>
        <h3 className="text-sm font-semibold">Net</h3>
        <FinancialAmount
          amount={money(insight.net)}
          currency={insight.homeCurrency}
          direction="neutral"
        />
      </Card>
    </div>
  );
}
