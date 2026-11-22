"use client";
import { useEffect, useRef, useState } from "react";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { FormSummary } from "@/components/ui/field";
import type { Category } from "@/features/onboarding/adapter";
import {
  applyRule,
  disableRule,
  listRules,
  OrganizationError,
  previewRule,
  saveRule,
} from "./adapter";
import { RuleForm } from "./rule-form";
import { RulePreview } from "./rule-preview";
import type { Rule, RuleDraft, RulePreview as Preview } from "./types";

const initialDraft = (categoryId: string): RuleDraft => ({
  name: "",
  matchField: "merchant",
  matchText: "",
  transactionType: "expense",
  categoryId,
  priority: 10,
});

export function RuleManager({
  categories,
  onApplied,
}: {
  categories: Category[];
  onApplied?: () => void;
}) {
  const [rules, setRules] = useState<Rule[] | null>(null);
  const [draft, setDraft] = useState(() =>
    initialDraft(categories[0]?.id ?? ""),
  );
  const [editing, setEditing] = useState<Rule>();
  const [preview, setPreview] = useState<Preview>();
  const [saved, setSaved] = useState<Rule>();
  const [error, setError] = useState<OrganizationError>();
  const [pending, setPending] = useState(false);
  const [notice, setNotice] = useState("");
  const root = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const controller = new AbortController();
    listRules(controller.signal)
      .then(setRules)
      .catch((reason) => {
        if (reason?.name !== "AbortError")
          setError(reason as OrganizationError);
      });
    return () => controller.abort();
  }, []);
  useEffect(() => {
    const field = Object.keys(error?.fields ?? {})[0];
    if (field)
      root.current?.querySelector<HTMLElement>(`[name="${field}"]`)?.focus();
  }, [error]);
  async function run(action: () => Promise<void>) {
    if (pending) return;
    setPending(true);
    setError(undefined);
    setNotice("");
    try {
      await action();
    } catch (reason) {
      setError(reason as OrganizationError);
    } finally {
      setPending(false);
    }
  }
  function change(value: RuleDraft) {
    setDraft(value);
    setPreview(undefined);
    setSaved(undefined);
  }
  if (!rules)
    return error ? (
      <FormSummary>{error.message}</FormSummary>
    ) : (
      <p role="status">Loading rules…</p>
    );
  return (
    <div ref={root} className="min-w-0 space-y-6">
      {error && <FormSummary>{error.message}</FormSummary>}
      {rules.filter((rule) => rule.isEnabled).length ? (
        <ul className="grid min-w-0 gap-3 sm:grid-cols-2">
          {rules
            .filter((rule) => rule.isEnabled)
            .map((rule) => (
              <li key={rule.id}>
                <Card className="space-y-2">
                  <h3 className="font-bold">{rule.name}</h3>
                  <p className="text-muted-foreground text-sm break-words">
                    {rule.matchField} contains “{rule.matchText}”
                  </p>
                  <div className="flex flex-wrap gap-2">
                    <Button
                      variant="ghost"
                      disabled={pending}
                      aria-label={`Edit ${rule.name}`}
                      onClick={() => {
                        setEditing(rule);
                        setDraft({
                          name: rule.name,
                          matchField: rule.matchField,
                          matchText: rule.matchText,
                          transactionType: rule.transactionType,
                          categoryId: rule.categoryId,
                          priority: rule.priority,
                        });
                        setPreview(undefined);
                        setSaved(undefined);
                      }}
                    >
                      Edit
                    </Button>
                    <Button
                      variant="ghost"
                      disabled={pending}
                      aria-label={`Disable ${rule.name}`}
                      onClick={() =>
                        void run(async () => {
                          const disabled = await disableRule(rule);
                          setRules((current) =>
                            current!.map((item) =>
                              item.id === disabled.id ? disabled : item,
                            ),
                          );
                          setNotice("Rule disabled.");
                        })
                      }
                    >
                      Disable
                    </Button>
                  </div>
                </Card>
              </li>
            ))}
        </ul>
      ) : (
        <p>No rules yet.</p>
      )}
      <Button
        variant="ghost"
        disabled={pending}
        onClick={() => {
          setEditing(undefined);
          setSaved(undefined);
          setPreview(undefined);
          setDraft(
            initialDraft(
              categories.find(
                (item) =>
                  item.status === "active" &&
                  item.transactionType === "expense",
              )?.id ?? "",
            ),
          );
          setNotice("New rule ready.");
          setError(undefined);
        }}
      >
        New rule
      </Button>
      <RuleForm
        value={draft}
        categories={categories}
        errors={error?.fields ?? {}}
        pending={pending}
        onChange={change}
        onPreview={() =>
          void run(async () => {
            setPreview(await previewRule(draft));
            setNotice("Preview ready.");
          })
        }
        onSave={() =>
          void run(async () => {
            const result = await saveRule(draft, editing);
            setSaved(result);
            setEditing(result);
            setRules((current) => [
              ...current!.filter((item) => item.id !== result.id),
              result,
            ]);
            setNotice("Rule saved. Review the preview, then apply it.");
          })
        }
      />
      {preview && <RulePreview preview={preview} />}
      <Button
        disabled={pending || !preview || !saved}
        onClick={() =>
          saved &&
          void run(async () => {
            const result = await applyRule(saved.id);
            setNotice(
              `${result.appliedCount} updated · ${result.protectedCount} protected · ${result.shadowedCount} shadowed.`,
            );
            onApplied?.();
          })
        }
      >
        Apply rule
      </Button>
      <p role="status" tabIndex={-1}>
        {notice}
      </p>
    </div>
  );
}
