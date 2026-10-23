"use client";

import { useEffect, useRef, useState } from "react";
import { Button } from "@/components/ui/button";
import { LedgerError } from "@/features/onboarding/adapter";
import { transactionApi } from "./adapter";
import type { RecalculationResult } from "./types";

type Operation = {
  id: string;
  incomingCursor: string | null;
  nextCursor: string | null;
  result: RecalculationResult | null;
  target: string;
  phase:
    | "pending"
    | "partial"
    | "next"
    | "complete"
    | "uncertain"
    | "unauthorized"
    | "failed";
  message?: string;
};

type ResumeMetadata = Pick<Operation, "id" | "incomingCursor" | "target">;
const recoveryMessage =
  "A previous page may have been processed. Retry the same operation and incoming page to recover its result safely.";
const processedStorageMessage =
  "This page was processed, but this browser could not retain its updated recovery details. The results below are saved on the server. Restore session storage before retrying this same page safely.";
const storageMessage =
  "This browser could not retain your recalculation for recovery. Restore session storage before retrying; no new request was sent.";

function recoveryKey(ownerId?: string) {
  return ownerId ? `expense-tracker:pending-recalculation:${ownerId}` : null;
}

function restore(ownerId?: string): {
  operation: Operation | null;
  error: string;
} {
  const key = recoveryKey(ownerId);
  if (!key) return { operation: null, error: storageMessage };
  try {
    const saved = sessionStorage.getItem(key);
    if (!saved) return { operation: null, error: "" };
    const value: unknown = JSON.parse(saved);
    if (
      !value ||
      typeof value !== "object" ||
      !("id" in value) ||
      typeof value.id !== "string" ||
      !/^[\da-f]{8}(-[\da-f]{4}){3}-[\da-f]{12}$/i.test(value.id) ||
      !("incomingCursor" in value) ||
      !(
        value.incomingCursor === null ||
        typeof value.incomingCursor === "string"
      ) ||
      !("target" in value) ||
      typeof value.target !== "string" ||
      !/^[A-Z]{3}$/.test(value.target)
    )
      throw new Error("Invalid retained recalculation");
    return {
      operation: {
        id: value.id,
        incomingCursor: value.incomingCursor,
        nextCursor: null,
        result: null,
        target: value.target,
        phase: "uncertain",
        message: recoveryMessage,
      },
      error: "",
    };
  } catch {
    return { operation: null, error: storageMessage };
  }
}

function retain(ownerId: string | undefined, page: ResumeMetadata) {
  const key = recoveryKey(ownerId);
  if (!key) throw new Error(storageMessage);
  try {
    sessionStorage.setItem(
      key,
      JSON.stringify({
        id: page.id,
        incomingCursor: page.incomingCursor,
        target: page.target,
      } satisfies ResumeMetadata),
    );
  } catch {
    throw new Error(storageMessage);
  }
}

function clearRetained(ownerId?: string) {
  const key = recoveryKey(ownerId);
  if (!key) return;
  try {
    sessionStorage.removeItem(key);
  } catch {
    // A completed page may be safely replayed if storage cannot be cleared.
  }
}

