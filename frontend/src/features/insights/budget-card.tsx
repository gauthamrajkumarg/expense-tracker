import { useState } from "react";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Field } from "@/components/ui/field";
import { Input } from "@/components/ui/input";
import { saveBudget } from "./adapter";
import type { MonthlyBudget } from "./types";
const money = (value: number) =>
  value.toLocaleString(undefined, {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  });
export function BudgetCard({
  month,
  expense,
  initial,
}: {
  month: string;
  expense: string;
  initial: MonthlyBudget | null;
}) {
  const [budget, setBudget] = useState(initial);
  const [amount, setAmount] = useState(initial?.amount ?? "");
  const [notice, setNotice] = useState("");
  const [pending, setPending] = useState(false);
  const over = budget ? Number(expense) - Number(budget.amount) : 0;
  return (
    <Card className="space-y-3">
      <h3 className="font-bold">Monthly budget</h3>
      <Field id="monthly-budget" label="Monthly budget">
        <Input
          value={amount}
          onChange={(event) => setAmount(event.target.value)}
        />
      </Field>
      <Button
        disabled={pending}
        onClick={() => {
          if (pending) return;
          setPending(true);
          setNotice("");
          void saveBudget(month, amount.replaceAll(",", ""), budget)
            .then((value) => {
              setBudget(value);
              setAmount(value.amount);
              setNotice("Budget saved.");
            })
            .catch(() =>
              setNotice(
                "Budget was not saved. Reload the month and try again.",
              ),
            )
            .finally(() => setPending(false));
        }}
      >
        {pending ? "Saving budget…" : "Save budget"}
      </Button>
      {budget && (
        <p>
          {over > 0
            ? `Over budget by ${budget.currency} ${money(over)}.`
            : `Within budget by ${budget.currency} ${money(Math.abs(over))}.`}
        </p>
      )}
      <p role="status">{notice}</p>
    </Card>
  );
}
