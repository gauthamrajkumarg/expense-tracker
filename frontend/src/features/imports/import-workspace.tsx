"use client";
import { useCallback, useEffect, useId, useRef, useState } from "react";
import { Button } from "@/components/ui/button";
import { FormSummary } from "@/components/ui/field";
import type { Account, Category } from "@/features/onboarding/adapter";
import { importApi, ImportError } from "./adapter";
import { encodeStatement } from "./upload";
import { UploadStep } from "./upload-step";
import { MappingStep } from "./mapping-step";
import { PreviewStep } from "./preview-step";
import { ImportJobStatus } from "./import-job-status";
import { ImportResults } from "./import-results";
import {
  clearRecovery,
  readRecovery,
  retainRecovery,
  type Recovery,
} from "./recovery";
import type {
  Correction,
  Draft,
  Job,
  Mapping,
  PreviewRequest,
  Profile,
  Results,
  RowPage,
  Source,
  UploadRequest,
} from "./types";
type Props = {
  ownerId: string;
  accounts: Account[];
  categories: Category[];
  onLedgerChanged?: () => void;
};
export function ImportWorkspace(props: Props) {
  return <ImportSession key={props.ownerId} {...props} />;
}
function ImportSession({
  ownerId,
  accounts,
  categories,
  onLedgerChanged,
}: Props) {
  const id = useId();
  const [accountId, setAccount] = useState(
    accounts.find((a) => a.status === "active")?.id ?? "",
  );
  const [sourceId, setSource] = useState("");
  const [sources, setSources] = useState<Source[]>([]);
  const [profiles, setProfiles] = useState<Profile[]>([]);
  const [draft, setDraft] = useState<Draft | null>(null);
  const [page, setPage] = useState<RowPage | null>(null);
  const [job, setJob] = useState<Job | null>(null);
  const [results, setResults] = useState<Results | null>(null);
  const [remapping, setRemapping] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<ImportError | Error | null>(null);
  const [notice, setNotice] = useState("");
  const [recovery, setRecovery] = useState<Recovery | null>(null);
  const pointer = useRef<Recovery | null>(null);
  const [restored, setRestored] = useState(false);
  const [ready, setReady] = useState(false);
  const [viewVersion, setViewVersion] = useState(0);
  const reviewed = useRef(new Map<string, boolean>());
  const uploadBody = useRef<UploadRequest | null>(null);
  const sourceCreateId = useRef<string | null>(null);
  const profileCreateId = useRef<string | null>(null);
  const alive = useRef(false);
  const authStopped = useRef(false);
  const [sessionEnded, setSessionEnded] = useState(false);
  const sessionController = useRef(new AbortController());
  const currentJob = useRef<Job | null>(null);
  const resultsGeneration = useRef(0);
  const resultsController = useRef<AbortController | null>(null);
  const active = useRef(false);
  const heading = useRef<HTMLHeadingElement>(null);
  const feedback = useRef<HTMLDivElement>(null);
  const onChanged = useRef(onLedgerChanged);
  useEffect(() => {
    onChanged.current = onLedgerChanged;
  });
  useEffect(() => {
    alive.current = true;
    if (sessionController.current.signal.aborted)
      sessionController.current = new AbortController();
    void Promise.resolve().then(() => {
      if (!live()) return;
      try {
        const saved = readRecovery(ownerId);
        pointer.current = saved;
        setRecovery(saved);
        setRestored(Boolean(saved));
        setReady(true);
        if (saved?.kind === "upload") {
          setAccount(saved.accountId!);
          setSource(saved.sourceId!);
        }
      } catch {
        setError(
          new Error(
            "This browser could not restore import recovery. Restore session storage and reload before starting another import.",
          ),
        );
      }
    });
    return () => {
      alive.current = false;
      sessionController.current.abort();
      resultsController.current?.abort();
    };
  }, [ownerId, sessionController]);
  function live() {
    return alive.current && !authStopped.current;
  }
  function invalidateResults() {
    resultsGeneration.current++;
    resultsController.current?.abort();
  }
  const reportError = useCallback((reason: unknown) => {
    if (!alive.current || authStopped.current) return;
    if (reason instanceof ImportError && reason.status === 401) {
      authStopped.current = true;
      setSessionEnded(true);
      sessionController.current.abort();
      resultsGeneration.current++;
      resultsController.current?.abort();
    }
    setError(reason instanceof Error ? reason : new ImportError(0));
  }, []);
  useEffect(() => {
    if (notice) heading.current?.focus();
  }, [notice]);
  useEffect(() => {
    if (error)
      feedback.current?.querySelector<HTMLElement>('[role="alert"]')?.focus();
  }, [error]);
  useEffect(() => {
    if (!accountId) return;
    const controller = new AbortController();
    importApi
      .sources(
        accountId,
        AbortSignal.any([controller.signal, sessionController.current.signal]),
      )
      .then((value) => {
        if (live() && !controller.signal.aborted) setSources(value);
      })
      .catch((reason) => {
        if (!controller.signal.aborted) reportError(reason);
      });
    return () => controller.abort();
  }, [accountId, sessionController, reportError]);
  useEffect(() => {
    if (!sourceId) return;
    const controller = new AbortController();
    importApi
      .profiles(
        sourceId,
        AbortSignal.any([controller.signal, sessionController.current.signal]),
      )
      .then((value) => {
        if (live() && !controller.signal.aborted) setProfiles(value);
      })
      .catch((reason) => {
        if (!controller.signal.aborted) reportError(reason);
      });
    return () => controller.abort();
  }, [sourceId, sessionController, reportError]);
  function savePointer(pointer: Recovery) {
    retainRecovery(ownerId, pointer);
    // Keep the current pointer synchronous for error classification before React renders.
    setPointer(pointer);
    if (live()) setRecovery(pointer);
  }
  function setPointer(value: Recovery | null) {
    pointer.current = value;
  }
  function actionNotice(message: string) {
    setNotice(message);
    setViewVersion((v) => v + 1);
  }
  async function action(task: () => Promise<void>, message: string) {
    if (active.current || !ready || !live()) return;
    active.current = true;
    setBusy(true);
    setError(null);
    setNotice("");
    try {
      await task();
      if (live()) actionNotice(message);
    } catch (reason) {
      if (live()) {
        // These statuses are definite rejections. Transport/5xx/401 outcomes keep
        // the original operation for explicit reconciliation after sign-in.
        const saved = pointer.current;
        if (
          reason instanceof ImportError &&
          [400, 404, 409, 410, 413, 415, 429].includes(reason.status) &&
          saved
        ) {
          try {
            if (saved.kind === "upload") {
              clearRecovery(ownerId);
              setPointer(null);
              setRecovery(null);
              uploadBody.current = null;
            } else if (saved.kind === "confirm")
              savePointer({ kind: "draft", resourceId: saved.resourceId });
            else if (saved.kind === "retry")
              savePointer({ kind: "job", resourceId: saved.resourceId });
          } catch {
            /* Keep the recoverable pointer if storage becomes unavailable. */
          }
        }
        reportError(reason);
      }
    } finally {
      active.current = false;
      if (alive.current) setBusy(false);
    }
  }
  function acceptPage(value: RowPage) {
    for (const row of value.rows)
      reviewed.current.set(
        String(row.rowNumber),
        row.excluded ||
          row.identityReview?.code === "source_duplicate" ||
          (row.issues.length === 0 &&
            row.proposal !== null &&
            row.identityReview?.code !== "source_identity_conflict" &&
            (row.candidateTransactionIds.length === 0 ||
              row.duplicateDecision !== "unreviewed")),
      );
    setPage(value);
  }
  async function loadDraft(value: Draft) {
    if (!live()) return;
    if (value.state === "expired") {
      clearRecovery(ownerId);
      setPointer(null);
      setRecovery(null);
      uploadBody.current = null;
      setRestored(false);
      setDraft(null);
      setPage(null);
      reviewed.current.clear();
      throw new ImportError(410);
    }
    setDraft(value);
    setSource(value.sourceId);
    setAccount(value.accountId);
    setRemapping(false);
    setPage(null);
    reviewed.current.clear();
    if (value.state === "prepared") {
      const rows = await importApi.rows(
        value.id,
        undefined,
        sessionController.current.signal,
      );
      if (!live()) return;
      if (String(rows.version) !== String(value.version))
        throw new ImportError(409);
      acceptPage(rows);
    }
  }
  async function loadResults(value: Job, cursor?: string) {
    invalidateResults();
    const generation = resultsGeneration.current;
    const controller = new AbortController();
    resultsController.current = controller;
    try {
      const rows = await importApi.results(
        value.id,
        cursor,
        AbortSignal.any([controller.signal, sessionController.current.signal]),
      );
      if (
        !live() ||
        controller.signal.aborted ||
        generation !== resultsGeneration.current ||
        currentJob.current?.id !== value.id ||
        String(currentJob.current.version) !== String(value.version)
      )
        return;
      if (
        rows.jobId !== value.id ||
        String(rows.version) !== String(value.version)
      )
        throw new ImportError(409);
      setResults(rows);
    } catch (reason) {
      if (
        live() &&
        !controller.signal.aborted &&
        generation === resultsGeneration.current
      )
        reportError(reason);
    }
  }
  async function finishJob(value: Job) {
    if (!live()) return;
    currentJob.current = value;
    setJob(value);
    setDraft(null);
    setPage(null);
    uploadBody.current = null;
    savePointer({ kind: "job", resourceId: value.id });
    setRestored(false);
    await loadResults(value);
    if (live()) onChanged.current?.();
  }
  async function upload(file: File) {
    await action(async () => {
      const base64 = await encodeStatement(file);
      if (!live()) return;
      const pointer =
        recovery?.kind === "upload"
          ? recovery
          : {
              kind: "upload" as const,
              resourceId: crypto.randomUUID(),
              operationId: crypto.randomUUID(),
              accountId,
              sourceId,
            };
      const body: UploadRequest = {
        operationId: pointer.operationId!,
        sourceId: pointer.sourceId!,
        accountId: pointer.accountId!,
        displayFilename: file.name,
        base64,
      };
      uploadBody.current = body;
      savePointer(pointer);
      const value = await importApi.upload(body);
      if (!live()) return;
      savePointer({ kind: "draft", resourceId: value.id });
      setRestored(false);
      uploadBody.current = null;
      await loadDraft(value);
    }, "Statement uploaded. Map your columns.");
  }
  async function replay() {
    if (!recovery) return;
    await action(async () => {
      if (recovery.kind === "upload") {
        if (!uploadBody.current)
          throw new Error(
            "Select the original file again below to recover this upload with the same operation. A different file will be rejected by the server.",
          );
        const value = await importApi.upload(uploadBody.current);
        if (!live()) return;
        savePointer({ kind: "draft", resourceId: value.id });
        uploadBody.current = null;
        setRestored(false);
        await loadDraft(value);
      } else if (recovery.kind === "confirm" || recovery.kind === "retry") {
        const body = {
          operationId: recovery.operationId!,
          version: recovery.version!,
        };
        const value = await (recovery.kind === "confirm"
          ? importApi.confirm(recovery.resourceId, body)
          : importApi.retry(recovery.resourceId, body));
        await finishJob(value);
      } else if (recovery.kind === "job") {
        await finishJob(
          await importApi.job(
            recovery.resourceId,
            sessionController.current.signal,
          ),
        );
      } else {
        const value = await importApi.draft(
          recovery.resourceId,
          sessionController.current.signal,
        );
        if (!live()) return;
        setRestored(false);
        await loadDraft(value);
      }
    }, "Import restored. Review the current server state.");
  }
  async function prepare(request: PreviewRequest) {
    if (!draft) return;
    await action(async () => {
      const value = await importApi.preview(draft.id, request);
      if (live()) await loadDraft(value);
    }, "Preview prepared. Review statement.");
  }
  async function correct(correction: Correction) {
    if (!draft) return;
    await action(async () => {
      const value = await importApi.correct(draft.id, {
        version: draft.version,
        rows: [correction],
      });
      if (live()) await loadDraft(value);
    }, "Row review saved. Review the updated preview.");
  }
  async function confirm() {
    if (!draft) return;
    await action(async () => {
      const pointer: Recovery = {
        kind: "confirm",
        resourceId: draft.id,
        operationId: crypto.randomUUID(),
        version: draft.version,
      };
      savePointer(pointer);
      await finishJob(
        await importApi.confirm(draft.id, {
          operationId: pointer.operationId!,
          version: draft.version,
        }),
      );
    }, "Import confirmed. Review progress and results.");
  }
  async function retry() {
    if (!job) return;
    await action(async () => {
      invalidateResults();
      setResults(null);
      const pointer: Recovery = {
        kind: "retry",
        resourceId: job.id,
        operationId: crypto.randomUUID(),
        version: job.version,
      };
      savePointer(pointer);
      await finishJob(
        await importApi.retry(job.id, {
          operationId: pointer.operationId!,
          version: job.version,
        }),
      );
    }, "Retry requested. Review progress and results.");
  }
  const uncertain =
    recovery?.kind === "upload" ||
    recovery?.kind === "confirm" ||
    recovery?.kind === "retry";
  const unauthorized = sessionEnded;
  const title = job
    ? job.state === "pending" || job.state === "running"
      ? "Import progress"
      : "Import results"
    : draft
      ? draft.state === "uploaded" || remapping
        ? "Map your columns"
        : "Review statement"
      : "Import a statement";
  return (
    <section
      id="imports"
      aria-labelledby={id}
      className="bg-card min-w-0 space-y-5 rounded-2xl border p-4 [overflow-wrap:anywhere] sm:p-6"
      aria-busy={busy}
    >
      <h2 id={id} ref={heading} tabIndex={-1} className="text-2xl font-bold">
        {title}
      </h2>
      <p role="status">{notice}</p>
      <div ref={feedback}>
        {error && (
          <FormSummary>
            <p>{error.message}</p>
            {unauthorized && (
              <a
                href="/auth/login"
                className="inline-flex min-h-11 items-center py-2 underline"
              >
                Sign in again
              </a>
            )}
            {!unauthorized && !uncertain && recovery && (
              <Button
                variant="ghost"
                disabled={busy}
                onClick={() => void replay()}
              >
                Reload current import
              </Button>
            )}
          </FormSummary>
        )}
      </div>
      {ready && recovery && (restored || uncertain) && (
        <div className="space-y-3 rounded-xl border p-4">
          <p>
            {uncertain
              ? "The request may already have succeeded. Nothing will be submitted automatically. Retry the same operation to establish its result."
              : "A previous import is available for this signed-in owner. Restore its current server state."}
          </p>
          {recovery.kind === "upload" && !uploadBody.current && (
            <p>
              Files are never stored in this browser. Select the original CSV
              again to retry the same upload.
            </p>
          )}
          <Button disabled={busy || unauthorized} onClick={() => void replay()}>
            {uncertain ? "Retry same operation" : "Restore previous import"}
          </Button>
        </div>
      )}
      {ready &&
        !job &&
        !draft &&
        (!uncertain || recovery?.kind === "upload") && (
          <UploadStep
            accounts={accounts}
            accountId={accountId}
            sources={sources}
            sourceId={sourceId}
            busy={busy || unauthorized}
            locked={Boolean(uncertain && uploadBody.current)}
            identityLocked={recovery?.kind === "upload"}
            onAccount={(value) => {
              setAccount(value);
              setSource("");
              setSources([]);
              setProfiles([]);
            }}
            onSource={(value) => {
              setSource(value);
              setProfiles([]);
            }}
            onUpload={(file) => void upload(file)}
            onSaveSource={(label, existing) =>
              void action(async () => {
                sourceCreateId.current ??= crypto.randomUUID();
                const body = {
                  id: existing?.id ?? sourceCreateId.current,
                  accountId,
                  label,
                  version: existing?.version ?? 0,
                };
                const value = await (existing
                  ? importApi.updateSource(body)
                  : importApi.createSource(body));
                if (!live()) return;
                sourceCreateId.current = null;
                setSources((current) => [
                  ...current.filter((s) => s.id !== value.id),
                  value,
                ]);
                setSource(value.id);
              }, "Import source saved.")
            }
            onArchiveSource={(source) =>
              void action(async () => {
                await importApi.deleteSource(source);
                if (live()) {
                  setSources((current) =>
                    current.filter((s) => s.id !== source.id),
                  );
                  setSource("");
                }
              }, "Import source archived.")
            }
          />
        )}
      {draft && !job && !uncertain && (
        <fieldset disabled={busy || unauthorized} className="min-w-0 space-y-5">
          {draft.state === "uploaded" || remapping ? (
            <MappingStep
              key={draft.id}
              draft={draft}
              categories={categories}
              profiles={profiles}
              busy={busy}
              onPreview={(request) => void prepare(request)}
              onSaveProfile={(
                label: string,
                mapping: Mapping,
                existing?: Profile,
              ) =>
                void action(async () => {
                  profileCreateId.current ??= crypto.randomUUID();
                  const body = {
                    id: existing?.id ?? profileCreateId.current,
                    sourceId: draft.sourceId,
                    mapping,
                    label,
                    version: existing?.version ?? 0,
                  };
                  const value = await (existing
                    ? importApi.updateProfile(body)
                    : importApi.createProfile(body));
                  if (!live()) return;
                  profileCreateId.current = null;
                  setProfiles((current) => [
                    ...current.filter((p) => p.id !== value.id),
                    value,
                  ]);
                }, "Mapping profile saved.")
              }
              onDeleteProfile={(profile) =>
                void action(async () => {
                  await importApi.deleteProfile(profile);
                  if (live())
                    setProfiles((current) =>
                      current.filter((p) => p.id !== profile.id),
                    );
                }, "Mapping profile deleted.")
              }
            />
          ) : (
            <PreviewStep
              key={`${draft.id}:${draft.version}:${viewVersion}`}
              draft={draft}
              page={page}
              categories={categories}
              busy={busy}
              allReviewed={
                reviewed.current.size === Number(draft.rowCount) &&
                [...reviewed.current.values()].every(Boolean)
              }
              onCorrect={(row) => void correct(row)}
              onConfirm={() => void confirm()}
              onRemap={() => {
                setRemapping(true);
                actionNotice("Change the mapping, then prepare a new preview.");
              }}
              onPage={(cursor) =>
                void action(async () => {
                  const value = await importApi.rows(
                    draft.id,
                    cursor,
                    sessionController.current.signal,
                  );
                  if (live()) {
                    if (String(value.version) !== String(draft.version))
                      throw new ImportError(409);
                    acceptPage(value);
                  }
                }, "Preview page loaded.")
              }
            />
          )}
          <Button
            variant="ghost"
            disabled={busy}
            onClick={() =>
              void action(async () => {
                await importApi.cancel(draft);
                if (!live()) return;
                clearRecovery(ownerId);
                setRecovery(null);
                setDraft(null);
                setPage(null);
                reviewed.current.clear();
              }, "Draft canceled. Its temporary statement data has been removed.")
            }
          >
            Cancel draft
          </Button>
        </fieldset>
      )}
      {job && (
        <div className="space-y-5">
          <ImportJobStatus
            key={job.id}
            job={job}
            halted={sessionEnded}
            sessionSignal={sessionController.current.signal}
            busy={busy || Boolean(uncertain) || unauthorized}
            onRetry={() => void retry()}
            onUpdate={(value) => {
              if (!live() || currentJob.current?.id !== value.id) return;
              currentJob.current = value;
              setJob(value);
              if (value.state === "completed" || value.state === "failed") {
                void loadResults(value);
                onChanged.current?.();
              }
            }}
            onError={reportError}
          />
          <ImportResults
            page={results}
            busy={busy || unauthorized}
            onPage={(cursor) =>
              void action(async () => {
                await loadResults(job, cursor);
              }, "Results page loaded.")
            }
          />
        </div>
      )}
      {((job && !uncertain) ||
        (error instanceof ImportError && error.status === 410)) && (
        <Button
          variant="ghost"
          disabled={busy || unauthorized}
          onClick={() =>
            void action(async () => {
              invalidateResults();
              currentJob.current = null;
              clearRecovery(ownerId);
              setRecovery(null);
              setRestored(false);
              setDraft(null);
              setPage(null);
              setJob(null);
              setResults(null);
              uploadBody.current = null;
            }, "Ready for another statement.")
          }
        >
          Start another statement
        </Button>
      )}
    </section>
  );
}
