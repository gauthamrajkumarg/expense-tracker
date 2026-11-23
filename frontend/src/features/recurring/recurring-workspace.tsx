"use client";
import { useEffect, useState } from "react";
import { Button } from "@/components/ui/button";
import { FormSummary } from "@/components/ui/field";
import { LedgerError } from "@/features/onboarding/adapter";
import { recurringApi } from "./adapter";
import { RecurringCard } from "./recurring-card";
import type { RecurringOverview } from "./types";

export function RecurringWorkspace() {
  const [includeDismissed, setIncludeDismissed] = useState(false);
  const [attempt, setAttempt] = useState(0);
  const [result, setResult] = useState<{
    key: string;
    data?: RecurringOverview;
    error?: LedgerError;
  }>();
  const [notice, setNotice] = useState("");
  const key = `${includeDismissed}:${attempt}`;
  useEffect(() => {
    const controller = new AbortController();
    recurringApi
      .list(includeDismissed, controller.signal)
      .then((data) => setResult({ key, data }))
      .catch((error) => {
        if (!controller.signal.aborted)
          setResult({ key, error: error as LedgerError });
      });
    return () => controller.abort();
  }, [includeDismissed, key]);
  const current = result?.key === key ? result : undefined;
  const changed = (message: string) => {
    setNotice(message);
    setAttempt((value) => value + 1);
  };
  if (!current) return <p role="status">Loading recurring obligations…</p>;
  if (current.error)
    return (
      <>
        <FormSummary>{current.error.message}</FormSummary>
        <Button onClick={() => setAttempt((v) => v + 1)}>
          Retry recurring items
        </Button>
      </>
    );
  const data = current.data!;
  const section = (
    title: string,
    items: RecurringOverview["likely"],
    empty: string,
  ) => (
    <section className="space-y-3">
      <h2 className="text-2xl font-bold">{title}</h2>
      {items.length ? (
        <ul className="grid min-w-0 gap-4 lg:grid-cols-2">
          {items.map((item) => (
            <li key={item.fingerprint}>
              <RecurringCard candidate={item} onChanged={changed} />
            </li>
          ))}
        </ul>
      ) : (
        <p>{empty}</p>
      )}
    </section>
  );
  return (
    <div className="min-w-0 space-y-8">
      {section(
        "Confirmed obligations",
        data.confirmed,
        "No confirmed recurring obligations yet.",
      )}
      {section(
        "Likely recurring",
        data.likely,
        "No likely recurring expenses found.",
      )}
      <label className="flex min-h-11 items-center gap-3">
        <input
          type="checkbox"
          checked={includeDismissed}
          onChange={(event) => setIncludeDismissed(event.target.checked)}
        />{" "}
        Show dismissed candidates
      </label>
      {includeDismissed &&
        section(
          "Dismissed candidates",
          data.dismissed,
          "No dismissed candidates.",
        )}
      {notice && <p role="status">{notice}</p>}
    </div>
  );
}
