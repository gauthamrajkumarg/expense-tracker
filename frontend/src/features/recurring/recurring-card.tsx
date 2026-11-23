"use client";
import { useState } from "react";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Field, FormSummary } from "@/components/ui/field";
import { LedgerError } from "@/features/onboarding/adapter";
import { recurringApi } from "./adapter";
import type { RecurringCandidate } from "./types";

export function RecurringCard({
  candidate,
  onChanged,
}: {
  candidate: RecurringCandidate;
  onChanged: (message: string) => void;
}) {
  const [name, setName] = useState(candidate.displayName);
  const [cadence, setCadence] = useState(candidate.cadence);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<LedgerError>();
  const amount = candidate.isVariableAmount
    ? `${candidate.currency} ${candidate.minimumAmount}–${candidate.maximumAmount}`
    : `${candidate.currency} ${candidate.medianAmount}`;
  async function decide(state: "confirmed" | "dismissed", corrected = false) {
    if (pending) return;
    setPending(true);
    setError(undefined);
    try {
      await recurringApi.put(candidate.fingerprint, {
        state,
        displayName: corrected ? name.trim() || null : null,
        correctedCadence: corrected ? cadence : null,
        expectedVersion: candidate.decisionVersion ?? undefined,
      });
      onChanged(
        state === "dismissed"
          ? "Recurring candidate dismissed."
          : "Recurring obligation confirmed.",
      );
    } catch (reason) {
      setError(reason as LedgerError);
    } finally {
      setPending(false);
    }
  }
  async function reset() {
    if (pending || candidate.decisionVersion == null) return;
    setPending(true);
    setError(undefined);
    try {
      await recurringApi.reset(
        candidate.fingerprint,
        candidate.decisionVersion,
      );
      onChanged("Recurring decision reset.");
    } catch (reason) {
      setError(reason as LedgerError);
    } finally {
      setPending(false);
    }
  }
  return (
    <Card className="min-w-0 space-y-4">
      <div className="flex min-w-0 flex-wrap items-start justify-between gap-3">
        <div className="min-w-0">
          <h3 className="font-bold break-words">{candidate.displayName}</h3>
          <p className="financial-number mt-1 text-lg">{amount}</p>
        </div>
        <p className="rounded-full border px-3 py-1 text-sm">
          {candidate.cadence}
        </p>
      </div>
      <p>
        Next expected:{" "}
        <time dateTime={candidate.nextExpectedDate}>
          {candidate.nextExpectedDate}
        </time>
      </p>
      <p className="text-muted-foreground text-sm">
        {candidate.occurrenceCount} occurrences ·{" "}
        {candidate.confidenceExplanation}
      </p>
      {error && (
        <FormSummary>
          {error.status === 409
            ? "This decision changed. Reload recurring items and try again."
            : error.message}
        </FormSummary>
      )}
      <details>
        <summary className="min-h-11 cursor-pointer p-2 font-semibold">
          Review evidence
        </summary>
        <ul className="space-y-2">
          {candidate.evidence.map((item) => (
            <li key={item.transactionId} className="rounded-lg border p-2">
              <time dateTime={item.occurredOn}>{item.occurredOn}</time> ·{" "}
              {item.currency} {item.amount}
            </li>
          ))}
        </ul>
      </details>
      <details>
        <summary className="min-h-11 cursor-pointer p-2 font-semibold">
          Correct name or cadence
        </summary>
        <div className="space-y-3 pt-2">
          <Field id={`${candidate.fingerprint}-name`} label="Display name">
            <input
              className="border-input bg-background min-h-11 w-full rounded-md border px-3"
              value={name}
              maxLength={200}
              onChange={(event) => setName(event.target.value)}
            />
          </Field>
          <Field id={`${candidate.fingerprint}-cadence`} label="Cadence">
            <select
              className="border-input bg-background min-h-11 w-full rounded-md border px-3"
              value={cadence}
              onChange={(event) => setCadence(event.target.value)}
            >
              {["weekly", "monthly", "quarterly", "yearly"].map((value) => (
                <option key={value}>{value}</option>
              ))}
            </select>
          </Field>
          <Button
            disabled={pending}
            onClick={() => void decide("confirmed", true)}
          >
            Save correction
          </Button>
        </div>
      </details>
      <div className="flex flex-wrap gap-2">
        {candidate.decisionState === "undecided" ? (
          <>
            <Button disabled={pending} onClick={() => void decide("confirmed")}>
              Confirm
            </Button>
            <Button
              variant="ghost"
              disabled={pending}
              onClick={() => void decide("dismissed")}
            >
              Dismiss
            </Button>
          </>
        ) : (
          <Button
            variant="ghost"
            disabled={pending}
            onClick={() => void reset()}
          >
            Reset to undecided
          </Button>
        )}
      </div>
    </Card>
  );
}
