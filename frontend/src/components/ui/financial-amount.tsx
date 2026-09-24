import { cn } from "@/lib/utils";
export function FinancialAmount({
  amount,
  currency,
  direction,
  className,
}: {
  amount: string;
  currency: string;
  direction: "income" | "expense" | "neutral";
  className?: string;
}) {
  const sign =
    direction === "income" ? "+" : direction === "expense" ? "−" : "";
  const label =
    direction === "income"
      ? "Income"
      : direction === "expense"
        ? "Expense"
        : "Amount";
  return (
    <span
      aria-label={`${label}: ${currency} ${amount}`}
      className={cn(
        "financial-number font-semibold",
        direction === "income" && "text-positive",
        direction === "expense" && "text-negative",
        className,
      )}
    >
      {sign} {currency} {amount}
    </span>
  );
}
