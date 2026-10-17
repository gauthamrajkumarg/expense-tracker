"use client";
import { useId, useRef, useState, useSyncExternalStore } from "react";
import { Field } from "@/components/ui/field";
import { Select } from "@/components/ui/select";
import { Input } from "@/components/ui/input";
import { Button } from "@/components/ui/button";
import { Sheet } from "@/components/ui/sheet";
import type {
  Account,
  Category,
  FieldErrors,
} from "@/features/onboarding/adapter";
import type { TransactionQuery } from "./types";
const keys = [
  "accountId",
  "categoryId",
  "transactionType",
  "currency",
  "from",
  "to",
  "cursor",
  "limit",
  "query",
] as const;
export function parseTransactionQuery(search: string): TransactionQuery {
  const params = new URLSearchParams(search);
  return Object.fromEntries(
    keys.flatMap((key) => (params.get(key) ? [[key, params.get(key)!]] : [])),
  );
}
export function transactionSearch(
  search: string,
  changes: TransactionQuery,
  resetCursor = true,
) {
  const params = new URLSearchParams(search);
  if (resetCursor) params.delete("cursor");
  for (const [key, value] of Object.entries(changes)) {
    if (value === undefined || value === "") params.delete(key);
    else params.set(key, String(value));
  }
  return params.toString();
}
const eventName = "ledger-filter-navigation";
const subscribe = (listener: () => void) => {
  window.addEventListener("popstate", listener);
  window.addEventListener(eventName, listener);
  return () => {
    window.removeEventListener("popstate", listener);
    window.removeEventListener(eventName, listener);
  };
};
export function useTransactionUrl() {
  const search = useSyncExternalStore(
    subscribe,
    () => window.location.search,
    () => "",
  );
  function navigate(changes: TransactionQuery, resetCursor = true) {
    const next = transactionSearch(
      window.location.search,
      changes,
      resetCursor,
    );
    window.history.pushState(
      null,
      "",
      `${window.location.pathname}${next ? `?${next}` : ""}${window.location.hash}`,
    );
    window.dispatchEvent(new Event(eventName));
  }
  return { search, query: parseTransactionQuery(search), navigate };
}
type FilterProps = {
  query: TransactionQuery;
  accounts: Account[];
  categories: Category[];
  onChange: (changes: TransactionQuery) => void;
  errors?: FieldErrors;
};
export function TransactionFilters(props: FilterProps) {
  const [open, setOpen] = useState(false);
  const trigger = useRef<HTMLButtonElement>(null);
  return (
    <>
      <div className="md:hidden">
        <Button ref={trigger} onClick={() => setOpen(true)}>
          Open filters
        </Button>
      </div>
      <div className="hidden md:block">
        {!open && <FilterControls {...props} />}
      </div>
      <Sheet
        open={open}
        onOpenChange={setOpen}
        title="Filter transactions"
        description="Choose filters to search your history. Changes apply immediately."
        returnFocus={trigger}
      >
        <FilterControls {...props} />
        <Button onClick={() => setOpen(false)}>Done filtering</Button>
      </Sheet>
    </>
  );
}
function FilterControls({
  query,
  accounts,
  categories,
  onChange,
  errors,
}: FilterProps) {
  const id = useId();
  const compatible = categories.filter(
    (item) =>
      !query.transactionType || item.transactionType === query.transactionType,
  );
  const currencies = [...new Set(accounts.map((account) => account.currency))];
  if (query.currency && !currencies.includes(query.currency))
    currencies.push(query.currency);
  return (
    <fieldset className="bg-card grid min-w-0 gap-4 rounded-2xl border p-4 sm:grid-cols-2 xl:grid-cols-3">
      <legend className="px-2 font-bold">Filter transactions</legend>
      <Field id={`${id}-account`} label="Filter account">
        <Select
          value={query.accountId ?? ""}
          onChange={(event) => onChange({ accountId: event.target.value })}
        >
          <option value="">All accounts</option>
          {query.accountId &&
            !accounts.some((item) => item.id === query.accountId) && (
              <option value={query.accountId}>Unavailable account</option>
            )}
          {accounts.map((account) => (
            <option key={account.id} value={account.id}>
              {account.name} ({account.currency})
            </option>
          ))}
        </Select>
      </Field>
      <Field id={`${id}-type`} label="Filter type">
        <Select
          value={query.transactionType ?? ""}
          onChange={(event) =>
            onChange({ transactionType: event.target.value, categoryId: "" })
          }
        >
          <option value="">All types</option>
          <option value="expense">Expense</option>
          <option value="income">Income</option>
        </Select>
      </Field>
      <Field id={`${id}-category`} label="Filter category">
        <Select
          value={query.categoryId ?? ""}
          onChange={(event) => onChange({ categoryId: event.target.value })}
        >
          <option value="">All categories</option>
          {query.categoryId &&
            !compatible.some((item) => item.id === query.categoryId) && (
              <option value={query.categoryId}>Unavailable category</option>
            )}
          {compatible.map((category) => (
            <option key={category.id} value={category.id}>
              {category.name}
            </option>
          ))}
        </Select>
      </Field>
      <Field id={`${id}-currency`} label="Filter currency">
        <Select
          value={query.currency ?? ""}
          onChange={(event) => onChange({ currency: event.target.value })}
        >
          <option value="">All currencies (shown separately)</option>
          {currencies.map((currency) => (
            <option key={currency} value={currency}>
              {currency}
            </option>
          ))}
        </Select>
      </Field>
      <Field
        id={`${id}-search`}
        label="Search merchant or note"
        error={errors?.query?.join(" ")}
      >
        <Input
          type="search"
          name="query"
          maxLength={100}
          value={query.query ?? ""}
          onChange={(event) => onChange({ query: event.target.value })}
        />
      </Field>
      <Field
        id={`${id}-from`}
        label="From date"
        error={errors?.from?.join(" ")}
      >
        <Input
          type="date"
          value={query.from ?? ""}
          onChange={(event) => onChange({ from: event.target.value })}
        />
      </Field>
      <Field id={`${id}-to`} label="To date" error={errors?.to?.join(" ")}>
        <Input
          type="date"
          value={query.to ?? ""}
          onChange={(event) => onChange({ to: event.target.value })}
        />
      </Field>
      <Button
        type="button"
        variant="ghost"
        onClick={() =>
          onChange({
            accountId: "",
            categoryId: "",
            transactionType: "",
            currency: "",
            from: "",
            to: "",
            limit: "",
            query: "",
          })
        }
      >
        Clear filters
      </Button>
    </fieldset>
  );
}
