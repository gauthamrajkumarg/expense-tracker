"use client";
import {
  useEffect,
  useId,
  useRef,
  useState,
  type FormEvent,
  type RefObject,
} from "react";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Field, FormSummary } from "@/components/ui/field";
import { Sheet } from "@/components/ui/sheet";
import { LedgerError } from "@/features/onboarding/adapter";
import type { Account } from "@/features/onboarding/adapter";
import { Select } from "@/components/ui/select";
import { transactionApi } from "./adapter";
import { TransactionPreview } from "./transaction-preview";
import type {
  CreateRecovery,
  InterpretationDraft,
  NewTransaction,
  Transaction,
} from "./types";

export function QuickEntry({
  disabled = false,
  onSaved,
  onAmbiguousCreate,
  accounts = [],
  recoveryFocus,
  createRecovery,
}: {
  disabled?: boolean;
  onSaved: (transaction: Transaction) => void;
  onAmbiguousCreate?: (draft: NewTransaction) => Promise<void> | void;
  accounts?: Account[];
  recoveryFocus?: RefObject<HTMLElement | null>;
  createRecovery?: CreateRecovery;
}) {
  const [text, setText] = useState("");
  const [locale, setLocale] = useState("");
  const [preferredAccountId, setPreferredAccountId] = useState("");
  const [draft, setDraft] = useState<InterpretationDraft | null>(null);
  const [error, setError] = useState<LedgerError | null>(null);
  const [pending, setPending] = useState(false);
  const [saving, setSaving] = useState(false);
  const input = useRef<HTMLInputElement>(null);
  const active = useRef<AbortController | null>(null);
  const mounted = useRef(false);
  const id = useId();
  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
      active.current?.abort();
    };
  }, []);
  useEffect(() => {
    if (disabled) active.current?.abort();
  }, [disabled]);
  useEffect(() => {
    function shortcut(event: KeyboardEvent) {
      if (
        event.altKey &&
        !event.ctrlKey &&
        !event.metaKey &&
        event.key.toLowerCase() === "q" &&
        !disabled &&
        !draft
      ) {
        event.preventDefault();
        input.current?.focus();
      }
    }
    window.addEventListener("keydown", shortcut);
    return () => window.removeEventListener("keydown", shortcut);
  }, [disabled, draft]);
  async function interpret(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (active.current || disabled || !text.trim()) return;
    const controller = new AbortController();
    active.current = controller;
    setPending(true);
    setError(null);
    try {
      const today = new Date();
      const localDate = `${today.getFullYear()}-${String(today.getMonth() + 1).padStart(2, "0")}-${String(today.getDate()).padStart(2, "0")}`;
      const result = await transactionApi.interpret(text, controller.signal, {
        localDate,
        locale: locale || undefined,
        preferredAccountId: preferredAccountId || undefined,
      });
      if (!controller.signal.aborted) setDraft(result);
    } catch (error) {
      if (!controller.signal.aborted) {
        setError(error as LedgerError);
        input.current?.focus();
      }
    } finally {
      active.current = null;
      if (mounted.current) {
        setPending(false);
      }
    }
  }
  return (
    <section
      aria-label="Quick Entry capture"
      className="border-primary bg-card min-w-0 rounded-2xl border-2 p-4 sm:p-6"
    >
      <form
        onSubmit={(event) => void interpret(event)}
        className="min-w-0 space-y-3"
        aria-busy={pending}
      >
        <Field
          id={`${id}-text`}
          label="Quick Entry"
          hint="Focus with Alt+Q. Example: spent 12.50 THB at Cafe on 2026-10-06. Always review before saving."
        >
          <Input
            ref={input}
            name="quickEntry"
            value={text}
            maxLength={500}
            autoComplete="off"
            spellCheck={false}
            disabled={disabled || pending || draft !== null}
            onChange={(event) => setText(event.target.value)}
          />
        </Field>
        <Button
          type="submit"
          disabled={disabled || pending || !text.trim()}
          className="w-full sm:w-auto"
        >
          {pending ? "Preparing review…" : "Review entry"}
        </Button>
        <details>
          <summary className="min-h-11 min-w-11 cursor-pointer p-3">
            Quick Entry preferences
          </summary>
          <div className="grid gap-4 sm:grid-cols-2">
            <Field id={`${id}-locale`} label="Number and date format">
              <Select
                value={locale}
                onChange={(event) => setLocale(event.target.value)}
                disabled={disabled || pending}
              >
                <option value="">Unspecified: no grouping, ISO dates</option>
                <option value="en-US">US: 1,234.56 · MM/DD/YYYY</option>
                <option value="en-GB">UK: 1,234.56 · DD/MM/YYYY</option>
                <option value="de-DE">German: 1.234,56 · DD.MM.YYYY</option>
              </Select>
            </Field>
            <Field id={`${id}-preferred`} label="Preferred account">
              <Select
                value={preferredAccountId}
                onChange={(event) => setPreferredAccountId(event.target.value)}
                disabled={disabled || pending}
              >
                <option value="">No preference</option>
                {accounts
                  .filter((account) => account.status === "active")
                  .map((account) => (
                    <option key={account.id} value={account.id}>
                      {account.name} ({account.currency})
                    </option>
                  ))}
              </Select>
            </Field>
          </div>
        </details>
        <p className="text-muted-foreground text-sm">
          Enter one positive amount, an ISO currency or € / £ / ₹ / ฿, and an
          ISO date, today or yesterday. Select a format for grouped amounts and
          local dates. Use Add transaction for manual entry.
        </p>
        {error && (
          <FormSummary>
            {error.status === 429
              ? "Quick Entry is busy. Wait a minute or use Add transaction. Your text is still here."
              : error.message}
            {error.status === 401 && (
              <a href="/auth/login" className="block min-h-11 p-3">
                Sign in again
              </a>
            )}
          </FormSummary>
        )}
      </form>
      <Sheet
        open={draft !== null}
        onOpenChange={(open) => {
          if (!open) setDraft(null);
        }}
        title="Review Quick Entry"
        description="Edit the suggested fields, then explicitly confirm and save. Your source text stays here if you close."
        dismissible={!saving}
        returnFocus={input}
        fallbackFocus={recoveryFocus}
      >
        {draft && (
          <TransactionPreview
            createRecovery={createRecovery}
            draft={draft}
            onPendingChange={setSaving}
            onAmbiguousCreate={
              onAmbiguousCreate
                ? async (submitted) => {
                    setDraft(null);
                    setSaving(false);
                    await onAmbiguousCreate(submitted);
                  }
                : undefined
            }
            onSaved={(transaction) => {
              setDraft(null);
              setSaving(false);
              setText("");
              onSaved(transaction);
            }}
          />
        )}
      </Sheet>
    </section>
  );
}
