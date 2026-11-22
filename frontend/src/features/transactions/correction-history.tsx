"use client";
import { useEffect, useMemo, useState } from "react";
import { Button } from "@/components/ui/button";
import { FormSummary } from "@/components/ui/field";
import type { Category } from "@/features/onboarding/adapter";
import { LedgerError } from "@/features/onboarding/adapter";
import { transactionApi } from "./adapter";
import type {
  ClassificationCorrection,
  ClassificationCorrectionPage,
  Transaction,
} from "./types";

export function CorrectionHistory({
  transaction,
  categories,
  onReversed,
}: {
  transaction: Transaction;
  categories: Category[];
  onReversed: (transaction: Transaction, message: string) => void;
}) {
  const key = `${transaction.id}:${transaction.version}`;
  const [result, setResult] = useState<{
    key: string;
    page?: ClassificationCorrectionPage;
    error?: LedgerError;
  }>();
  const page = result?.key === key ? result.page : undefined;
  const error = result?.key === key ? result.error : undefined;
  const [pending, setPending] = useState(false);
  const categoryName = (id: string) =>
    categories.find((category) => category.id === id)?.name ??
    "Unavailable category";
  useEffect(() => {
    const controller = new AbortController();
    transactionApi
      .listCorrections(transaction.id, undefined, 20, controller.signal)
      .then((page) => setResult({ key, page }))
      .catch((reason) => {
        if (!controller.signal.aborted)
          setResult({ key, error: reason as LedgerError });
      });
    return () => controller.abort();
  }, [key, transaction.id]);
  const reversible = useMemo(() => {
    const reversed = new Set(
      (page?.items ?? [])
        .map((item) => item.reversesCorrectionId)
        .filter((id): id is string => Boolean(id)),
    );
    return page?.items.find(
      (item) => !item.reversesCorrectionId && !reversed.has(item.id),
    )?.id;
  }, [page]);
  async function reverse(item: ClassificationCorrection) {
    if (pending) return;
    setPending(true);
    setResult((current) =>
      current?.key === key ? { ...current, error: undefined } : current,
    );
    try {
      const restored = await transactionApi.reverseCorrection(
        transaction.id,
        item.id,
        transaction.version,
      );
      onReversed(restored, "Latest classification correction reversed.");
    } catch (reason) {
      setResult({ key, error: reason as LedgerError });
    } finally {
      setPending(false);
    }
  }
  return (
    <section
      className="min-w-0 space-y-3"
      aria-labelledby="correction-history-heading"
    >
      <h3 id="correction-history-heading" className="font-bold">
        Correction history
      </h3>
      {error && (
        <FormSummary>
          {error.status === 409
            ? "History changed. Close this panel, reload it, and try again."
            : error.message}
        </FormSummary>
      )}
      {!page && !error && <p role="status">Loading correction history…</p>}
      {page?.items.length === 0 && <p>No classification corrections yet.</p>}
      {page && page.items.length > 0 && (
        <ol className="space-y-3">
          {page.items.map((item) => (
            <li
              key={item.id}
              className="min-w-0 space-y-2 rounded-xl border p-3"
            >
              <p className="font-semibold">
                {categoryName(item.previousCategoryId)} →{" "}
                {categoryName(item.newCategoryId)}
              </p>
              <p className="text-sm">
                Tax marker: {item.previousIsTaxDeductible ? "on" : "off"} →{" "}
                {item.newIsTaxDeductible ? "on" : "off"}; reimbursable:{" "}
                {item.previousIsReimbursable ? "on" : "off"} →{" "}
                {item.newIsReimbursable ? "on" : "off"}
              </p>
              <p className="text-muted-foreground text-sm">
                {item.newAssignmentSource} · {item.reasonCode} ·{" "}
                <time dateTime={item.createdAt}>
                  {new Date(item.createdAt).toLocaleString()}
                </time>
              </p>
              {item.note && <p className="text-sm break-words">{item.note}</p>}
              {item.reversesCorrectionId && <p className="text-sm">Reversal</p>}
              {reversible === item.id && (
                <Button
                  variant="ghost"
                  disabled={pending}
                  onClick={() => void reverse(item)}
                >
                  {pending ? "Reversing…" : "Reverse this correction"}
                </Button>
              )}
            </li>
          ))}
        </ol>
      )}
    </section>
  );
}
