import { useState } from "react";
import { Button } from "@/components/ui/button";
import type { Category } from "@/features/onboarding/adapter";
import { ImportInput, ImportSelect } from "./import-field";
import type { Correction, Draft, PreviewRow, RowPage } from "./types";
function RowReview({
  row,
  categories,
  busy,
  onSave,
  onDirty,
}: {
  row: PreviewRow;
  categories: Category[];
  busy: boolean;
  onSave: (row: Correction) => void;
  onDirty: () => void;
}) {
  const initialFinancial = row.proposal ?? {
    occurredOn: "",
    transactionType: "",
    amount: "",
    currency: "",
    merchant: "",
  };
  const [financial, setFinancial] = useState(initialFinancial);
  const [categoryId, setCategory] = useState(row.categoryId ?? "");
  const [note, setNote] = useState(row.note ?? "");
  const [excluded, setExcluded] = useState(row.excluded);
  const [decision, setDecision] = useState(row.duplicateDecision);
  const hardDuplicate = row.identityReview?.code === "source_duplicate";
  return (
    <article
      className="min-w-0 space-y-4 rounded-xl border p-4 [overflow-wrap:anywhere]"
      aria-label={`Statement row ${row.rowNumber}`}
    >
      <h4 className="font-bold">
        Row {row.rowNumber}
        {row.correctionApplied ? " · Corrected" : ""}
        {row.excluded ? " · Excluded" : ""}
      </h4>
      <div className="grid min-w-0 gap-4 sm:grid-cols-2">
        <div>
          <h5 className="font-semibold">Original source values</h5>
          <dl className="mt-2 space-y-1 text-sm">
            {Object.entries(row.original)
              .filter(([, value]) => value !== null)
              .map(([key, value]) => (
                <div key={key}>
                  <dt className="inline font-semibold capitalize">{key}: </dt>
                  <dd className="inline whitespace-pre-wrap">{value}</dd>
                </div>
              ))}
          </dl>
        </div>
        <div>
          <h5 className="font-semibold">Current proposal</h5>
          {row.proposal ? (
            <div className="space-y-1">
              <p>
                {row.proposal.occurredOn} · {row.proposal.transactionType}
              </p>
              <p className="financial-number">
                {row.proposal.currency} {row.proposal.amount}
              </p>
              <p>{row.proposal.merchant}</p>
              <p>
                Category:{" "}
                {categories.find((c) => c.id === row.categoryId)?.name ??
                  "Choose a category"}
              </p>
              <p>Note: {row.note || "None"}</p>
            </div>
          ) : (
            <p>No valid financial proposal yet. Correct or exclude this row.</p>
          )}
        </div>
      </div>
      {row.issues.length > 0 && (
        <div>
          <p className="font-semibold">Needs review</p>
          <ul className="list-inside list-disc">
            {row.issues.map((issue, index) => (
              <li key={index}>
                {issue.field}: {issue.code.replaceAll("_", " ")}
              </li>
            ))}
          </ul>
        </div>
      )}
      {row.identityReview && (
        <p className="font-semibold">
          {hardDuplicate
            ? row.issues.length > 0 && !row.excluded
              ? "Already imported from this source. Correct the remaining issues or exclude this row before confirmation; a matching source identity will be skipped automatically."
              : "Already imported from this source. Automatically skipped as a duplicate."
            : "Source identity conflict: different financial content already exists. Correct or exclude this row; existing entries will not be overwritten."}
        </p>
      )}
      {!row.identityReview && row.candidateTransactionIds.length > 0 && (
        <p className="font-semibold">
          Possible duplicate: {row.candidateTransactionIds.length} existing
          match(es).{" "}
          {row.duplicateDecision === "unreviewed"
            ? "Skip is suggested, but no decision is acknowledged yet. Choose Keep or Skip and save your review."
            : `Acknowledged: ${row.duplicateDecision}.`}
        </p>
      )}
      {(!hardDuplicate || row.issues.length > 0) && (
        <details>
          <summary className="min-h-11 cursor-pointer py-3 font-semibold">
            Correct or review row {row.rowNumber}
          </summary>
          <fieldset
            aria-label={`Row ${row.rowNumber} correction`}
            disabled={busy}
            className="min-w-0 space-y-4"
            onChange={onDirty}
          >
            <div className="grid min-w-0 gap-4 sm:grid-cols-2">
              <ImportInput
                label="Corrected date"
                value={financial.occurredOn}
                placeholder="yyyy-MM-dd"
                onChange={(e) =>
                  setFinancial({ ...financial, occurredOn: e.target.value })
                }
              />
              <ImportInput
                label="Corrected amount"
                inputMode="decimal"
                value={financial.amount}
                onChange={(e) =>
                  setFinancial({ ...financial, amount: e.target.value })
                }
              />
              <ImportSelect
                label="Corrected type"
                value={financial.transactionType}
                onChange={(e) =>
                  setFinancial({
                    ...financial,
                    transactionType: e.target.value,
                  })
                }
              >
                <option value="">Choose type</option>
                <option value="income">Income</option>
                <option value="expense">Expense</option>
              </ImportSelect>
              <ImportInput
                label="Corrected currency"
                value={financial.currency}
                onChange={(e) =>
                  setFinancial({ ...financial, currency: e.target.value })
                }
              />
              <ImportInput
                label="Corrected merchant"
                value={financial.merchant ?? ""}
                maxLength={200}
                onChange={(e) =>
                  setFinancial({ ...financial, merchant: e.target.value })
                }
              />
              <ImportSelect
                label="Corrected category"
                value={categoryId}
                onChange={(e) => setCategory(e.target.value)}
              >
                <option value="">Choose category</option>
                {categories
                  .filter(
                    (c) =>
                      c.status === "active" &&
                      c.transactionType === financial.transactionType,
                  )
                  .map((c) => (
                    <option key={c.id} value={c.id}>
                      {c.name}
                    </option>
                  ))}
              </ImportSelect>
              <ImportInput
                label="Corrected note"
                value={note}
                maxLength={1000}
                onChange={(e) => setNote(e.target.value)}
              />
              {!row.identityReview &&
                row.candidateTransactionIds.length > 0 && (
                  <ImportSelect
                    label="Duplicate decision"
                    value={decision}
                    onChange={(e) => setDecision(e.target.value)}
                  >
                    <option value="unreviewed">
                      Suggested Skip — not acknowledged
                    </option>
                    <option value="keep">Keep this distinct transaction</option>
                    <option value="skip">Skip this possible duplicate</option>
                  </ImportSelect>
                )}
            </div>
            <label className="flex min-h-11 items-center gap-3 py-3">
              <input
                className="size-5 shrink-0"
                type="checkbox"
                checked={excluded}
                onChange={(e) => setExcluded(e.target.checked)}
              />
              Exclude this row from the import
            </label>
            <p>
              Changing financial fields refreshes possible matches. Review the
              updated proposal and acknowledge any new matches separately.
            </p>
            <Button
              onClick={() => {
                const changed =
                  JSON.stringify(financial) !==
                  JSON.stringify(initialFinancial);
                onSave({
                  rowNumber: row.rowNumber,
                  financial: changed ? financial : null,
                  categoryId:
                    categoryId !== (row.categoryId ?? "")
                      ? categoryId || null
                      : null,
                  note: note !== (row.note ?? "") ? note : null,
                  excluded,
                  duplicateDecision: changed ? "unreviewed" : decision,
                });
              }}
            >
              Save row review
            </Button>
          </fieldset>
        </details>
      )}
    </article>
  );
}
export function PreviewStep({
  draft,
  page,
  categories,
  busy,
  allReviewed,
  onCorrect,
  onPage,
  onConfirm,
  onRemap,
}: {
  draft: Draft;
  page: RowPage | null;
  categories: Category[];
  busy: boolean;
  onCorrect: (correction: Correction) => void;
  allReviewed: boolean;
  onPage: (cursor?: string) => void;
  onConfirm: () => void;
  onRemap: () => void;
}) {
  const [understood, setUnderstood] = useState(false);
  const [dirtyRow, setDirtyRow] = useState<string | null>(null);
  const dirty = dirtyRow !== null;
  const unsettled = page?.rows.some(
    (r) =>
      !r.excluded &&
      r.identityReview?.code !== "source_duplicate" &&
      (r.issues.length > 0 ||
        r.identityReview?.code === "source_identity_conflict" ||
        !r.proposal ||
        (r.candidateTransactionIds.length > 0 &&
          r.duplicateDecision === "unreviewed")),
  );
  return (
    <div className="space-y-5">
      <p>
        {draft.rowCount} records · {draft.issueCount} server-reported issues.
        Review every page. Original values stay visible alongside corrections.
      </p>
      <Button variant="ghost" disabled={busy || dirty} onClick={onRemap}>
        Change mapping
      </Button>
      {!page ? (
        <p role="status">Loading preview rows…</p>
      ) : page.rows.length ? (
        <div className="space-y-4">
          {page.rows.map((row) => (
            <RowReview
              key={String(row.rowNumber)}
              row={row}
              categories={categories}
              busy={
                busy ||
                (dirtyRow !== null && dirtyRow !== String(row.rowNumber))
              }
              onSave={onCorrect}
              onDirty={() => setDirtyRow(String(row.rowNumber))}
            />
          ))}
        </div>
      ) : (
        <p>No rows on this page.</p>
      )}
      <div className="flex flex-wrap gap-3">
        <Button variant="ghost" disabled={busy} onClick={() => onPage()}>
          First preview page
        </Button>
        {page?.continuation && (
          <Button
            disabled={busy || dirty}
            onClick={() => onPage(page.continuation!)}
          >
            Next preview page
          </Button>
        )}
      </div>
      {dirty && (
        <p role="status">
          Only row {dirtyRow} can be edited until its review is saved. Save
          before confirming or changing pages. Reload the first page to discard
          unsaved edits.
        </p>
      )}
      <p>
        All possible duplicates need a deliberate Keep or Skip. Excluded rows
        and known source duplicates are skipped. The server checks the entire
        draft again at confirmation.
      </p>
      {!allReviewed && (
        <p>Review and settle all rows on every page before confirming.</p>
      )}
      <label className="flex min-h-11 items-start gap-3 py-3">
        <input
          className="mt-1 size-5 shrink-0"
          type="checkbox"
          checked={understood}
          disabled={busy}
          onChange={(e) => setUnderstood(e.target.checked)}
        />
        I understand confirmed imports cannot be canceled or undone. Accepted
        transactions stay in my ledger, including after partial success.
      </label>
      <Button
        disabled={
          busy ||
          !page ||
          !understood ||
          dirty ||
          unsettled ||
          !allReviewed ||
          String(draft.issueCount) !== "0"
        }
        onClick={onConfirm}
      >
        Confirm import
      </Button>
    </div>
  );
}
