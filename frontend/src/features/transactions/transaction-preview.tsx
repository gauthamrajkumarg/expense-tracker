"use client";
import { TransactionForm } from "./transaction-form";
import type {
  CreateRecovery,
  InterpretationDraft,
  NewTransaction,
  Transaction,
} from "./types";

export function TransactionPreview({
  draft,
  onSaved,
  onPendingChange,
  onAmbiguousCreate,
  createRecovery,
}: {
  draft: InterpretationDraft;
  onSaved: (transaction: Transaction) => void;
  onPendingChange: (pending: boolean) => void;
  onAmbiguousCreate?: (draft: NewTransaction) => Promise<void> | void;
  createRecovery?: CreateRecovery;
}) {
  const fields = [
    ["Amount", draft.amount],
    ["Currency", draft.currency],
    ["Type", draft.transactionType],
    ["Date", draft.occurredOn],
    ["Account", draft.accountId],
    ["Category", draft.categoryId],
    ["Merchant", draft.merchant],
  ] as const;
  return (
    <div className="min-w-0 space-y-5">
      <p className="font-semibold">
        Review required. Nothing is saved until you confirm.
      </p>
      {draft.unsupported && (
        <p role="status">
          Unsupported or ambiguous entry. Complete the manual fields below.
        </p>
      )}
      <ul
        aria-label="Interpretation sources and uncertainty"
        className="bg-muted min-w-0 space-y-2 rounded-xl p-4 text-sm"
      >
        {fields.map(([label, field]) => (
          <li key={label} className="break-words">
            <span className="font-semibold">
              {label}: {field.source} · {field.confidence} confidence
            </span>
            {field.warning && <span className="block">{field.warning}</span>}
          </li>
        ))}
      </ul>
      <p className="text-muted-foreground text-sm">
        These labels describe the original suggestions. Edit every field below;
        choosing another account also corrects the currency.
      </p>
      <TransactionForm
        createRecovery={createRecovery}
        mode="create"
        captureReview
        onSaved={onSaved}
        onPendingChange={onPendingChange}
        onAmbiguousCreate={onAmbiguousCreate}
        initialDraft={{
          amount: draft.amount.value ?? "",
          currency: draft.currency.value ?? undefined,
          transactionType: draft.transactionType.value ?? "",
          occurredOn: draft.occurredOn.value ?? "",
          accountId: draft.accountId.value ?? "",
          categoryId: draft.categoryId.value ?? "",
          merchant: draft.merchant.value ?? "",
        }}
      />
    </div>
  );
}
