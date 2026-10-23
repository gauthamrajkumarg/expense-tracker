import { FinancialAmount } from "@/components/ui/financial-amount";
import { ConversionProvenance } from "./conversion-provenance";
import type { Transaction } from "./types";

export function NormalizationStatus({
  transaction,
  homeCurrency,
  showOriginal = true,
}: {
  transaction: Transaction;
  homeCurrency?: string;
  showOriginal?: boolean;
}) {
  const snapshot = transaction.normalization;
  const direction =
    transaction.transactionType === "income" ? "income" : "expense";
  const amount = snapshot?.normalizedAmount;
  const changed = Boolean(
    snapshot?.basisChanged ||
    (snapshot && homeCurrency && snapshot.targetCurrency !== homeCurrency),
  );
  const current = snapshot?.transactionVersionCurrent !== false;
  const label = !snapshot
    ? "Pending normalization"
    : changed
      ? "Previous basis"
      : !current
        ? "Previous transaction version"
        : snapshot.status === "same_currency"
          ? "Same currency"
          : snapshot.status === "stale"
            ? "Stale rate"
            : snapshot.status === "unavailable"
              ? "Unavailable"
              : snapshot.status === "failed"
                ? "Failed"
                : "Normalized";
  return (
    <div className="min-w-0 space-y-2 break-words">
      {showOriginal && (
        <div>
          <p className="text-muted-foreground text-sm">Original</p>
          <FinancialAmount
            amount={transaction.amount}
            currency={transaction.currency}
            direction={direction}
            className="break-all"
          />
        </div>
      )}
      <div>
        <p className="text-muted-foreground text-sm">{label}</p>
        {amount !== null && amount !== undefined && snapshot && current ? (
          <p>
            <FinancialAmount
              amount={amount}
              currency={snapshot.targetCurrency}
              direction="neutral"
              label={label}
              className="break-all"
            />
          </p>
        ) : (
          <p>No normalized amount</p>
        )}
        {changed && homeCurrency && (
          <p className="text-sm">
            Current home currency: {homeCurrency}. Recalculate to use this
            basis.
          </p>
        )}
        {snapshot?.status === "stale" && (
          <p className="text-sm">
            Historical rate is stale; review its provenance.
          </p>
        )}
        {snapshot?.status === "unavailable" && (
          <p className="text-sm">
            The historical rate is unavailable; your original amount is
            retained.
          </p>
        )}
        {snapshot?.status === "failed" && (
          <p className="text-sm">
            Conversion failed; your original amount is retained.
          </p>
        )}
        {!snapshot && (
          <p className="text-sm">
            Waiting for historical conversion; your original amount is retained.
          </p>
        )}
      </div>
      {snapshot && <ConversionProvenance normalization={snapshot} />}
    </div>
  );
}
