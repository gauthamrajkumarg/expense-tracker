# Statement import operations

Sprint 4 generic CSV import is implemented on this branch; final integration acceptance and owner approval remain pending. No production deployment is included.

## Supported input and review

Choose one active account and an owned source for each file. Reuse the same source for that bank/export history; mapping profiles belong to the source and changing a profile does not reset duplicate history. A new source creates a separate identity scope.

Input is UTF-8 CSV with an optional BOM, comma delimiter and one header record. LF/CRLF, quoted fields, doubled quotes and quoted newlines are supported. Malformed quoting, inconsistent column counts, NUL/binary input and unsupported encoding are rejected. There is no delimiter, locale or date guessing. Blank/repeated headers are shown with column ordinals; mappings use numeric column indexes.

| Bound                                | Limit                   |
| ------------------------------------ | ----------------------- |
| Decoded CSV / JSON upload body       | 2 MiB / 3 MiB           |
| Logical data records / columns       | 5,000 / 32              |
| Header / cell characters             | 200 / 4,096             |
| Preview/result page                  | Default 50, maximum 100 |
| Correction request                   | 50 rows, 256 KiB body   |
| Persisted draft/approved row payload | 8 MiB                   |

Upload uses canonical base64 in the generated JSON contract, with an operation UUID and bounded display filename. The filename is neither a path nor an identity key. Server caps apply before parsing; browser checks are convenience checks.

Select `yyyy-MM-dd`, `dd/MM/yyyy` or `MM/dd/yyyy` explicitly, and invariant decimal, en-US/en-GB grouping or de-DE grouping. Dates are calendar dates without timezone conversion. Signed amounts require an explicit positive-income/positive-expense convention; debit/credit mode requires exactly one positive nonzero value. Zero, exponent notation, invalid grouping and overflow are errors. Exact decimals are never rounded or converted through JavaScript Number. Optional currency must match the account; omission uses its currency.

Select default income/expense categories. Optional category names must resolve to an unambiguous active category of the right type or receive a visible correction/default acknowledgement. Import creates neither accounts nor categories. Review/correct mapped fields, exclude unwanted rows and settle every possible duplicate before confirmation. Version conflicts require a reload. No originals are created until explicit confirmation. Confirm freezes the reviewed version and creates one durable job; repeated confirmation with the same operation replays that job. Confirmed jobs have no cancel/undo. Corrections afterward require a new preview.

PDF, OCR, XLSX, ZIP, bank connections, formulas/code, AI, transaction merging and source-value currency conversion are unsupported. Formula-like text is escaped, never evaluated.

## Duplicate identity and limits

Certain duplicates and possible matches have different meanings:

- A reliable external ID is exact, case-sensitive opaque text scoped to owner/account/source. Same ID and financial fingerprint is duplicate; changed financial content is an identity conflict. Category/note do not change that financial fingerprint.
- Without an external ID, equivalent parsed statement matrices share a versioned digest independent of BOM, physical CSV record newlines and quoting. Source/account/digest/logical row ordinal identifies each row, even across mapping changes. Equal rows in the same file remain distinct by ordinal.
- Different/overlapping statements without IDs use canonical date, direction, exact amount, currency and normalized merchant only to flag possible matches. Explicit Keep/Skip acknowledgement is required; legitimate equal purchases exist. No perfect cross-file deduplication is claimed. Changing statement content or source can change identity.

Fingerprint v1 uses exact canonical money and dates, canonical direction/currency, and FormKC/whitespace/invariant-uppercase merchant normalization. External IDs do not use merchant normalization. Keep authorizes only reviewed candidates. A later match from another job rejects the affected row with `review_changed`; create another preview to review it. Same-job equal rows do not invalidate each other. Committed claims survive ledger edits and soft deletion and never overwrite or resurrect those originals.

## Jobs, quotas and recovery

Two API-hosted worker loops use separate scoped Mongo sessions. Each job has one server-time 60-second lease and fencing token, renewed every 20 seconds. Turns process at most 50 rows. Each row attempt has a 10-second cancellation deadline and at most three attempts with 100/200 ms backoff. Claim/renew calls have five-second deadlines. There is no broker or separate worker executable to deploy.

One upload/preview mutation per owner and four parsing requests per API instance bound preparation. Upload/parse rate is five per minute per exact owner, with 429/Retry-After. Durable quotas permit three unconfirmed uploads, one pending/running job and at most three jobs retaining unfinished payload per owner across pending/running/retryable-failed states.

Each accepted row atomically commits original, immutable ordinary-create receipt, duplicate claim, result and progress. Best-effort normalization follows that commit; unavailable rates do not undo originals. Unknown commits reconcile receipts/claims/results independently and retain the same persisted row operation UUID. Stale workers cannot commit through a superseded lease.

Jobs are pending, running, completed or failed. Row counts are cumulative: `total = pending + accepted + duplicate + rejected`; `correctedAccepted` is a subset of accepted. Partial success is explicit; accepted rows are never rolled back by a later failure. Permanent row failures do not stop other rows. Retryable infrastructure exhaustion leaves unfinished rows for explicit Retry, which requeues the same job/operations. Browsers never automatically retry mutations. Lost confirmation responses require explicit same-operation retry; do not create fresh operation IDs to resolve uncertainty.

