import { useState } from "react";
import { Button } from "@/components/ui/button";
import type { Account } from "@/features/onboarding/adapter";
import { ImportInput, ImportSelect } from "./import-field";
import type { Source } from "./types";
export function UploadStep({
  accounts,
  accountId,
  onAccount,
  sources,
  sourceId,
  onSource,
  busy,
  locked,
  identityLocked,
  onUpload,
  onSaveSource,
  onArchiveSource,
}: {
  accounts: Account[];
  accountId: string;
  onAccount: (id: string) => void;
  sources: Source[];
  sourceId: string;
  onSource: (id: string) => void;
  busy: boolean;
  locked: boolean;
  identityLocked: boolean;
  onUpload: (file: File) => void;
  onSaveSource: (label: string, existing?: Source) => void;
  onArchiveSource: (source: Source) => void;
}) {
  const [file, setFile] = useState<File | null>(null);
  const [label, setLabel] = useState("");
  const selected = sources.find((s) => s.id === sourceId);
  return (
    <div className="space-y-5">
      <p>
        Import a UTF-8 CSV with a comma delimiter and header row. Up to 2 MiB,
        5,000 records and 32 columns. Nothing enters your ledger until you
        confirm.
      </p>
      <fieldset
        disabled={busy || locked || identityLocked}
        className="grid min-w-0 gap-5 sm:grid-cols-2"
      >
        <ImportSelect
          label="Import account"
          value={accountId}
          onChange={(e) => onAccount(e.target.value)}
        >
          <option value="">Choose an account</option>
          {accounts
            .filter((a) => a.status === "active")
            .map((a) => (
              <option key={a.id} value={a.id}>
                {a.name} · {a.currency}
              </option>
            ))}
        </ImportSelect>
        <ImportSelect
          label="Import source"
          value={sourceId}
          onChange={(e) => onSource(e.target.value)}
          hint="Reuse the same source for this account's exports so duplicate history stays connected."
        >
          <option value="">Choose a source</option>
          {sources.map((s) => (
            <option key={s.id} value={s.id}>
              {s.label}
            </option>
          ))}
        </ImportSelect>
      </fieldset>
      <details className="rounded-xl border p-3">
        <summary className="min-h-11 cursor-pointer p-2 font-semibold">
          Manage import sources
        </summary>
        <p className="my-3">
          A new source has separate identifier and duplicate history. Renaming a
          source preserves its history; archiving does not erase it.
        </p>
        <ImportInput
          label="Source label"
          value={label}
          maxLength={120}
          disabled={busy || locked || identityLocked}
          onChange={(e) => setLabel(e.target.value)}
        />
        <div className="mt-3 flex flex-wrap gap-3">
          <Button
            disabled={
              busy || locked || identityLocked || !accountId || !label.trim()
            }
            onClick={() => onSaveSource(label)}
          >
            Create separate source
          </Button>
          <Button
            variant="ghost"
            disabled={
              busy || locked || identityLocked || !selected || !label.trim()
            }
            onClick={() => onSaveSource(label, selected)}
          >
            Rename selected source
          </Button>
          <Button
            variant="ghost"
            disabled={busy || locked || identityLocked || !selected}
            onClick={() => selected && onArchiveSource(selected)}
          >
            Archive selected source
          </Button>
        </div>
      </details>
      <ImportInput
        label="CSV statement"
        type="file"
        accept=".csv,text/csv"
        disabled={busy || locked}
        onChange={(e) => setFile(e.target.files?.[0] ?? null)}
      />
      <Button
        disabled={busy || locked || !accountId || !sourceId || !file}
        onClick={() => file && onUpload(file)}
      >
        Upload statement
      </Button>
    </div>
  );
}
