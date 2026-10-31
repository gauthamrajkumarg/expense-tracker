import { useId, type FormEvent } from "react";
import { Button } from "@/components/ui/button";
import { Field } from "@/components/ui/field";
import { Input } from "@/components/ui/input";
import { Select } from "@/components/ui/select";
import type { Category } from "@/features/onboarding/adapter";
import type { RuleDraft, RuleFieldErrors } from "./types";

export function RuleForm({
  value,
  categories,
  errors,
  pending,
  onChange,
  onPreview,
  onSave,
}: {
  value: RuleDraft;
  categories: Category[];
  errors: RuleFieldErrors;
  pending: boolean;
  onChange: (value: RuleDraft) => void;
  onPreview: () => void;
  onSave: () => void;
}) {
  const id = useId();
  const submit = (event: FormEvent) => event.preventDefault();
  return (
    <form
      noValidate
      onSubmit={submit}
      className="grid min-w-0 gap-4 sm:grid-cols-2"
      aria-busy={pending}
    >
      <Field id={`${id}-name`} label="Rule name" error={errors.name?.join(" ")}>
        <Input
          name="name"
          required
          value={value.name}
          onChange={(event) => onChange({ ...value, name: event.target.value })}
        />
      </Field>
      <Field
        id={`${id}-field`}
        label="Match field"
        error={errors.matchField?.join(" ")}
      >
        <Select
          name="matchField"
          value={value.matchField}
          onChange={(event) =>
            onChange({ ...value, matchField: event.target.value })
          }
        >
          <option value="merchant">Merchant</option>
          <option value="description">Description</option>
        </Select>
      </Field>
      <Field
        id={`${id}-text`}
        label="Matching text"
        error={errors.matchText?.join(" ")}
      >
        <Input
          name="matchText"
          required
          value={value.matchText}
          onChange={(event) =>
            onChange({ ...value, matchText: event.target.value })
          }
        />
      </Field>
      <Field
        id={`${id}-category`}
        label="Category"
        error={errors.categoryId?.join(" ")}
      >
        <Select
          name="categoryId"
          value={value.categoryId}
          onChange={(event) =>
            onChange({ ...value, categoryId: event.target.value })
          }
        >
          {categories
            .filter(
              (item) =>
                item.status === "active" &&
                item.transactionType === value.transactionType,
            )
            .map((item) => (
              <option key={item.id} value={item.id}>
                {item.name}
              </option>
            ))}
        </Select>
      </Field>
      <Field
        id={`${id}-type`}
        label="Transaction type"
        error={errors.transactionType?.join(" ")}
      >
        <Select
          name="transactionType"
          value={value.transactionType}
          onChange={(event) => {
            const transactionType = event.target.value;
            onChange({
              ...value,
              transactionType,
              categoryId:
                categories.find(
                  (item) =>
                    item.status === "active" &&
                    item.transactionType === transactionType,
                )?.id ?? "",
            });
          }}
        >
          <option value="expense">Expense</option>
          <option value="income">Income</option>
        </Select>
      </Field>
      <Field
        id={`${id}-priority`}
        label="Priority"
        error={errors.priority?.join(" ")}
      >
        <Input
          name="priority"
          type="number"
          value={value.priority}
          onChange={(event) =>
            onChange({ ...value, priority: Number(event.target.value) })
          }
        />
      </Field>
      <div className="flex flex-wrap items-end gap-2 sm:col-span-2">
        <Button
          type="button"
          variant="ghost"
          disabled={pending}
          onClick={onPreview}
        >
          Preview matches
        </Button>
        <Button type="button" disabled={pending} onClick={onSave}>
          Save rule
        </Button>
      </div>
    </form>
  );
}
