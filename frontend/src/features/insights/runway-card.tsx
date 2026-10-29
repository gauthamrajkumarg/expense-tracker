import { useState } from "react";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Field } from "@/components/ui/field";
import { Input } from "@/components/ui/input";
import type { MonthlyInsight } from "./types";
export function RunwayCard({
  insight,
  onManual,
}: {
  insight: MonthlyInsight;
  onManual: (value: string) => void;
}) {
  const [manual, setManual] = useState("");
  return (
    <Card className="space-y-3">
      <h3 className="font-bold">Runway</h3>
      <p className="text-3xl font-bold">
        {insight.runway.months ?? "—"} months
      </p>
      <p className="text-muted-foreground text-sm">
        Based on{" "}
        {insight.runway.sampleMonthCount
          ? `${insight.runway.sampleMonthCount} complete months`
          : `manual monthly expense ${insight.runway.monthlyExpense ?? "not set"}`}{" "}
        in {insight.homeCurrency}. Liquid balance:{" "}
        {insight.runway.liquidBalance}.
      </p>
      <Field id="manual-runway" label="Manual monthly expense">
        <Input
          value={manual}
          onChange={(event) => setManual(event.target.value)}
        />
      </Field>
      <Button variant="ghost" onClick={() => onManual(manual)}>
        Use manual expense
      </Button>
    </Card>
  );
}