export function RecalculationPanel({
  homeCurrency,
  ownerId,
  onRefresh,
}: {
  homeCurrency: string;
  ownerId?: string;
  onRefresh: () => void;
}) {
  const [confirming, setConfirming] = useState(false);
  const [operation, setOperation] = useState<Operation | null>(null);
  const [recoveryError, setRecoveryError] = useState("");
  const [recoveredOwner, setRecoveredOwner] = useState<string | undefined>(
    undefined,
  );
  const [recoveryReady, setRecoveryReady] = useState(false);
  const headingRef = useRef<HTMLHeadingElement>(null);
  const operationRef = useRef<Operation | null>(null);
  const ownerRef = useRef(ownerId);
  const mounted = useRef(false);
  const controller = useRef<AbortController | null>(null);
  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
      controller.current?.abort();
    };
  }, []);
  useEffect(() => {
    let live = true;
    ownerRef.current = ownerId;
    controller.current?.abort();
    const recovered = restore(ownerId);
    operationRef.current = recovered.operation;
    void Promise.resolve().then(() => {
      if (!live) return;
      setOperation(recovered.operation);
      setRecoveryError(recovered.error);
      setRecoveredOwner(ownerId);
      setRecoveryReady(true);
      setConfirming(false);
    });
    return () => {
      live = false;
      controller.current?.abort();
    };
  }, [ownerId]);

  function update(next: Operation) {
    operationRef.current = next;
    setOperation(next);
  }

  function setConfirmation(value: boolean) {
    headingRef.current?.focus();
    setConfirming(value);
  }

  async function run(page: Operation) {
    if (!recoveryReady || recoveredOwner !== ownerId) return;
    if (operationRef.current?.phase === "pending") return;
    // Move focus before replacing the initiating control. The heading survives
    // every phase; later responses/refreshes never take focus from other work.
    headingRef.current?.focus();
    try {
      retain(ownerId, page);
      setRecoveryError("");
    } catch {
      setRecoveryError(storageMessage);
      return;
    }
    const pending = { ...page, phase: "pending" as const, message: undefined };
    update(pending);
    const requestOwner = ownerId;
    const requestController = new AbortController();
    controller.current = requestController;
    try {
      const result = await transactionApi.recalculate(
        { operationId: page.id, cursor: page.incomingCursor, limit: 50 },
        requestController.signal,
      );
      if (
        !mounted.current ||
        ownerRef.current !== requestOwner ||
        requestController.signal.aborted
      )
        return;
      const resolved: Operation = {
        ...pending,
        result,
        nextCursor: result.nextCursor,
        target: result.targetCurrency,
        phase:
          Number(result.failed) > 0
            ? "partial"
            : result.nextCursor
              ? "next"
              : "complete",
      };
      if (resolved.phase === "complete") clearRetained(requestOwner);
      else {
        try {
          retain(requestOwner, resolved);
        } catch {
          setRecoveryError(processedStorageMessage);
        }
      }
      update(resolved);
      onRefresh();
    } catch (error) {
      if (
        !mounted.current ||
        ownerRef.current !== requestOwner ||
        requestController.signal.aborted
      )
        return;
      const ledgerError = error as LedgerError;
      update({
        ...pending,
        phase:
          ledgerError.status === 401
            ? "unauthorized"
            : ledgerError.status === 0 || ledgerError.status >= 500
              ? "uncertain"
              : "failed",
        message:
          ledgerError.status === 401
            ? "Your sign-in expired. This operation is paused. Sign in again before continuing."
            : ledgerError.status === 429
              ? "The page limit was reached. Wait before manually retrying this same page."
              : ledgerError.status === 0 || ledgerError.status >= 500
                ? "We could not confirm this page. Retry the same operation and incoming page to recover its result safely."
                : ledgerError.message,
      });
    } finally {
      if (controller.current === requestController) controller.current = null;
    }
  }

  function confirm() {
    if (operationRef.current && operationRef.current.phase !== "complete")
      return;
    const page: Operation = {
      id: crypto.randomUUID(),
      incomingCursor: null,
      nextCursor: null,
      result: null,
      target: homeCurrency,
      phase: "next",
    };
    setConfirming(false);
    void run(page);
  }

  return (
    <section
      aria-label="Recalculate normalized values"
      className="bg-card min-w-0 space-y-3 rounded-2xl border p-4 sm:p-5"
    >
      <h3
        ref={headingRef}
        tabIndex={-1}
        className="font-bold focus-visible:outline-2 focus-visible:outline-offset-4"
      >
        Recalculate normalized values
      </h3>
      <p className="text-muted-foreground text-sm">
        Existing snapshots keep their original home-currency basis until you
        explicitly recalculate. Your original transaction amounts and currencies
        stay unchanged.
      </p>
      {recoveryError && <p role="alert">{recoveryError}</p>}
      {(!recoveryReady || recoveredOwner !== ownerId) && (
        <p role="status">Checking for a pending recalculation…</p>
      )}
      {recoveryReady &&
        recoveredOwner === ownerId &&
        !recoveryError &&
        !operation &&
        !confirming && (
          <Button variant="ghost" onClick={() => setConfirmation(true)}>
            Recalculate values
          </Button>
        )}
      {recoveryReady &&
        recoveredOwner === ownerId &&
        !recoveryError &&
        operation?.phase === "complete" &&
        !confirming && (
          <Button variant="ghost" onClick={() => setConfirmation(true)}>
            Recalculate values again
          </Button>
        )}
      {recoveryReady &&
        recoveredOwner === ownerId &&
        !recoveryError &&
        confirming && (
          <div className="space-y-3 rounded-lg border p-3">
            <p>
              Recalculate all your transactions in bounded pages toward{" "}
              {homeCurrency}. This includes transactions beyond the current
              filters or visible page. Originals stay unchanged.
            </p>
            <div className="flex flex-wrap gap-2">
              <Button onClick={confirm}>Confirm recalculation</Button>
              <Button variant="ghost" onClick={() => setConfirmation(false)}>
                Cancel
              </Button>
            </div>
          </div>
        )}
      {recoveryReady && recoveredOwner === ownerId && operation && (
        <div aria-live="polite" className="space-y-3">
          <p>
            Operation target {operation.target}.{" "}
            {operation.target !== homeCurrency &&
              `Your current home currency is ${homeCurrency}; this operation keeps its original target.`}
          </p>
          {operation.phase === "pending" && (
            <p role="status">Processing one page of up to 50 transactions…</p>
          )}
          {operation.result && (
            <div>
              <p className="font-medium">
                Latest page result (replays replace this page; counts are not
                cumulative)
              </p>
              <ul className="flex flex-wrap gap-x-4 gap-y-1 text-sm">
                <li>Available: {operation.result.available}</li>
                <li>Same currency: {operation.result.sameCurrency}</li>
                <li>Stale: {operation.result.stale}</li>
                <li>Unavailable: {operation.result.unavailable}</li>
                <li>Failed: {operation.result.failed}</li>
              </ul>
            </div>
          )}
          {operation.phase === "partial" && (
            <p role="alert">
              Some transactions in this page failed. Retry this same page before
              continuing, or explicitly continue to the next page.
            </p>
          )}
          {operation.phase === "uncertain" && (
            <p role="alert">{operation.message}</p>
          )}
          {operation.phase === "failed" && (
            <p role="alert">{operation.message}</p>
          )}
          {operation.phase === "unauthorized" && (
            <>
              <p role="alert">{operation.message}</p>
              <a
                href="/auth/login"
                className="inline-flex min-h-11 items-center p-2 underline focus-visible:outline-2"
              >
                Sign in again
              </a>
            </>
          )}
          {operation.phase === "complete" && (
            <p role="status">This recalculation is complete.</p>
          )}
          {(operation.phase === "partial" ||
            operation.phase === "uncertain" ||
            operation.phase === "failed") && (
            <Button variant="ghost" onClick={() => void run(operation)}>
              Retry same page
            </Button>
          )}
          {(operation.phase === "next" ||
            (operation.phase === "partial" && operation.nextCursor)) &&
            operation.nextCursor && (
              <Button
                onClick={() =>
                  void run({
                    ...operation,
                    incomingCursor: operation.nextCursor,
                    nextCursor: null,
                    result: null,
                  })
                }
              >
                {operation.phase === "partial"
                  ? "Continue next page despite failures"
                  : "Continue to next page"}
              </Button>
            )}
        </div>
      )}
    </section>
  );
}
