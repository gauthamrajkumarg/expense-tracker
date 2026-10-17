"use client";
import { useEffect, useId, useRef, useState, type FormEvent } from "react";
import { Field, FormSummary } from "@/components/ui/field";
import { Input } from "@/components/ui/input";
import { Select } from "@/components/ui/select";
import { Button } from "@/components/ui/button";
import {
  LedgerError,
  ledgerApi,
  type Account,
  type FieldErrors,
  type NewAccount,
} from "@/features/onboarding/adapter";
import {
  focusFeedback,
  requiredErrors,
} from "@/features/onboarding/form-feedback";

export function AccountFields({
  value,
  onChange,
  errors = {},
}: {
  value: NewAccount;
  onChange: (value: NewAccount) => void;
  errors?: FieldErrors;
}) {
  const id = useId();
  return (
    <fieldset className="grid min-w-0 gap-5 sm:grid-cols-2">
      <legend className="mb-4 font-bold">Your account</legend>
      <Field
        id={`${id}-name`}
        label="Account name"
        error={errors.name?.join(" ")}
      >
        <Input
          name="name"
          autoComplete="off"
          required
          value={value.name}
          onChange={(event) => onChange({ ...value, name: event.target.value })}
        />
      </Field>
      <Field
        id={`${id}-type`}
        label="Account type"
        error={errors.type?.join(" ")}
      >
        <Select
          name="type"
          required
          value={value.type}
          onChange={(event) => onChange({ ...value, type: event.target.value })}
        >
          <option value="bank">Bank</option>
          <option value="cash">Cash</option>
        </Select>
      </Field>
      <Field
        id={`${id}-currency`}
        label="Account currency"
        hint="One currency per account. Enter its ISO code, such as THB, USD, or EUR. This stays fixed after creation."
        error={errors.currency?.join(" ")}
      >
        <Input
          name="currency"
          autoCapitalize="characters"
          autoComplete="off"
          required
          value={value.currency}
          onChange={(event) =>
            onChange({ ...value, currency: event.target.value })
          }
        />
      </Field>
      <Field
        id={`${id}-balance`}
        label="Opening balance"
        hint="Start at 0, or enter a decimal amount using a dot. This starting amount stays fixed."
        error={errors.openingBalance?.join(" ")}
      >
        <Input
          name="openingBalance"
          inputMode="decimal"
          required
          value={value.openingBalance}
          onChange={(event) =>
            onChange({ ...value, openingBalance: event.target.value })
          }
        />
      </Field>
    </fieldset>
  );
}
export function AccountForm({
  initialCurrency,
  onCreated,
  onReloaded,
}: {
  initialCurrency: string;
  onCreated: (account: Account) => void;
  onReloaded?: (accounts: Account[]) => void;
}) {
  const [value, setValue] = useState<NewAccount>({
    name: "",
    type: "bank",
    currency: initialCurrency,
    openingBalance: "0",
  });
  const [error, setError] = useState<LedgerError | null>(null);
  const [pending, setPending] = useState(false);
  const form = useRef<HTMLFormElement>(null);
  const saved = useRef<HTMLParagraphElement>(null);
  const [notice, setNotice] = useState("");
  useEffect(() => {
    if (error && form.current) focusFeedback(form.current, error.fields);
  }, [error]);
  useEffect(() => {
    if (notice) saved.current?.focus();
  }, [notice]);
  async function reload() {
    if (pending) return;
    setPending(true);
    setNotice("");
    try {
      const accounts = await ledgerApi.accounts(true);
      onReloaded?.(accounts);
      setError(null);
      setNotice(
        "Latest accounts loaded. Review your account name before saving again.",
      );
    } catch (error) {
      setError(error as LedgerError);
    } finally {
      setPending(false);
    }
  }
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending) return;
    const fields = requiredErrors(event.currentTarget);
    if (Object.keys(fields).length) {
      setError(new LedgerError(400, fields));
      return;
    }
    setPending(true);
    setError(null);
    setNotice("");
    try {
      const account = await ledgerApi.createAccount(value);
      onCreated(account);
      setValue({
        name: "",
        type: "bank",
        currency: initialCurrency,
        openingBalance: "0",
      });
      setNotice("Account added.");
    } catch (error) {
      setError(error as LedgerError);
    } finally {
      setPending(false);
    }
  }
  return (
    <form
      ref={form}
      noValidate
      onSubmit={(event) => void submit(event)}
      className="max-w-2xl space-y-5"
      aria-busy={pending}
    >
      {error && (
        <FormSummary>
          {error.message}
          {error.status === 409 && (
            <Button
              type="button"
              variant="ghost"
              disabled={pending}
              onClick={() => void reload()}
            >
              Reload accounts
            </Button>
          )}
          {error.status === 401 && (
            <a href="/auth/login" className="block min-h-11 p-3">
              Sign in again
            </a>
          )}
        </FormSummary>
      )}
      <fieldset disabled={pending} className="min-w-0">
        <AccountFields
          value={value}
          onChange={setValue}
          errors={error?.fields}
        />
      </fieldset>
      <Button type="submit" disabled={pending}>
        {pending ? "Adding account…" : "Add account"}
      </Button>
      <p role="status" ref={saved} tabIndex={-1}>
        {notice}
      </p>
    </form>
  );
}
