"use client";
import { useEffect, useId, useRef, useState, type FormEvent } from "react";
import { Field, FormSummary } from "@/components/ui/field";
import { Input } from "@/components/ui/input";
import { Select } from "@/components/ui/select";
import { Button } from "@/components/ui/button";
import {
  LedgerError,
  ledgerApi,
  type Category,
} from "@/features/onboarding/adapter";
import {
  focusFeedback,
  requiredErrors,
} from "@/features/onboarding/form-feedback";

export function CategoryManager({
  initialCategories,
  onChanged,
}: {
  initialCategories: Category[];
  onChanged?: () => void;
}) {
  const [categories, setCategories] = useState(initialCategories);
  const [editing, setEditing] = useState<Category | null>(null);
  const [name, setName] = useState("");
  const [type, setType] = useState("expense");
  const [error, setError] = useState<LedgerError | null>(null);
  const [pending, setPending] = useState(false);
  const [notice, setNotice] = useState("");
  const form = useRef<HTMLFormElement>(null);
  const status = useRef<HTMLParagraphElement>(null);
  const input = useRef<HTMLInputElement>(null);
  const id = useId();
  useEffect(() => {
    if (error && form.current) focusFeedback(form.current, error.fields);
  }, [error]);
  useEffect(() => {
    if (notice) status.current?.focus();
  }, [notice]);
  async function mutate(action: () => Promise<Category>, message: string) {
    if (pending) return;
    setPending(true);
    setError(null);
    setNotice("");
    try {
      const result = await action();
      setCategories((current) => [
        ...current.filter((item) => item.id !== result.id),
        result,
      ]);
      setEditing(null);
      setName("");
      setType("expense");
      setNotice(message);
      onChanged?.();
    } catch (error) {
      setError(error as LedgerError);
    } finally {
      setPending(false);
    }
  }
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const fields = requiredErrors(event.currentTarget);
    if (Object.keys(fields).length) {
      setError(new LedgerError(400, fields));
      return;
    }
    void mutate(
      () =>
        editing
          ? ledgerApi.updateCategory(editing.id, {
              name,
              transactionType: type,
              version: editing.version,
              icon: editing.icon,
              colorToken: editing.colorToken,
            })
          : ledgerApi.createCategory({ name, transactionType: type }),
      editing ? "Category saved." : "Category added.",
    );
  }
  async function reload() {
    if (pending) return;
    setPending(true);
    setNotice("");
    try {
      const latest = await ledgerApi.categories();
      setCategories(latest);
      if (editing)
        setEditing(
          latest.find(
            (item) => item.id === editing.id && item.status === "active",
          ) ?? null,
        );
      setError(null);
      setNotice(
        "Latest categories loaded. Review your values before saving again.",
      );
      onChanged?.();
    } catch (error) {
      setError(error as LedgerError);
    } finally {
      setPending(false);
    }
  }
  return (
    <div className="space-y-6">
      <ul className="grid min-w-0 gap-3 sm:grid-cols-2">
        {categories
          .filter((item) => item.status === "active")
          .map((item) => (
            <li
              key={item.id}
              className="bg-card min-w-0 space-y-2 rounded-2xl border p-4"
            >
              <p className="font-bold">{item.name}</p>
              <p className="text-muted-foreground text-sm">
                {item.isSystemDefault ? "System default" : "Personal"} ·{" "}
                {item.transactionType === "income" ? "Income" : "Expense"}
              </p>
              {!item.isSystemDefault && (
                <div className="flex flex-wrap gap-2">
                  <Button
                    variant="ghost"
                    disabled={pending}
                    aria-label={`Edit ${item.name}`}
                    onClick={() => {
                      setEditing(item);
                      setName(item.name);
                      setType(item.transactionType);
                      setError(null);
                      setNotice("");
                      input.current?.focus();
                    }}
                  >
                    Edit
                  </Button>
                  <Button
                    variant="ghost"
                    disabled={pending}
                    aria-label={`Archive ${item.name}`}
                    onClick={() =>
                      void mutate(
                        () => ledgerApi.archiveCategory(item),
                        "Category archived.",
                      )
                    }
                  >
                    Archive
                  </Button>
                </div>
              )}
            </li>
          ))}
      </ul>
      <form
        ref={form}
        noValidate
        onSubmit={submit}
        className="max-w-2xl space-y-5"
        aria-busy={pending}
      >
        <h3 className="font-bold">
          {editing ? "Edit category" : "Add a personal category"}
        </h3>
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
                Reload categories
              </Button>
            )}
            {error.status === 401 && (
              <a href="/auth/login" className="block min-h-11 p-3">
                Sign in again
              </a>
            )}
          </FormSummary>
        )}
        <fieldset
          disabled={pending}
          className="grid min-w-0 gap-5 sm:grid-cols-2"
        >
          <Field
            id={`${id}-name`}
            label="Category name"
            error={error?.fields.name?.join(" ")}
          >
            <Input
              ref={input}
              name="name"
              required
              value={name}
              onChange={(event) => setName(event.target.value)}
            />
          </Field>
          <Field
            id={`${id}-type`}
            label="Transaction type"
            error={error?.fields.transactionType?.join(" ")}
          >
            <Select
              name="transactionType"
              value={type}
              onChange={(event) => setType(event.target.value)}
            >
              <option value="expense">Expense</option>
              <option value="income">Income</option>
            </Select>
          </Field>
        </fieldset>
        <div className="flex flex-wrap gap-2">
          <Button type="submit" disabled={pending}>
            {pending ? "Saving…" : editing ? "Save category" : "Add category"}
          </Button>
          {editing && (
            <Button
              type="button"
              variant="ghost"
              disabled={pending}
              onClick={() => {
                setEditing(null);
                setName("");
                setError(null);
                input.current?.focus();
              }}
            >
              Cancel edit
            </Button>
          )}
        </div>
      </form>
      <p role="status" ref={status} tabIndex={-1}>
        {notice}
      </p>
    </div>
  );
}
