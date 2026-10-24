# Sprint 4 — Generic CSV statement import design

Date: 2026-10-24
Status: approved by user on 2026-10-24; implementation plan awaiting execution review
Branch: codex/sprint4-statement-import
Baseline: develop at 8879d608e400f62f714c7dbad75241544b1162ae
Stories: #12 (preview and mapping, 3 points), #25 (safe execution and audit, 5 points)

## Intent and accepted direction

The user chose generic CSV column mapping as Sprint 4's starting format. Deliver the complete journey from a supported statement to reviewed ledger entries, with explicit confirmation and repeat-safe background execution. This is the next part of the existing MVP roadmap; it does not add categorization intelligence, dashboards, budgets or production deployment.

Everything marked **proposed default** below is a controller recommendation, not a preference the user explicitly supplied. The builder may choose private class/file names and component decomposition, but must preserve these observable rules unless the design changes.

## Approaches

- **Chosen: generic CSV mapping, server-authoritative preview and durable import.** One reusable flow supports different column names and explicit date/number conventions. It requires users to map unfamiliar exports, but avoids speculative bank adapters and maintains one validation/deduplication boundary.
- Bank-specific adapters could reduce initial mapping for known providers, but no provider format was requested. They are deferred rather than implemented as guessed integrations.
- Browser-only import would reduce backend preparation work, but would lose durable recovery, shared validation and safe cross-instance deduplication. Browser parsing is limited to convenience checks; the server owns interpretation and persistence.

## Scope and anti-goals

Include owned import sources and mapping profiles, bounded upload validation, private temporary storage, paginated preview, row correction/duplicate decisions, frozen confirmation, durable jobs, per-row outcomes and cleanup. Preserve the original/corrected source relationship and Sprint 3 money/provenance behavior.

Exclude PDF, OCR, XLSX, ZIP, direct bank connections, arbitrary code/formulas, AI, categorization rules, automatic account/category creation, currency conversion of source values, transaction merging, and automatic overwrite/undo of existing ledger entries. No new queue/broker/service, runtime package or public upload URL is justified by this design.

## Existing integration boundaries

Backend remains Domain/Application/Infrastructure/API on .NET 10 and MongoDB. Frontend remains Next.js with generated OpenAPI client and feature adapters. The merged baseline tree matches the verified Sprint 3 head; this design-only phase does not reinstall dependencies or repeat unchanged baseline suites.

The BFF currently streams requests, enforces same-origin mutations and a five-second upstream deadline, filters validation messages, and never retries mutations. Imports must preserve authentication, header filtering and no-retry behavior. The upload route alone receives a bounded 20-second proxy deadline; other routes keep their existing deadline. Import validation fields/messages must be added to the closed safe vocabulary rather than exposing arbitrary parser errors.

TransactionService already commits create receipts and performs best-effort normalization after commit. MongoLedgerSession is scoped and cannot be shared between parallel row writes. Import creation must reuse the same business validation and receipt rules; do not call the existing public CreateAsync inside an outer transaction that would move its normalization before the outer commit.

## Supported input and limits — proposed defaults

- One account and one owned import source per statement; the selected account must be active. Source is a stable owner/account-scoped UUID with a user label. Mapping profiles belong to that source and remain reusable across uploads. Editing or saving another profile under the same source does not reset duplicate history. Creating a new source is explicit and explains that identifiers are scoped separately.
- UTF-8 CSV, optional BOM, comma delimiter, one header record, LF or CRLF, standard quoted fields, doubled quote escapes and quoted newlines. Reject malformed quoting, inconsistent column counts, NUL/binary input, unsupported encoding and archives. No automatic delimiter/locale/date guessing.
- Maximum decoded file size 2 MiB, 5,000 data records, 32 columns, 200 characters per header and 4,096 characters per cell. Enforce logical-record limits even with quoted newlines. Blank or repeated header labels are displayed with their column ordinal (for example, Column 3); mapping always uses stable numeric indexes, never arbitrary object keys.
- Upload transport is a generated JSON contract containing an operation UUID, display filename and canonical base64 bytes. This adds approximately one-third transfer overhead but avoids handwritten binary transport types or multipart exceptions to the shared client. The server enforces a 3 MiB request-body limit before JSON binding, strict canonical base64 and the decoded cap before parsing/allocation growth. Filename is bounded display text, never a path or identity key. Browser prechecks do not replace server checks.
- One upload/preview mutation in flight per owner; at most four parsing requests per API instance. Rate limit upload/parse to five per minute per exact owner, with 429/Retry-After. At most three unconfirmed uploads and one pending/running job per owner. Enforce durable owner quotas across instances; the per-instance parsing cap only bounds local memory.
- Preview and result pages default to 50 rows, maximum 100. Corrections accept at most 50 rows per request, with a 256 KiB body cap. Total persisted draft/approved row payload is bounded to 8 MiB; exceeding it is a safe validation failure, not partial confirmation.

