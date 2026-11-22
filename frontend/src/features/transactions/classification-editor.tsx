"use client";
import { useId, useState } from "react";
import { Button } from "@/components/ui/button";
import { Field, FormSummary } from "@/components/ui/field";
import type { Category } from "@/features/onboarding/adapter";
import { LedgerError } from "@/features/onboarding/adapter";
import { transactionApi } from "./adapter";
import type { Transaction } from "./types";

export function ClassificationEditor({
  transaction,
  categories,
  onSaved,
}: {
  transaction: Transaction;
  categories: Category[];
  onSaved: (transaction: Transaction, message: string) => void;
}) {
  const id = useId();
  const [categoryId, setCategoryId] = useState(transaction.categoryId);
  const [tax, setTax] = useState(transaction.isTaxDeductible);
  const [reimbursable, setReimbursable] = useState(transaction.isReimbursable);
  const [note, setNote] = useState("");
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<LedgerError>();
  const options = categories.filter(
    (category) =>
      category.status === "active" &&
      category.transactionType === transaction.transactionType,
  );
  async function save() {
    if (pending) return;
    setPending(true);
    setError(undefined);
    try {
      const saved = await transactionApi.updateClassification(transaction.id, {
        categoryId,
        isTaxDeductible: tax,
        isReimbursable: reimbursable,
        version: transaction.version,
        note: note.trim() || null,
      });
      onSaved(
        saved,
        "Personal classification saved. These tags are for your own organization, not tax advice.",
      );
    } catch (reason) {
      setError(reason as LedgerError);
    } finally {
      setPending(false);
    }
  }
  return (
    <section className="min-w-0 space-y-4" aria-labelledby={`${id}-heading`}>
      <div>
        <h3 id={`${id}-heading`} className="font-bold">
          Personal classification
        </h3>
        <p className="text-muted-foreground mt-1 text-sm">
          Tags help organize your own records. They are not tax advice and do
          not determine reimbursement eligibility.
        </p>
      </div>
      {error && (
        <FormSummary>
          {error.status === 409
            ? "This transaction changed. Close this panel, reload it, and try again."
            : error.message}
        </FormSummary>
      )}
      <Field
        id={`${id}-category`}
        label="Category"
        error={error?.fields.categoryId?.[0]}
      >
        <select
          name="categoryId"
          className="border-input bg-background min-h-11 w-full rounded-md border px-3"
          value={categoryId}
          onChange={(event) => setCategoryId(event.target.value)}
        >
          {options.map((category) => (
            <option key={category.id} value={category.id}>
              {category.name}
            </option>
          ))}
        </select>
      </Field>
      <label className="flex min-h-11 items-start gap-3 rounded-xl border p-3">
        <input
          type="checkbox"
          className="mt-1 size-5"
          checked={tax}
          onChange={(event) => setTax(event.target.checked)}
        />
        <span>
          <strong className="block">Personal tax-deductible marker</strong>
          <span className="text-muted-foreground text-sm">
            A personal reminder only; verify it independently.
          </span>
        </span>
      </label>
      <label className="flex min-h-11 items-start gap-3 rounded-xl border p-3">
        <input
          type="checkbox"
          className="mt-1 size-5"
          checked={reimbursable}
          onChange={(event) => setReimbursable(event.target.checked)}
        />
        <span>
          <strong className="block">Personal reimbursable marker</strong>
          <span className="text-muted-foreground text-sm">
            Track whether you plan to request repayment.
          </span>
        </span>
      </label>
      <Field
        id={`${id}-note`}
        label="Reason (optional)"
        hint="Up to 500 characters."
        error={error?.fields.note?.[0]}
      >
        <textarea
          name="note"
          maxLength={500}
          className="border-input bg-background min-h-24 w-full rounded-md border p-3"
          value={note}
          onChange={(event) => setNote(event.target.value)}
        />
      </Field>
      <Button disabled={pending} onClick={() => void save()}>
        {pending ? "Saving classification…" : "Save classification"}
      </Button>
    </section>
  );
}
