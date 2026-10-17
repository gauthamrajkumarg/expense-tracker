"use client";
import { useEffect, useId, useRef, useState, type FormEvent } from "react";
import { Button } from "@/components/ui/button";
import { Field, FormSummary } from "@/components/ui/field";
import { Input, controlClass } from "@/components/ui/input";
import { Select } from "@/components/ui/select";
import {
  LedgerError,
  ledgerApi,
  type Account,
  type Category,
} from "@/features/onboarding/adapter";
import {
  focusFeedback,
  requiredErrors,
} from "@/features/onboarding/form-feedback";
import { transactionApi } from "./adapter";
import type {
  CreateRecovery,
  NewTransaction,
  Transaction,
  TransactionDraft,
} from "./types";
function calendarToday() {
  const today = new Date();
  return `${today.getFullYear()}-${String(today.getMonth() + 1).padStart(2, "0")}-${String(today.getDate()).padStart(2, "0")}`;
}
export function TransactionForm({
  initialDraft,
  initialError,
  mode,
  onSaved,
  accounts: suppliedAccounts,
  categories: suppliedCategories,
  onPendingChange,
  onAmbiguousCreate,
  captureReview = false,
  createRecovery,
}: {
  initialDraft?: TransactionDraft;
  initialError?: LedgerError;
  mode: "create" | "edit";
  onSaved: (transaction: Transaction) => void;
  accounts?: Account[];
  categories?: Category[];
  onPendingChange?: (pending: boolean) => void;
  onAmbiguousCreate?: (draft: NewTransaction) => Promise<void> | void;
  captureReview?: boolean;
  createRecovery?: CreateRecovery;
}) {
  const [value, setValue] = useState<Omit<NewTransaction, "operationId">>(
    () => ({
      accountId: initialDraft?.accountId ?? "",
      categoryId: initialDraft?.categoryId ?? "",
      transactionType: initialDraft?.transactionType ?? "expense",
      amount: initialDraft?.amount ?? "",
      occurredOn: initialDraft?.occurredOn ?? calendarToday(),
      note: initialDraft?.note ?? "",
      merchant: initialDraft?.merchant ?? "",
    }),
  );
  const baseline = useRef(value);
  const operationId = useRef<string | null>(null);
  const [latestRecord, setLatestRecord] = useState<Transaction | null>(null);
  const [conflicts, setConflicts] = useState<string[]>([]);
  const [version, setVersion] = useState(initialDraft?.version);
  const [captureCurrency, setCaptureCurrency] = useState(
    initialDraft?.currency,
  );
  const [references, setReferences] = useState<{
    accounts: Account[];
    categories: Category[];
  } | null>(() =>
    suppliedAccounts && suppliedCategories
      ? { accounts: suppliedAccounts, categories: suppliedCategories }
      : null,
  );
  const [reloadedReferences, setReloadedReferences] = useState<{
    accounts: Account[];
    categories: Category[];
  } | null>(null);
  const [error, setError] = useState<LedgerError | null>(initialError ?? null);
  const [referenceError, setReferenceError] = useState<LedgerError | null>(
    null,
  );
  const [attempt, setAttempt] = useState(0);
  const [pending, setPending] = useState(false);
  const [unresolvedCreate, setUnresolvedCreate] = useState(false);
  const [notice, setNotice] = useState("");
  const form = useRef<HTMLFormElement>(null);
  const mounted = useRef(false);
  const saving = useRef(false);
  const id = useId();
  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);
  useEffect(() => {
    let live = true;
    if (suppliedAccounts && suppliedCategories) return;
    Promise.all([ledgerApi.accounts(), ledgerApi.categories()])
      .then(([accounts, categories]) => {
        if (live) {
          setReferences({ accounts, categories });
          setReferenceError(null);
        }
      })
      .catch((error) => {
        if (live) setReferenceError(error as LedgerError);
      });
    return () => {
      live = false;
    };
  }, [suppliedAccounts, suppliedCategories, attempt]);
  useEffect(() => {
    if (error && form.current)
      focusFeedback(form.current, {
        ...error.fields,
        ...(error.fields.currency || error.fields.homeCurrency
          ? {
              accountId: [
                ...(error.fields.accountId ?? []),
                ...(error.fields.currency ?? []),
                ...(error.fields.homeCurrency ?? []),
              ],
            }
          : {}),
      });
  }, [error]);
  const accounts = (
    reloadedReferences?.accounts ??
    suppliedAccounts ??
    references?.accounts ??
    []
  ).filter(
    (account) =>
      account.status === "active" ||
      (mode === "edit" && account.id === value.accountId),
  );
  const categories = (
    reloadedReferences?.categories ??
    suppliedCategories ??
    references?.categories ??
    []
  ).filter(
    (category) =>
      category.transactionType === value.transactionType &&
      (category.status === "active" ||
        (mode === "edit" && category.id === value.categoryId)),
  );
  const selected = accounts.find((account) => account.id === value.accountId);
  function setBusy(busy: boolean) {
    saving.current = busy;
    setPending(busy);
    onPendingChange?.(busy);
  }
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (saving.current || unresolvedCreate) return;
    const fields = requiredErrors(event.currentTarget);
    if (Object.keys(fields).length) {
      setError(new LedgerError(400, fields));
      return;
    }
    setBusy(true);
    setError(null);
    setNotice("");
    // A capture currency hint is checked by the server, never an independent currency choice.
    const body = {
      ...value,
      currency:
        (mode === "create" ? captureCurrency : undefined) ?? selected?.currency,
    };
    const createBody: NewTransaction = {
      ...body,
      operationId: (operationId.current ??= crypto.randomUUID()),
    };
    try {
      if (mode === "create") createRecovery?.retain(createBody);
      const saved =
        mode === "edit" && initialDraft?.id && version !== undefined
          ? await transactionApi.update(initialDraft.id, { ...body, version })
          : mode === "create"
            ? await transactionApi.create(createBody)
            : (() => {
                throw new LedgerError(409);
              })();
      operationId.current = null;
      if (mode === "create") createRecovery?.clear();
      if (mounted.current) onSaved(saved);
    } catch (error) {
      if (
        mode === "create" &&
        error instanceof LedgerError &&
        !error.ambiguousCreate
      )
        createRecovery?.clear();
      if (
        mode === "create" &&
        error instanceof LedgerError &&
        error.ambiguousCreate
      ) {
        setUnresolvedCreate(true);
        try {
          await onAmbiguousCreate?.(createBody);
        } catch {
          // A failed recovery handoff cannot authorize another create.
        }
      }
      if (mounted.current) setError(error as LedgerError);
    } finally {
      if (mounted.current) setBusy(false);
    }
  }
  async function reload() {
    if (saving.current || !initialDraft?.id) return;
    setBusy(true);
    try {
      const [latest, accounts, categories] = await Promise.all([
        transactionApi.get(initialDraft.id),
        ledgerApi.accounts(true),
        ledgerApi.categories(true),
      ]);
      if (mounted.current) {
        setReloadedReferences({ accounts, categories });
        const fields = [
          "accountId",
          "categoryId",
          "transactionType",
          "amount",
          "occurredOn",
          "merchant",
          "note",
        ] as const;
        const merged = { ...value };
        const changed: string[] = [];
        for (const field of fields) {
          const original = baseline.current[field] ?? "";
          const server = latest[field] ?? "";
          if ((value[field] ?? "") === original) merged[field] = server;
          else if (server !== original && server !== value[field])
            changed.push(field);
        }
        setValue(merged);
        baseline.current = Object.fromEntries(
          fields.map((field) => [field, latest[field] ?? ""]),
        ) as Omit<NewTransaction, "operationId">;
        setLatestRecord(latest);
        setConflicts(changed);
        setVersion(latest.version);
        setNotice(
          "Latest version loaded. Fields you did not edit now use the server values. Your edits are preserved; review the latest values before saving again.",
        );
        setError(null);
      }
    } catch (error) {
      if (mounted.current) setError(error as LedgerError);
    } finally {
      if (mounted.current) setBusy(false);
    }
  }
  if (!references && !suppliedAccounts)
    return (
      <div>
        {referenceError ? (
          <>
            <FormSummary>{referenceError.message}</FormSummary>
            <Button
              onClick={() => {
                setReferenceError(null);
                setAttempt((count) => count + 1);
              }}
            >
              Retry form
            </Button>
          </>
        ) : (
          <p role="status">Loading accounts and categories…</p>
        )}
      </div>
    );
  return (
    <form
      ref={form}
      noValidate
      onSubmit={(event) => void submit(event)}
      onKeyDown={(event) => {
        if (
          captureReview &&
          event.key === "Enter" &&
          event.target instanceof HTMLInputElement
        )
          event.preventDefault();
      }}
      className="min-w-0 space-y-5"
      aria-busy={pending}
    >
      {error && (
        <FormSummary>
          {error.message}
          {error.status === 409 && mode === "edit" && (
            <Button
              type="button"
              variant="ghost"
              onClick={() => void reload()}
              disabled={pending}
            >
              Reload latest version
            </Button>
          )}
          {error.status === 401 && (
            <a href="/auth/login" className="block min-h-11 p-3">
              Sign in again
            </a>
          )}
        </FormSummary>
      )}
      {latestRecord && (
        <section
          aria-label="Latest server values"
          className="bg-muted space-y-2 rounded-xl p-4 break-words"
        >
          <h3 className="font-bold">Latest server values</h3>
          <p>
            {latestRecord.transactionType} · {latestRecord.currency}{" "}
            {latestRecord.amount} · {latestRecord.occurredOn}
          </p>
          <p>
            Account:{" "}
            {(suppliedAccounts ?? references?.accounts)?.find(
              (a) => a.id === latestRecord.accountId,
            )?.name ?? latestRecord.accountId}
          </p>
          <p>
            Category:{" "}
            {(suppliedCategories ?? references?.categories)?.find(
              (c) => c.id === latestRecord.categoryId,
            )?.name ?? latestRecord.categoryId}
          </p>
          <p>Merchant: {latestRecord.merchant || "None"}</p>
          <p>Note: {latestRecord.note || "None"}</p>
          {conflicts.length > 0 && (
            <p role="status">
              Both versions changed: {conflicts.join(", ")}. Your values remain
              in the form. Compare them with the server values above before
              saving.
            </p>
          )}
        </section>
      )}
      <fieldset disabled={pending} className="grid min-w-0 gap-5">
        <legend className="sr-only">Transaction details</legend>
        <Field
          id={`${id}-type`}
          label="Type"
          error={error?.fields.transactionType?.join(" ")}
        >
          <Select
            name="transactionType"
            required
            value={value.transactionType}
            onChange={(event) =>
              setValue({
                ...value,
                transactionType: event.target.value,
                categoryId: "",
              })
            }
          >
            <option value="">Choose a type</option>
            <option value="expense">Expense</option>
            <option value="income">Income</option>
          </Select>
        </Field>
        <Field
          id={`${id}-amount`}
          label="Amount"
          hint="Enter a positive decimal amount using a dot."
          error={error?.fields.amount?.join(" ")}
        >
          <Input
            name="amount"
            required
            inputMode="decimal"
            autoComplete="off"
            value={value.amount}
            onChange={(event) =>
              setValue({ ...value, amount: event.target.value })
            }
          />
        </Field>
        <Field
          id={`${id}-account`}
          label="Account"
          error={
            [
              ...(error?.fields.accountId ?? []),
              ...(error?.fields.currency ?? []),
              ...(error?.fields.homeCurrency ?? []),
            ].join(" ") || undefined
          }
        >
          <Select
            name="accountId"
            required
            value={value.accountId}
            onChange={(event) => {
              setValue({ ...value, accountId: event.target.value });
              setCaptureCurrency(undefined);
            }}
          >
            <option value="">Choose an account</option>
            {accounts.map((account) => (
              <option key={account.id} value={account.id}>
                {account.name} ({account.currency})
              </option>
            ))}
          </Select>
        </Field>
        <p className="financial-number font-semibold">
          Account currency: {selected?.currency ?? "Choose an account"}
        </p>
        {mode === "create" && captureCurrency && (
          <p className="text-muted-foreground text-sm">
            Capture currency hint: {captureCurrency}. The selected account
            determines the saved currency; the server checks this hint.
          </p>
        )}
        <Field
          id={`${id}-category`}
          label="Category"
          error={error?.fields.categoryId?.join(" ")}
        >
          <Select
            name="categoryId"
            required
            value={value.categoryId}
            onChange={(event) =>
              setValue({ ...value, categoryId: event.target.value })
            }
          >
            <option value="">Choose a category</option>
            {categories.map((category) => (
              <option key={category.id} value={category.id}>
                {category.name}
              </option>
            ))}
          </Select>
        </Field>
        <Field
          id={`${id}-date`}
          label="Date"
          error={error?.fields.occurredOn?.join(" ")}
        >
          <Input
            name="occurredOn"
            type="date"
            required
            value={value.occurredOn}
            onChange={(event) =>
              setValue({ ...value, occurredOn: event.target.value })
            }
          />
        </Field>
        <Field
          id={`${id}-merchant`}
          label="Merchant (optional)"
          error={error?.fields.merchant?.join(" ")}
        >
          <Input
            name="merchant"
            maxLength={200}
            value={value.merchant ?? ""}
            onChange={(event) =>
              setValue({ ...value, merchant: event.target.value })
            }
          />
        </Field>
        <Field
          id={`${id}-note`}
          label="Note (optional)"
          error={error?.fields.note?.join(" ")}
        >
          <textarea
            name="note"
            rows={3}
            className={controlClass}
            value={value.note ?? ""}
            onChange={(event) =>
              setValue({ ...value, note: event.target.value })
            }
          />
        </Field>
      </fieldset>
      {unresolvedCreate && (
        <p role="status">
          Saving is blocked until the same save is confirmed by the server.
        </p>
      )}
      <Button
        type="submit"
        disabled={pending || unresolvedCreate}
        className="w-full"
      >
        {pending
          ? "Saving…"
          : mode === "edit"
            ? "Save changes"
            : captureReview
              ? "Confirm and save transaction"
              : "Save transaction"}
      </Button>
      <p role="status">{notice}</p>
    </form>
  );
}
