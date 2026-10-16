"use client";
import { useEffect, useId, useRef, useState } from "react";
import { Button } from "@/components/ui/button";
import { Dialog } from "@/components/ui/dialog";
import { Sheet } from "@/components/ui/sheet";
import { FormSummary } from "@/components/ui/field";
import { FinancialAmount } from "@/components/ui/financial-amount";
import {
  LedgerError,
  ledgerApi,
  type Account,
  type Category,
} from "@/features/onboarding/adapter";
import { transactionApi } from "./adapter";
import { TransactionFilters, useTransactionUrl } from "./transaction-filters";
import { TransactionForm } from "./transaction-form";
import { TransactionList } from "./transaction-list";
import { QuickEntry } from "./quick-entry";
import { LedgerSummaries } from "./ledger-summaries";
import type { Transaction, TransactionPage } from "./types";
export function TransactionWorkspace({ revision = 0 }: { revision?: number }) {
  const { search, query, navigate } = useTransactionUrl();
  const [references, setReferences] = useState<{
    accounts: Account[];
    categories: Category[];
  } | null>(null);
  const [result, setResult] = useState<{
    key: string;
    page?: TransactionPage;
    error?: LedgerError;
  } | null>(null);
  const [referenceError, setReferenceError] = useState<LedgerError | null>(
    null,
  );
  const [attempt, setAttempt] = useState(0);
  const [referenceAttempt, setReferenceAttempt] = useState(0);
  const [editor, setEditor] = useState<Transaction | "create" | null>(null);
  const [deleting, setDeleting] = useState<Transaction | null>(null);
  const [deleteError, setDeleteError] = useState<LedgerError | null>(null);
  const [pending, setPending] = useState(false);
  const [notice, setNotice] = useState("");
  const trigger = useRef<HTMLElement | null>(null);
  const add = useRef<HTMLButtonElement>(null);
  const deletingBusy = useRef(false);
  const mounted = useRef(false);
  const id = useId();
  const requestKey = `${search}:${attempt}`;
  const loading = result?.key !== requestKey;
  const page = loading ? undefined : result?.page;
  const error = loading ? undefined : result?.error;
  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);
  useEffect(() => {
    let live = true;
    Promise.all([ledgerApi.accounts(true), ledgerApi.categories(true)])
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
  }, [referenceAttempt, revision]);
  useEffect(() => {
    const controller = new AbortController();
    transactionApi
      .list({ ...query, limit: query.limit ?? 50 }, controller.signal)
      .then((page) => {
        if (!controller.signal.aborted) setResult({ key: requestKey, page });
      })
      .catch((error) => {
        if (!controller.signal.aborted)
          setResult({ key: requestKey, error: error as LedgerError });
      });
    return () => controller.abort();
    // The query is derived entirely from the URL string.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [search, attempt]);
  function refresh(message: string) {
    setNotice(message);
    setAttempt((count) => count + 1);
  }
  async function reconcileAmbiguousCreate() {
    try {
      const page = await transactionApi.list({ limit: 50 });
      if (!mounted.current) return;
      navigate(
        {
          accountId: "",
          categoryId: "",
          transactionType: "",
          currency: "",
          from: "",
          to: "",
          cursor: "",
          limit: "",
          query: "",
        },
        false,
      );
      const nextAttempt = attempt + 1;
      setAttempt(nextAttempt);
      setResult({ key: `:${nextAttempt}`, page });
      setNotice(
        "Recent transactions reloaded. Check the list before adding this transaction again.",
      );
    } catch {
      if (mounted.current)
        setNotice(
          "Recent transactions could not be reloaded. Reload the page before adding this transaction again.",
        );
    }
  }
  function openEditor(
    transaction: Transaction | "create",
    button: HTMLElement,
  ) {
    trigger.current = button;
    setPending(false);
    setNotice("");
    setReferenceAttempt((count) => count + 1);
    setEditor(transaction);
  }
  async function remove() {
    if (!deleting || deletingBusy.current) return;
    deletingBusy.current = true;
    setPending(true);
    setDeleteError(null);
    try {
      await transactionApi.remove(deleting);
      if (mounted.current) {
        trigger.current = add.current;
        setDeleting(null);
        if (query.cursor) navigate({ cursor: "" }, false);
        refresh("Transaction deleted.");
      }
    } catch (error) {
      const ledgerError = error as LedgerError;
      if (
        ledgerError.status === 0 ||
        ledgerError.status === 404 ||
        ledgerError.status >= 500
      ) {
        try {
          const page = await transactionApi.list({ limit: 50 });
          let latest: Transaction | undefined;
          try {
            latest = await transactionApi.get(deleting.id);
          } catch (verificationError) {
            if ((verificationError as LedgerError).status !== 404)
              throw verificationError;
          }
          if (!mounted.current) return;
          navigate(
            {
              accountId: "",
              categoryId: "",
              transactionType: "",
              currency: "",
              from: "",
              to: "",
              cursor: "",
              limit: "",
              query: "",
            },
            false,
          );
          const nextAttempt = attempt + 1;
          setAttempt(nextAttempt);
          setResult({ key: `:${nextAttempt}`, page });
          if (latest) {
            setDeleting(latest);
            setDeleteError(
              new LedgerError(
                ledgerError.status,
                {},
                "We could not confirm whether this transaction was deleted. Recent transactions were reloaded; review the item before trying again.",
              ),
            );
          } else {
            trigger.current = add.current;
            setDeleting(null);
            setDeleteError(null);
            setNotice(
              "Recent transactions reloaded. The transaction is no longer present.",
            );
          }
        } catch {
          if (mounted.current)
            setDeleteError(
              new LedgerError(
                ledgerError.status,
                {},
                "We could not confirm whether this transaction was deleted, and recent transactions could not be reloaded. Reload the page before trying again.",
              ),
            );
        }
      } else if (mounted.current) setDeleteError(ledgerError);
    } finally {
      deletingBusy.current = false;
      if (mounted.current) setPending(false);
    }
  }
  async function reloadDelete() {
    if (!deleting || deletingBusy.current) return;
    deletingBusy.current = true;
    setPending(true);
    try {
      const latest = await transactionApi.get(deleting.id);
      if (mounted.current) {
        setDeleting(latest);
        setDeleteError(null);
        setNotice(
          "Latest transaction loaded. Review it before deleting again.",
        );
      }
    } catch (error) {
      if (mounted.current) setDeleteError(error as LedgerError);
    } finally {
      deletingBusy.current = false;
      if (mounted.current) setPending(false);
    }
  }
  return (
    <section aria-labelledby={`${id}-heading`} className="min-w-0 space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2 id={`${id}-heading`} className="text-2xl font-bold">
            Transactions
          </h2>
          <p className="text-muted-foreground mt-2">
            Every amount stays in its account’s currency. No combined currency
            totals.
          </p>
        </div>
        <Button
          ref={add}
          disabled={!references}
          onClick={(event) => openEditor("create", event.currentTarget)}
        >
          Add transaction
        </Button>
      </div>
      <QuickEntry
        accounts={references?.accounts}
        disabled={!references || editor !== null || deleting !== null}
        onAmbiguousCreate={reconcileAmbiguousCreate}
        onSaved={() => {
          if (query.cursor) navigate({ cursor: "" }, false);
          refresh("Transaction saved.");
        }}
      />
      <LedgerSummaries revision={`${attempt}:${revision}`} />
      {references && (
        <TransactionFilters
          query={query}
          errors={error?.fields}
          {...references}
          onChange={(changes) => {
            setNotice("");
            navigate(changes);
          }}
        />
      )}
      {referenceError && (
        <>
          <FormSummary>{referenceError.message}</FormSummary>
          {referenceError.status === 401 ? (
            <Button asChild>
              <a href="/auth/login">Sign in again</a>
            </Button>
          ) : (
            <Button
              onClick={() => {
                setReferenceError(null);
                setReferenceAttempt((count) => count + 1);
              }}
            >
              Retry accounts and categories
            </Button>
          )}
        </>
      )}
      {(loading || (!references && !referenceError)) && (
        <p role="status">Loading transactions, accounts and categories…</p>
      )}
      {error && (
        <>
          <FormSummary>
            {error.status === 400
              ? `Review your filters. ${Object.values(error.fields).flat().join(" ") || "Check the date range and search, or clear filters to start again."}`
              : error.message}
          </FormSummary>
          {error.status === 401 ? (
            <Button asChild>
              <a href="/auth/login">Sign in again</a>
            </Button>
          ) : (
            <Button onClick={() => setAttempt((count) => count + 1)}>
              Retry transactions
            </Button>
          )}
        </>
      )}
      {!loading && references && page && (
        <>
          <TransactionList
            transactions={page.items}
            {...references}
            onEdit={openEditor}
            onDelete={(transaction, button) => {
              trigger.current = button;
              setDeleteError(null);
              setNotice("");
              setPending(false);
              setDeleting(transaction);
            }}
          />
          <nav aria-label="Transaction pages" className="flex flex-wrap gap-3">
            {query.cursor && (
              <Button
                variant="ghost"
                onClick={() => navigate({ cursor: "" }, false)}
              >
                First page
              </Button>
            )}
            {page.nextCursor && (
              <Button
                onClick={() => navigate({ cursor: page.nextCursor! }, false)}
              >
                Next page
              </Button>
            )}
          </nav>
        </>
      )}
      {notice && <p role="status">{notice}</p>}
      <Sheet
        open={editor !== null}
        onOpenChange={(open) => {
          if (!open) setEditor(null);
        }}
        title={editor === "create" ? "Add transaction" : "Edit transaction"}
        description="Save an income or expense to your ledger. The account determines its currency."
        returnFocus={trigger}
        fallbackFocus={add}
        dismissible={!pending}
      >
        {editor !== null && references && (
          <TransactionForm
            key={editor === "create" ? "create" : editor.id}
            mode={editor === "create" ? "create" : "edit"}
            initialDraft={editor === "create" ? undefined : editor}
            {...references}
            onPendingChange={setPending}
            onAmbiguousCreate={reconcileAmbiguousCreate}
            onSaved={() => {
              trigger.current = add.current;
              setPending(false);
              setEditor(null);
              setReferenceAttempt((count) => count + 1);
              if (query.cursor) navigate({ cursor: "" }, false);
              refresh("Transaction saved.");
            }}
          />
        )}
      </Sheet>
      <Dialog
        open={deleting !== null}
        onOpenChange={(open) => {
          if (!open) setDeleting(null);
        }}
        title="Delete this transaction?"
        description="This removes the transaction from your ledger. Review its details before confirming."
        returnFocus={trigger}
        fallbackFocus={add}
        dismissible={!pending}
      >
        {deleting && (
          <>
            <p>
              {deleting.occurredOn} ·{" "}
              {references?.accounts.find(
                (item) => item.id === deleting.accountId,
              )?.name ?? "Unavailable account"}{" "}
              ·{" "}
              {references?.categories.find(
                (item) => item.id === deleting.categoryId,
              )?.name ?? "Unavailable category"}
            </p>
            <FinancialAmount
              amount={deleting.amount}
              currency={deleting.currency}
              direction={
                deleting.transactionType === "income" ? "income" : "expense"
              }
              className="break-all"
            />
            {deleting.note && <p>{deleting.note}</p>}
            {deleting.merchant && <p>Merchant: {deleting.merchant}</p>}
            {deleteError && (
              <FormSummary>
                {deleteError.message}
                {deleteError.status === 409 && (
                  <Button
                    variant="ghost"
                    disabled={pending}
                    onClick={() => void reloadDelete()}
                  >
                    Reload before deleting
                  </Button>
                )}
                {deleteError.status === 401 && (
                  <a href="/auth/login" className="block min-h-11 p-3">
                    Sign in again
                  </a>
                )}
              </FormSummary>
            )}
            {notice && <p role="status">{notice}</p>}
            <div className="flex flex-wrap gap-3">
              <Button
                variant="ghost"
                disabled={pending}
                onClick={() => setDeleting(null)}
              >
                Keep transaction
              </Button>
              <Button
                className="bg-destructive text-destructive-foreground"
                disabled={pending}
                onClick={() => void remove()}
              >
                {pending ? "Deleting…" : "Delete transaction"}
              </Button>
            </div>
          </>
        )}
      </Dialog>
    </section>
  );
}
