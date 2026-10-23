import { cn } from "@/lib/utils";
export function FinancialAmount({
  amount,
  currency,
  direction,
  className,
  label,
}: {
  amount: string;
  currency: string;
  direction: "income" | "expense" | "neutral";
  className?: string;
  label?: string;
}) {
  const sign =
    direction === "income" ? "+" : direction === "expense" ? "−" : "";
  return (
    <span
      aria-label={`${label ?? (direction === "income" ? "Income" : direction === "expense" ? "Expense" : "Amount")}: ${currency} ${amount}`}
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