These are initial product limits, not externally configurable unlimited values. Private validated settings may lower operational concurrency/retention, but cannot bypass ownership or hard input caps.

## Mapping and validation

A profile records column indexes, one explicit date format (yyyy-MM-dd, dd/MM/yyyy or MM/dd/yyyy), one explicit number convention (invariant decimal, en-US/en-GB grouping, or de-DE grouping), optional currency/merchant/category/external-ID columns, and amount mode.

Supported amount modes are (a) one signed column with explicitly selected positive-income or positive-expense convention, or (b) debit/credit columns with exactly one positive nonzero value per row. Zero, both populated, exponent notation, unsupported grouping, ambiguous values and decimal overflow are errors. Parse using exact decimal rules and retain source strings; never round imported originals or use JavaScript Number for amounts. Reuse/factor existing decimal and locale rules where they match; do not route CSV through natural-language Quick Entry.

Dates are exact calendar dates with no timezone conversion or fallback to today. Optional currency must be a supported ISO code and match the selected account; omission uses that account's currency. Multi-currency source rows cannot be silently normalized into one account.

The user selects default owned/system income and expense categories. An optional category column may resolve an exact unambiguous active category name of the correct type; unknown/ambiguous labels require a visible decision or an explicitly acknowledged default. No new categories are created by import. Date, amount, direction, currency, merchant and category can be corrected in preview. External IDs are bounded opaque text, ordinal/case-sensitive, source-scoped and untrusted; they are not URLs, database keys or executable content.

Each preview row keeps the original selected source values, proposed canonical command, safe issue codes and any explicit correction/duplicate decision. Mapping changes or corrections increment an optimistic draft version and regenerate affected validation/deduplication results. Expired, canceled or confirmed drafts cannot be edited. Confirmation is disabled until every row is valid or explicitly excluded and every possible-duplicate decision is settled. Server rechecks the exact submitted version.

## Duplicate policy and original preservation

Three distinct cases are explained to users:

1. **Reliable external identifier:** unique committed claim by exact owner + account + source UUID + external ID. Same ID and same financial source fingerprint is an automatic duplicate. This fingerprint includes date, direction, exact amount, currency and merchant; it excludes category and note. The immutable create-operation receipt separately fingerprints the full frozen command, including category and note. Same ID with different financial content is an identity conflict, never an update to an existing transaction. Category-only corrections do not create another financial transaction.
2. **No external ID, repeated equivalent statement:** compute a versioned canonical digest over the parsed header/cell matrix, independent of BOM and physical CSV record newlines/quoting. Row identity is source + account + digest + logical data-row ordinal. Reimport under another mapping version still addresses the same source row. An existing committed claim skips it as duplicate; changed financial content for that row is a conflict rather than another transaction. Equal rows within one statement have different ordinals and are not collapsed.
3. **Overlapping/different statements without IDs:** compare a versioned fingerprint of canonical date, direction, exact amount, currency and normalized merchant within owner/account/source. This is only a possible duplicate: legitimate equal purchases exist. Preview requires explicit Keep or Skip before confirmation; initial selection is Skip but still needs acknowledgement. Keep applies only to the candidate set/revision reviewed at confirmation, never to an unseen future match. A confirmed Keep is recorded and receives the distinct statement-row identity. No claim of perfect cross-file deduplication is made without reliable source IDs.

Hard identity claims in cases 1 and 2 take precedence over possible matches. Only when neither identifies an already committed row, recheck fingerprint matches at row commit under a transactionally updated per-owner/account/source/fingerprint revision guard. A new match committed by another job after the approved candidate revision produces a safe rejected/review_changed outcome and no ledger write or duplicate claim; it is not silently kept or skipped. The user can create another preview, inspect the new candidates and explicitly Keep there. Previously accepted rows in the same frozen job do not invalidate its own approval: equal same-statement rows remain distinct. The guard and claim writes must make two racing executions unable to both pass the old candidate revision. One active owner job is an additional bound, not a substitute for this transactional check. This is a proposed conservative default resolving the builder-check question.

