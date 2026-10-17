"use client";
import { useEffect, useId, useRef, useState, type FormEvent } from "react";
import { Button } from "@/components/ui/button";
import { Field, FormSummary } from "@/components/ui/field";
import { Input } from "@/components/ui/input";
import { Dialog } from "@/components/ui/dialog";
import {
  ledgerApi,
  LedgerError,
  type Account,
} from "@/features/onboarding/adapter";
import {
  focusFeedback,
  requiredErrors,
} from "@/features/onboarding/form-feedback";
export function AccountMaintenance({
  account,
  onChanged,
}: {
  account: Account;
  onChanged: (account: Account) => void;
}) {
  const [editing, setEditing] = useState(false);
  const [current, setCurrent] = useState(account);
  const [name, setName] = useState(account.name);
  const [confirm, setConfirm] = useState(false);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<LedgerError | null>(null);
  const [notice, setNotice] = useState("");
  const form = useRef<HTMLFormElement>(null);
  const input = useRef<HTMLInputElement>(null);
  const archive = useRef<HTMLButtonElement>(null);
  const manage = useRef<HTMLButtonElement>(null);
  const status = useRef<HTMLParagraphElement>(null);
  const busy = useRef(false);
  const id = useId();
  useEffect(() => {
    if (error && form.current && !confirm)
      focusFeedback(form.current, error.fields);
  }, [error, confirm]);
  useEffect(() => {
    if (editing) input.current?.focus();
  }, [editing]);
  async function mutate(archiving: boolean) {
    if (busy.current) return;
    busy.current = true;
    setPending(true);
    setError(null);
    setNotice("");
    try {
      const saved = archiving
        ? await ledgerApi.archiveAccount(current)
        : await ledgerApi.updateAccount(current.id, {
            name,
            version: current.version,
          });
      setCurrent(saved);
      onChanged(saved);
      setConfirm(false);
      setNotice(
        archiving
          ? "Account archived. Historical transactions keep their account label."
          : "Account name saved.",
      );
    } catch (error) {
      setError(error as LedgerError);
    } finally {
      busy.current = false;
      setPending(false);
    }
  }
  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const fields = requiredErrors(event.currentTarget);
    if (Object.keys(fields).length) {
      setError(new LedgerError(400, fields));
      return;
    }
    void mutate(false);
  }
  async function reload() {
    if (busy.current) return;
    busy.current = true;
    setPending(true);
    try {
      const latest = (await ledgerApi.accounts(true)).find(
        (item) => item.id === current.id,
      );
      if (!latest) throw new LedgerError(404);
      setCurrent(latest);
      onChanged(latest);
      setError(null);
      setNotice(
        `Latest account name: ${latest.name}. Status: ${latest.status}. Review your draft before retrying.`,
      );
    } catch (error) {
      setError(error as LedgerError);
    } finally {
      busy.current = false;
      setPending(false);
    }
  }
  const feedback = error && (
    <FormSummary>
      {error.message}
      {error.status === 409 && (
        <Button type="button" disabled={pending} onClick={() => void reload()}>
          Reload account
        </Button>
      )}
      {error.status === 401 && (
        <a href="/auth/login" className="block min-h-11 p-3">
          Sign in again
        </a>
      )}
    </FormSummary>
  );
  return (
    <div className="space-y-3">
      <Button
        ref={manage}
        variant="ghost"
        disabled={pending || current.status === "archived"}
        onClick={() => setEditing(!editing)}
        aria-label={`Manage ${account.name}`}
      >
        {current.status === "archived" ? "Archived" : "Manage account"}
      </Button>
      {editing && current.status === "active" && (
        <form
          aria-label="Account maintenance"
          ref={form}
          noValidate
          onSubmit={save}
          aria-busy={pending}
          className="space-y-3"
        >
          {!confirm && feedback}
          <Field
            id={`${id}-name`}
            label="Account name"
            error={error?.fields.name?.join(" ")}
          >
            <Input
              ref={input}
              name="name"
              required
              maxLength={100}
              value={name}
              disabled={pending}
              onChange={(event) => setName(event.target.value)}
            />
          </Field>
          <p className="text-muted-foreground text-sm">
            Currency and opening balance are fixed. Record a transaction to
            correct the balance.
          </p>
          <Button type="submit" disabled={pending}>
            Save account name
          </Button>
          <Button
            ref={archive}
            type="button"
            variant="ghost"
            disabled={pending}
            onClick={() => {
              setConfirm(true);
              setError(null);
            }}
          >
            Archive account
          </Button>
        </form>
      )}
      <p role="status" ref={status} tabIndex={-1}>
        {notice}
      </p>
      <Dialog
        open={confirm}
        onOpenChange={setConfirm}
        title="Archive account?"
        description="Historical transactions remain visible. This account will no longer be available for new transactions."
        returnFocus={archive}
        fallbackFocus={status}
        dismissible={!pending}
      >
        <p>
          {current.name} · {current.currency}
        </p>
        {feedback}
        {notice && <p>{notice}</p>}
        <Button
          disabled={pending || current.status !== "active"}
          onClick={() => void mutate(true)}
        >
          Confirm archive
        </Button>
        <Button
          disabled={pending}
          variant="ghost"
          onClick={() => setConfirm(false)}
        >
          Keep account
        </Button>
      </Dialog>
    </div>
  );
}