On shutdown workers stop claims and renewals and abandon unfinished work. Start the API normally against the same durable replica set; after server lease expiry, a new worker resumes unfinished rows. Do not manually clear leases, delete claims, reset counters, regenerate operations or reimport as a recovery shortcut. Missing Mongo can leave the API process alive while readiness fails; restore the database first. `ImportOptions` is not bound to environment/configuration: defaults are two loops, one-second polling and one-minute cleanup.

## Retention and privacy

Raw bytes and unconfirmed preview payload expire at 24 hours. Application expiry checks make them inaccessible immediately; startup/one-minute cleanup and TTL remove physical payload asynchronously. Cancel removes raw/preview data transactionally and leaves bounded replay metadata. Confirmation removes raw bytes and transfers only frozen mapped fields into separate job rows, excluding unused columns.

Failed retryable jobs retain unfinished frozen mapped rows for seven days from confirmation. After expiry, bounded cleanup reconciles receipts/claims/results, purges unfinished row payload and records safe `retry_expired` rejections. Accepted history/claims remain. Pending/running confirmed payload is protected even after seven days and has no draft TTL. Completed rows are removed from the work queue; accepted results retain minimal source/correction provenance until ledger/history deletion. Cleanup sweeps at most 50 expired failed jobs and each attempt has a 30-second deadline.

All storage is private MongoDB, scoped by exact authenticated issuer/subject with simple collation. There are no public downloads or statement filesystem mounts. Browser storage retains only private same-owner resource/operation pointers, never statement bytes, mapping payload or preview rows.

Never collect raw statements, filenames, cells, amounts, merchant text, owner/source/transaction/job IDs, external IDs, secrets or connection strings in logs, metrics, spans, exceptions or diagnostics. Use only fixed safe phase/outcome counters and bounded reason codes. Do not attach real statements or financial screenshots to issues. Opaque authenticated resource paths pass through the telemetry URL redactor; resource IDs never authorize ownership.

Future privacy deletion/export must account for these import collections alongside profiles, accounts, categories, transactions, ordinary operation receipts and normalization/history stores:

| Collections                                          | Purpose                                                                        |
| ---------------------------------------------------- | ------------------------------------------------------------------------------ |
| `importSources`, `importMappingProfiles`             | Owned source identity and reusable mappings                                    |
| `importDrafts`, `importUploads`, `importPreviewRows` | Draft/replay metadata, temporary bytes and review payload                      |
| `importOwnerState`                                   | Owner revision/quota serialization                                             |
| `importJobs`, `importJobRows`, `importJobOperations` | Durable lifecycle, unfinished frozen rows, immutable confirmation/retry replay |
| `importResults`                                      | Outcomes and minimal accepted provenance                                       |
| `importClaims`, `importFingerprintRevisions`         | Committed identity and possible-match concurrency history                      |

A ledger soft delete is not a privacy purge. Do not add TTLs to durable claims, operation receipts or active job rows as an operational workaround.

## Safe troubleshooting and acceptance limits

For 413 reduce the file/request; for 429 wait the returned delay. For 409 reload the current version/candidates; for expired drafts create a new upload. A failed job can be retried only when its server-provided retryable flag allows it. For `review_changed`, review a new preview. Restore missing dependencies before retrying infrastructure failures. Inspect aggregate safe status/reason counts; never enable request/body logging to diagnose import.

Durable jobs reopen within the workspace through a private owned pointer. View ledger targets the existing `#transactions` section; no separate transaction detail route exists. Automated evidence includes synthetic browser flows at 320, 390, 768, 1024, 1440 and 1920 CSS pixels, keyboard/focus, root text at 200%, reflow and axe checks. Manual screen-reader and physical-device acceptance remain outstanding; root-font/axe evidence does not establish them.

## Restart verification

Use only the committed synthetic probe, a local .NET 10 SDK and a local `mongod` executable. From repository root in Windows PowerShell:

```powershell
dotnet build backend/tests/ExpenseTracker.ImportRestartProbe
./backend/tests/ExpenseTracker.ImportRestartProbe/RunProbe.ps1 -Dotnet (Get-Command dotnet).Source -Mongod 'C:/tools/mongodb/bin/mongod.exe' -ScratchRoot 'C:/scratch/import-probe'
```

Create the scratch parent first and replace the executable/scratch paths with local paths. The runner creates a unique data directory/database, starts its own loopback Mongo replica set `task4restart` on port 27049 (override `-Port` if needed), kills only processes it started and retains synthetic evidence in the printed directory. It does not initialize an existing/shared Mongo database. The probe deliberately terminates the first real worker after a committed checkpoint and lease renewal; a fresh process waits for lease expiry and verifies 60 originals/receipts/claims/results with no double count. Keep the bounded count summaries as evidence; do not substitute real statement data. Remove only that verified disposable evidence directory when no longer needed.

CI runs `ImportPreparationMongoTests|ImportCommitMongoTests|ImportJobsMongoTests` in the existing live Mongo union after Compose health, preserving ledger/rate/normalization/demo suites. These include lease recovery contracts; the genuine process-kill probe is separate reproducible Windows evidence, not a claimed CI process-kill step. Final exact-head cloud CI supplies Docker/container/authentication integration evidence unavailable locally.