Fingerprint v1 canonicalizes dates as yyyy-MM-dd, amount as its exact invariant numeric value without insignificant zeroes, direction/currency as validated canonical tokens and merchant through existing TransactionText.Normalize (FormKC, collapsed whitespace, invariant uppercase). Full source values remain separately traceable; fingerprints are not display values. External IDs remain ordinal text rather than using merchant normalization; empty/whitespace-only values count as absent.

Committed claims survive user edits and soft deletion of a ledger transaction, so reimport never resurrects or overwrites it. Existing source conflicts require deliberate ledger correction, not an import-side overwrite. Do not retain duplicate claims for rows whose transaction creation never committed.

## Durable preparation, retention and privacy

Use private owner-scoped Mongo collections for upload bytes, draft metadata, mapping/source profiles, preview rows, jobs/results and committed claims. A 2 MiB upload fits a bounded BSON document; job rows are separate documents rather than one unbounded embedded array. Do not add filesystem mounts, object storage or public downloads in Sprint 4.

All owned reads/writes use exact issuer plus subject, explicit simple collation and compound owner indexes. TTL cleanup supplements, rather than replaces, application expiry checks. Raw bytes and unconfirmed preview data expire at 24 hours. A one-minute cleanup sweep and startup sweep remove expired records; TTL is a safety net. An expired object is immediately inaccessible regardless of physical TTL timing.

Canceling a draft deletes raw bytes/preview payload in the same Mongo transaction and leaves a bounded tombstone for operation replay. Confirmation freezes approved rows and removes raw bytes in its transaction. Upload/parse failures do not persist raw content. Completed/non-retryable terminal job cleanup removes remaining uncommitted row content. Retryable failed jobs retain only their frozen unfinished mapped rows for seven days from confirmation, then become non-retryable and purge that payload after receipt reconciliation; completed transactions and claims remain. At most three jobs with unfinished payload may exist per owner across pending/running/retryable-failed states. The UI explains expiry and can direct a new upload afterward, whose prior committed rows are still deduplicated. Confirmed pending/running jobs retain the payload needed for recovery until terminal disposition; the 24-hour unconfirmed-draft TTL must never delete a confirmed job payload.

Committed minimal source/correction provenance remains with import results until the user's ledger/history is deleted. Retain only mapped fields needed for that trace, never complete unused source columns. Safe rejected-row issue codes/counts may remain without raw cell contents. Deletion/export work in Sprint 7 must include these new owned collections.

No raw statements, filenames, cell values, amounts, merchant text, owner/source/transaction/job IDs or external IDs enter logs, metrics, span tags, exception messages or downloadable diagnostics. Never place source financial values or external IDs in URLs. Opaque resource UUIDs are permitted in authenticated API paths behind the existing telemetry URL redactor; a UUID itself is not secret authorization and must not be exported in telemetry. Render text with normal escaping; never evaluate formula-like cells or use HTML injection. Browser storage contains no statement bytes, preview rows or mapping payload. A pending operation UUID may be retained privately for explicit same-owner retry, with the same owner/unmount fences used by recalculation.

## Confirmation and execution

Confirmation includes a new client-generated operation UUID and expected draft version. The service validates references, freezes the approved row set and creates one durable owner-scoped pending job atomically. Same UUID plus same confirmation fingerprint returns the same job; changed content returns 409. A unique owner/draft confirmation key prevents a second operation UUID from creating a second job for the same draft. No ledger transactions are created before this explicit confirmation.

Use an Infrastructure BackgroundService over Mongo jobs, composed in API; no request-bound fire-and-forget tasks and no Redis queue. Proposed defaults: two worker scopes per API instance, one leased worker per job, 50 rows per bounded turn, 60-second lease renewed every 20 seconds, and a 10-second per-row deadline. Ownership comes only from the persisted authenticated job. Shutdown stops claims and abandons/renews no new work; expired leases are recoverable by another instance.

Use server-time lease expiry and a fencing token. Each row commit checks/touches the current job lease token inside the same transaction as its outcome, so a superseded worker cannot commit. Different worker scopes never share MongoLedgerSession.

Factor the smallest shared transaction-creation core necessary so both ordinary creation and imports use the same account/category validation, original-money rules, immutable operation receipt and coordinator. Import row commit atomically writes the transaction, create receipt, committed duplicate claim, row result and relevant progress/counter transition. Normalization remains best-effort after that outermost commit; normalization unavailability cannot roll back an accepted original. There is no second import-only domain write path.

