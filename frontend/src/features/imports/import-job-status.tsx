import { useEffect, useRef, useState } from "react";
import { Button } from "@/components/ui/button";
import { importApi, ImportError } from "./adapter";
import type { Job } from "./types";
export function ImportJobStatus({
  job,
  onUpdate,
  onError,
  onRetry,
  busy,
  halted = false,
  sessionSignal,
}: {
  job: Job;
  onUpdate: (job: Job) => void;
  onError: (error: ImportError) => void;
  onRetry: () => void;
  busy: boolean;
  halted?: boolean;
  sessionSignal?: AbortSignal;
}) {
  const [round, setRound] = useState(0);
  const [stopped, setStopped] = useState(false);
  const callbacks = useRef({ onUpdate, onError });
  useEffect(() => {
    callbacks.current = { onUpdate, onError };
  });
  useEffect(() => {
    if (
      halted ||
      sessionSignal?.aborted ||
      (job.state !== "pending" && job.state !== "running")
    )
      return;
    const controller = new AbortController();
    const signal = sessionSignal
      ? AbortSignal.any([controller.signal, sessionSignal])
      : controller.signal;
    let timer: ReturnType<typeof setTimeout>;
    let count = 0;
    async function poll() {
      try {
        const current = await importApi.job(job.id, signal);
        if (signal.aborted) return;
        callbacks.current.onUpdate(current);
        if (current.state !== "pending" && current.state !== "running") return;
        count++;
        if (count >= 12) {
          setStopped(true);
          return;
        }
        timer = setTimeout(
          () => void poll(),
          Math.min(15_000, 1000 * 2 ** count),
        );
      } catch (error) {
        if (!signal.aborted) {
          setStopped(true);
          callbacks.current.onError(error as ImportError);
        }
      }
    }
    timer = setTimeout(() => void poll(), 1000);
    return () => {
      controller.abort();
      clearTimeout(timer);
    };
  }, [job.id, job.state, round, halted, sessionSignal]);
  return (
    <div className="space-y-4">
      <p role="status" className="font-semibold">
        Import {job.state}
        {job.partialSuccess ? " · Partial success" : ""}
      </p>
      <dl className="grid grid-cols-2 gap-3 sm:grid-cols-3">
        {(
          [
            ["Total", job.total],
            ["Pending", job.pending],
            ["Accepted", job.accepted],
            ["Duplicate", job.duplicate],
            ["Rejected", job.rejected],
            ["Corrected accepted (part of accepted)", job.correctedAccepted],
          ] as const
        ).map(([label, value]) => (
          <div key={label} className="rounded-xl border p-3">
            <dt className="text-sm">{label}</dt>
            <dd className="financial-number text-xl font-bold">{value}</dd>
          </div>
        ))}
      </dl>
      {job.partialSuccess && (
        <p>
          Some entries were accepted. They remain in your ledger; retry
          processes only unfinished rows.
        </p>
      )}
      {job.expiresAt && (
        <p>Unfinished rows can be retried until {job.expiresAt}.</p>
      )}
      {job.state === "failed" && (
        <p>
          {job.retryable
            ? "Processing failed. Retry the unfinished rows explicitly."
            : "This import cannot be retried. Review the row outcomes and start a new upload if needed."}
        </p>
      )}
      {stopped && (job.state === "pending" || job.state === "running") && (
        <Button
          disabled={busy}
          onClick={() => {
            setStopped(false);
            setRound((v) => v + 1);
          }}
        >
          Check progress again
        </Button>
      )}
      {job.state === "failed" && job.retryable && (
        <Button disabled={busy} onClick={onRetry}>
          Retry unfinished rows
        </Button>
      )}
      <p className="text-muted-foreground text-sm">
        Progress checks are bounded. Confirmed jobs cannot be canceled or
        undone.
      </p>
    </div>
  );
}