Allocate/persist each row's operation UUID before processing. Unknown commit outcomes reconcile the ordinary immutable receipt, committed claim and result using an independent read after the transaction/session is disposed. Never retry with a new UUID. Concurrent unique-claim conflicts reload the committed winner: identical source content becomes duplicate, conflicting content becomes rejected. Losing/canceled transactions leave neither duplicate claims nor source transactions.

Row outcomes are pending, accepted, duplicate or rejected, with correctionApplied as a separate flag. Summary invariant: total = pending + accepted + duplicate + rejected; correctedAccepted is a subset of accepted, not an extra summand. API responses label per-job cumulative counts. Results include safe reasons and an owned ledger link where available. Partial success is explicit and accepted rows are never undone.

Jobs expose pending, running, completed or failed plus partialSuccess/retryable flags. Permanent invalid rows are rejected and do not prevent other valid rows. Transient database failures retry the same row at most three times with bounded backoff; exhaustion makes the job failed without losing accepted rows. Explicit Retry requeues the same job/unfinished rows and operation UUIDs. Corrections after confirmation require a new preview; committed duplicate claims still apply. No automatic browser mutation retry. No cancel/undo of a confirmed job in Sprint 4; cancel is available before confirmation, and the confirmation copy explains this boundary.

## API and client surface

Under authenticated /api/imports, expose upload creation/replay, source/profile CRUD, preview generation and paged rows, versioned corrections/exclusions, confirmation, job detail/paged results and explicit retry, plus draft cancellation. Exact endpoint/DTO names are left to the implementation plan; all transport DTOs/OpenAPI are authoritative and generated in the same commit. Reads return 404 for foreign IDs. Public errors contain bounded codes/messages only. Rate limits, 413, 409, 410 expiry and 429 contracts and BFF-safe translations are tested.

The UI follows account/source selection, upload, explicit mapping, paginated review/correction, confirmation, then job progress/results. Successful confirmation navigates to the durable job resource; polling GET is bounded with backoff and stops on terminal state, 401, unmount or owner change. After sign-in, restore only the same owner's resource/operation pointer and require explicit mutation retry. Do not put financial files or row state in session/local storage. Provide loading/empty/invalid/expired/conflict/partial/failure states, status text in addition to color, keyboard operation and deliberate focus after actions. Keep the original ledger entry flow working.

## Verification and release gates

TDD covers CSV grammar/limits/encoding, explicit date/decimal conventions, currency mismatch, source ID conflicts, identical legitimate rows, equivalent repeated statements, possible duplicates and overrides, mapping/correction version races, payload caps and cleanup on every terminal path.

Live Mongo tests cover exact-case owner isolation under hostile default collation, unique claims, concurrent workers/confirmations, stale fencing tokens, unknown commit/restart recovery, no original mutation, account/category edits after preview, partial retry, committed claims after ledger edit/delete and persisted counts. Add an actual worker/process restart probe with synthetic data. Existing transaction-create receipt/normalization race tests remain green after the shared-core change.

API/client/BFF tests cover auth/CSRF, generated contracts, body/deadline limits and sanitized errors. Frontend/browser tests use synthetic files, all six existing widths, keyboard/focus, root text scaling, paginated correction, ambiguous confirmation recovery, duplicates, partial retry and no cross-owner late response. No real statement contents in failure screenshots/traces. Screen-reader/physical-device acceptance remains explicitly bounded/manual.

Run affected full backend/frontend/platform gates once after integration, including production build/standalone/browser, generated API freshness and audit. Expand real Mongo CI selection for import suites and worker recovery; preserve existing gates. Use independent requirements/quality/security/privacy/accessibility review and scoped fixes. Reconcile #12/#25; create PR to develop; only the owner approves/merges. Keep the review workflow bounded and run CI early enough to expose packaging/security failures without repeatedly rerunning unchanged suites locally.

## Proposed defaults to confirm with this design

The user's accepted choice is generic CSV mapping. Controller choices needing visibility are: comma/UTF-8 input and explicit date/number formats; 2 MiB/5,000-row caps; JSON/base64 transfer; one account/source per file; private Mongo temporary bytes; 24-hour expiry; source-aware conservative duplicate review; durable Mongo worker/lease rather than a new queue; and no undo/cancel after confirmation. These choices can be adjusted before implementation.
