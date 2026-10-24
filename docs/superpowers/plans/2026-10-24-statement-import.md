# Generic CSV Statement Import Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Complete Sprint 4 stories #12 and #25: reusable generic CSV mapping, reviewed preparation and duplicate-safe durable import into the existing ledger.

**Architecture:** Domain parses bounded CSV and exact financial values. Application owns preparation/confirmation/execution; Mongo implements owner-scoped drafts, claims, revision/lease fences and jobs. Reuse a shared ordinary transaction-creation core, normalizing only after its outer commit. Next.js uses the generated API client and existing authenticated BFF.

**Tech Stack:** .NET 10/C#, MongoDB replica set, Next.js 16.4.3, TypeScript, existing npm/.NET test tooling. No new broker/service/package is planned.

**Spec:** `docs/superpowers/specs/2026-10-24-statement-import-design.md` — approved by user on 2026-10-24.

**Baseline:** `8879d608e400f62f714c7dbad75241544b1162ae` on `codex/sprint4-statement-import`; baseline tree equals the CI-verified Sprint 3 tree. Design commit `a271297` precedes this plan. This plan is proposed for execution review; product code is unchanged.

## Global Constraints

- Backend remains Domain/Application/Infrastructure/API on .NET 10 and MongoDB. Frontend remains Next.js with generated OpenAPI client and feature adapters.
- All owned reads/writes use exact issuer plus subject, explicit simple collation and compound owner indexes.
- Maximum decoded file size 2 MiB, 5,000 data records, 32 columns, 200 characters per header and 4,096 characters per cell.
- The server enforces a 3 MiB request-body limit before JSON binding, strict canonical base64 and the decoded cap before parsing/allocation growth.
- Preview and result pages default to 50 rows, maximum 100. Corrections accept at most 50 rows per request, with a 256 KiB body cap. Total persisted draft/approved row payload is bounded to 8 MiB.
- Raw bytes and unconfirmed preview data expire at 24 hours. Retryable failed jobs retain unfinished frozen mapped rows for seven days; confirmed pending/running payload cannot be removed by a draft TTL.
- No ledger transactions are created before this explicit confirmation.
- Factor the smallest shared transaction-creation core necessary so both ordinary creation and imports use the same account/category validation, original-money rules, immutable operation receipt and coordinator.
- Normalization remains best-effort after that outermost commit; normalization unavailability cannot roll back an accepted original.
- Row outcomes are pending, accepted, duplicate or rejected, with correctionApplied as a separate flag. Summary invariant: total = pending + accepted + duplicate + rejected; correctedAccepted is a subset of accepted, not an extra summand.
- No automatic browser mutation retry. No cancel/undo of a confirmed job in Sprint 4.
- No raw statements, filenames, cell values, amounts, merchant text, owner/source/transaction/job IDs or external IDs enter logs, metrics, span tags, exception messages or downloadable diagnostics.
- Keep ledger/API behavior, immutable receipts and Sprint 3 provenance intact. Only the repository owner may approve or merge.

## Review Focus

1. Equivalent CSV bytes with BOM/CRLF/quoting changes must deduplicate, while two legitimate equal rows in one statement must remain distinct (Tasks 1 and 3).
2. A possible duplicate appearing after confirmation must invalidate only the affected approval; a prior Keep cannot authorize unseen external matches, and same-job rows must not invalidate themselves (Task 3).
3. An unknown commit or worker restart must not create an original without its claim/result or double-count a replay (Tasks 3 and 4).
4. Draft cleanup, retry expiry and lease renewal must not erase confirmed/unfinished work or let a stale worker commit (Tasks 2 and 4).
5. Oversized/chunked upload and lost sign-in/confirmation responses must stay bounded, sanitized and explicitly retryable without cross-owner late responses (Tasks 5 and 6).

## File and interface map

Each task may add small focused DTO/document/helper files within its named feature folders where necessary; avoid a single catch-all class. Cross-task interfaces below are fixed. Exact private method names and UI decomposition are builder choices, not permission gates.

| Boundary | Responsibility |
|---|---|
| `Domain/Imports` | Limits, grammar, explicit mapping/number/date rules, versioned source identities |
| `Application/Imports` | Owned preparation/source services, commit/job ports, immutable prepared rows and views |
| `Infrastructure/Persistence/Imports` | Separate bounded resource documents, simple-collation indexes and atomic queries |
| `Infrastructure/Imports` | Hosted worker, lease/cleanup scheduling and private options |
| `Api/Contracts/ImportContracts.cs`, `Api/Endpoints/ImportEndpoints.cs` | HTTP DTOs, auth/rate/body contracts and generated schema |
| `frontend/src/features/imports` | Generated-client adapter and accessible user flow |

### Shared model names (Task 1 produces; later tasks consume)

Application `ImportModels.cs` defines immutable records/enums referencing existing `UserIdentity`, `CreateTransactionCommand` and Domain import values:

- `ImportSourceView`, `ImportMappingProfileView`: resource ID, owned account/source links, label, mapping, optimistic version.
- `ImportDraftView`: draft/source/account IDs, state, version, expiry, row/issue counts; never raw bytes in responses.
- `ImportPreviewRow`: logical row number, mapped original fields, canonical proposal, safe issues, correction/exclusion and duplicate decision/baseline.
- `ImportRowPage`: ordered rows and opaque continuation tied to resource/version; no offset-based mutation identity.
- `ImportCandidateBaseline`: fingerprint revision and reviewed candidate identities; private storage values never telemetry.
- `ImportPreparedRow`: row number, persisted operation UUID, source identity key, financial fingerprint, candidate baseline, frozen `CreateTransactionCommand`, mapped original fields and correction/exclusion decision.
- `FrozenImportDraft`: IDs/version and bounded approved rows, with canonical confirmation fingerprint. Unused raw columns are excluded.
- `ImportJobView`: IDs/state/version, total/pending/accepted/duplicate/rejected/correctedAccepted counts, partialSuccess, retryable and expiry.
- `ImportResultPage`, `ImportRowCommitResult`: owned result rows/outcomes, safe reason code and transaction link when available.
- `ImportJobLease`: job ID, exact persisted owner, fencing UUID and server lease expiry.

Do not expose Domain/Mongo documents directly over HTTP. Task 5 defines transport DTOs from these views; frontend transport types come only from generation.

## Task 1: Bounded CSV, mapping and identity rules

**Files:** create `backend/src/ExpenseTracker.Domain/Imports/{ImportLimits,CsvStatementParser,ImportMapping,ImportRowParser,ImportIdentityV1}.cs`; create `backend/src/ExpenseTracker.Application/Imports/ImportModels.cs`; tests `backend/tests/ExpenseTracker.UnitTests/Imports/{CsvStatementParserTests,ImportRowParserTests,ImportIdentityTests}.cs`.

**Interfaces produced:**
- `CsvStatementParser.Parse(ReadOnlyMemory<byte> bytes): CsvStatement` (header/cell arrays, stable logical row numbers).
- `ImportRowParser.Parse(CsvStatement statement, ImportMapping mapping, string accountCurrency): IReadOnlyList<ParsedImportRow>` (safe per-row issues, exact source/canonical values; no repository access).
- `ImportIdentityV1.StatementDigest(CsvStatement statement): string`; `FinancialFingerprint(ImportFinancialData value): string`; `SourceIdentity(Guid sourceId, string? externalId, string statementDigest, int rowNumber): string`.
- All shared Application records above, with disjoint outcomes and separate correction flag.

- [ ] **Write focused failing tests:** strict UTF-8/quote/shape/caps, duplicate header indexes, exact dates/decimal grouping, debit-credit exclusivity, currency mismatch, source keys and within-file equal rows. Pin equivalence with concrete assertions:

```csharp
var a = CsvStatementParser.Parse(Encoding.UTF8.GetBytes("date,amount\n2026-10-01,12.00\n"));
var b = CsvStatementParser.Parse(Encoding.UTF8.GetPreamble().Concat(
    Encoding.UTF8.GetBytes("\"date\",amount\r\n2026-10-01,\"12.00\"\r\n")).ToArray());
Assert.Equal(ImportIdentityV1.StatementDigest(a), ImportIdentityV1.StatementDigest(b));
Assert.NotEqual(ImportIdentityV1.SourceIdentity(sourceId, null, digest, 1),
                ImportIdentityV1.SourceIdentity(sourceId, null, digest, 2));
```

- [ ] **Verify RED:** `dotnet test tests/ExpenseTracker.UnitTests --filter FullyQualifiedName~Imports` from `backend/`; fail for missing behavior, not invalid test setup.
- [ ] **Implement:** a bounded quote-aware state machine; canonical unambiguous digest encoding; existing exact decimal/TransactionText rules, with no locale guessing or money rounding. Reliable ID fingerprints exclude category/note; full create-receipt fingerprints do not.
- [ ] **Verify GREEN:** focused imports tests, existing money/Quick Entry tests and Release build. Expected zero failures/warnings.
- [ ] **Self-review and commit:** `feat(imports): define CSV mapping and source identity rules`. Report public model shapes for subsequent task briefs.

## Task 2: Owned sources, profiles and durable preparation

**Files:** create Application `Imports/{ImportSourceService,ImportPreparationService,IImportPreparationAccess,IImportDuplicateReader}.cs`; Infrastructure `Persistence/Imports/{MongoImportPreparationRepository,MongoImportSourceRepository,MongoImportDuplicateReader,ImportIndexes}.cs` and focused source/profile/upload/draft/row/claim/revision documents; modify `Infrastructure/DependencyInjection.cs`, `Persistence/Ledger/LedgerIndexes.cs`; tests `UnitTests/Imports/ImportPreparationTests.cs`, `IntegrationTests/ImportPreparationMongoTests.cs`.

**Consumes:** Task 1 parser/identity/models, existing owner/account/category services and `ILedgerWriteCoordinator`.

**Interfaces produced:**
- `ImportSourceService.ListAsync(owner, accountId, ct)`, `SaveSourceAsync(owner, SaveImportSourceCommand, ct)`, `SaveProfileAsync(owner, sourceId, SaveImportProfileCommand, ct)` and versioned delete/archive operations. Return the shared source/profile views; never reset source UUID on profile edits.
- `IImportPreparationAccess`: `CreateUploadAsync(owner, UploadStatementCommand, ct): Task<ImportDraftView>`; `GetDraftAsync(owner, draftId, ct)`; `PreviewAsync(owner, draftId, PreviewStatementCommand, ct)`; `ListRowsAsync(owner, draftId, cursor, limit, ct): Task<ImportRowPage>`; `CorrectAsync(owner, draftId, CorrectImportRowsCommand, ct)`; `CancelDraftAsync(owner, draftId, expectedVersion, ct)`; `FreezeAsync(owner, draftId, expectedVersion, ct): Task<FrozenImportDraft>`.
- Commands pin operation/source/account IDs, canonical base64/display filename; mapping/profile + expected version; and at most 50 row corrections/decisions + expected version respectively.
- `IImportDuplicateReader.ReadAsync(owner, accountId, sourceId, IReadOnlyCollection<string> fingerprints, ct): Task<IReadOnlyDictionary<string,ImportCandidateBaseline>>`.

- [ ] **Write RED:** upload/operation replay versus changed content; private source/profile ownership; actual row correction and version race; three-draft quota; malformed/expired/canceled payload cleanup; no ledger writes during preview.
- [ ] **Run RED:** focused preparation unit tests and live `ImportPreparationMongoTests`; missing repository/service behavior must fail.
- [ ] **Implement:** owner-scoped raw bytes/drafts/rows and source/profile CRUD; transactional owner-state revision gate around quota checks (do not count then insert without serialization); static input caps and safe codes; paged previews with stable numeric column indexes and exact category/reference validation. All draft mutations touch/check the root version. Freeze joins an existing write coordinator transaction, freezes the reviewed version, removes raw bytes, and allocates and persists each row operation UUID, and returns bounded prepared rows; a failed outer transaction restores the draft/raw state.
- [ ] **Add indexes before ledger write sessions open:** use existing `LedgerIndexes` initialization gate and focused `ImportIndexes` helpers. Stable collections are `importSources`, `importMappingProfiles`, `importUploads`, `importDrafts`, `importPreviewRows`, `importOwnerState`, `importClaims`, `importFingerprintRevisions`. Claims/revisions use exact owner/account/source and versioned key/fingerprint; private document fields are shared with Task 3. Draft TTL applies only to unconfirmed data. All accesses independently enforce logical expiry.
- [ ] **Verify GREEN:** preparation + money/identity tests, live exact-case hostile-collation and rollback tests, build/format. Test Freeze rollback explicitly. Report persisted field/index names to the next task.
- [ ] **Commit:** `feat(imports): prepare private mapped CSV previews`.

## Task 3: Atomic import row commit through ordinary transaction creation

**Files:** modify `Application/Transactions/TransactionService.cs`; create `Application/Transactions/TransactionCreationCore.cs` and `Application/Imports/{IImportRowCommitter,ImportRowCommitter,IImportExecutionRepository}.cs`; create `Infrastructure/Persistence/Imports/MongoImportExecutionRepository.cs` and focused job/row documents; modify import indexes/DI; tests `UnitTests/Imports/ImportRowCommitterTests.cs`, `IntegrationTests/ImportCommitMongoTests.cs`, relevant existing transaction/normalization tests.

**Consumes:** Task 1 prepared rows/fingerprints and Task 2 claim/revision schema, existing immutable receipts/coordinator.

**Produces:** `IImportRowCommitter.CommitAsync(ImportJobLease lease, int rowNumber, CancellationToken ct): Task<ImportRowCommitResult>`. Repository ports supply the frozen owned row, transactional job-lease touch/check, hard-claim lookup, fingerprint revision/current own-job claim count, and atomic accepted/duplicate/rejected progress. Internal port decomposition is builder-owned; keep this public committer and document schema consistent.

- [ ] **Write RED:** ordinary receipt replay remains byte-stable; import committed row has exactly one original/receipt/claim/result/counter change; duplicate/conflict never changes originals; rollback leaves no claim. Include changed account/category after preview and edited/deleted previously imported transaction.
- [ ] **Write race assertions using barriers:** unknown commit reconciles an independent committed read; same external ID concurrent confirmations produce one transaction; `sourceRevision - committedOwnJobClaims != approvedRevision` rejects `review_changed`; same-job equal rows remain distinct; stale fencing UUID cannot commit. Assert original BSON unchanged on duplicate/retry, not merely counts.
- [ ] **Verify RED:** focused committer tests and live `ImportCommitMongoTests` fail for absent atomicity/recovery.
- [ ] **Implement:** extract the smallest reusable creation core, preserving ordinary `CreateAsync` signature/validation/receipt fingerprint/replay and error reconciliation. Import commit joins one coordinator transaction for lease fence + original + receipt + hard claim + fingerprint guard + row result + progress. Reuse the same creation core, not a second domain write path. Guard check/touch must participate in writes so another lease/claim revision causes a conflict, not a stale read. Normalization runs only after the outermost commit and retains original write success on failure.
- [ ] **Verify GREEN:** new live and unit cases, full existing transaction/normalization boundary suites, Release build and format. Do not run a parallel write on one MongoLedgerSession.
- [ ] **Commit:** `feat(imports): commit source rows atomically and idempotently`.

## Task 4: Confirmation, leased background execution and cleanup

**Files:** create Application `Imports/{ImportJobService,IImportJobRepository,ImportJobRunner}.cs`; Infrastructure `Imports/{ImportWorker,ImportCleanupWorker,ImportOptions}.cs`; Infrastructure `Persistence/Imports/MongoImportJobRepository.cs`; modify indexes/DI and `IntegrationTests/TestApiFactory.cs` only for isolated worker test configuration; tests `UnitTests/Imports/{ImportJobServiceTests,ImportJobRunnerTests}.cs`, `IntegrationTests/ImportJobsMongoTests.cs`.

**Consumes:** preparation Freeze, Task 3 committer, scoped coordinator and shared job/result views.

**Produces:**
- `ImportJobService.ConfirmAsync(owner, draftId, ConfirmImportCommand(OperationId, ExpectedVersion), ct): Task<ImportJobView>`; `GetAsync(owner, jobId, ct)`; `ListResultsAsync(owner, jobId, cursor, limit, ct): Task<ImportResultPage>`; `RetryAsync(owner, jobId, RetryImportCommand(OperationId, ExpectedVersion), ct): Task<ImportJobView>`.
- `IImportJobRepository.TryClaimNextAsync(Guid workerId, ct): Task<ImportJobLease?>`; `RenewAsync(ImportJobLease lease, ct): Task<ImportJobLease?>`; completion/failure/expired-payload cleanup ports.
- `ImportJobRunner.RunTurnAsync(ImportJobLease lease, ct): Task` processes at most 50 rows, never inventing new operation UUIDs on replay.

- [ ] **Write RED:** same confirmation replays one job, changed fingerprint conflicts, different UUID on one draft cannot make two jobs; owner quotas remain atomic across instances; no job before explicit confirm. Counter assertions include `total == pending + accepted + duplicate + rejected` and `correctedAccepted <= accepted` on partial recovery.
- [ ] **Write lifecycle RED:** stale lease, graceful shutdown, fake-time/server-expiry recovery, three transient attempts, explicit same-job retry, payload expiry seven days after confirmation, and a 24-hour draft sweep that preserves active confirmed work. Use exact-case owners and restart with fresh repositories/process where practical.
- [ ] **Implement:** pending/running/completed/failed jobs and frozen rows; persisted row operation IDs; server-time 60-second leases renewed every 20 seconds, two worker scopes per instance, 50 rows/turn, 10-second row deadline. Three transient attempts with bounded backoff, then failed/retryable; permanent rejects do not stop other rows. One pending/running job and at most three unfinished-payload jobs per exact owner; freeze and pending-job creation share one transaction. Explicit retry keeps IDs and rechecks durable quota/version. Owner-state revision gate serializes quotas; no unbounded in-memory queue.
- [ ] **Implement cleanup/telemetry with this lifecycle:** raw/unconfirmed expiry 24 hours, startup + one-minute sweep, seven-day failed retry payload expiry after receipt reconciliation, active payload protection and minimal accepted provenance retention. Emit only bounded phase/outcome/reason/duration/count signals, no exception object/query/body/IDs. Worker dependency failure must not block API/OpenAPI startup or log credentials; isolated tests may override private worker options. No public worker/demo switch.
- [ ] **Verify GREEN:** focused + live lifecycle tests, genuine process restart recovery with synthetic input, full backend once after integration, build/format. Add a bounded report proving zero duplicate originals/claims and preserved counts across restart. No shared Mongo reset.
- [ ] **Commit:** `feat(imports): execute durable leased import jobs`.

## Task 5: Authenticated API, generated contracts and bounded BFF

**Files:** create `Api/Contracts/ImportContracts.cs`, `Api/Endpoints/ImportEndpoints.cs`; modify API Program/DI/OTel registrations, `frontend/src/lib/api-proxy.ts`, corresponding proxy tests, generated `schema.d.ts`; create `IntegrationTests/ImportApiTests.cs`; modify `OpenApiContractTests.cs` if required.

**Consumes:** Tasks 2/4 facades. **Produces:** authoritative generated paths under `/api/imports`:

- `GET/POST /sources`, `PATCH/DELETE /sources/{id}`; `GET/POST /sources/{sourceId}/profiles`, `PATCH/DELETE /profiles/{id}` (versioned owned resources; deletion cannot erase committed duplicate history).
- `POST /uploads` with generated JSON upload command; `GET/DELETE /drafts/{id}`; `POST /drafts/{id}/preview`; `GET /drafts/{id}/rows`; `PATCH /drafts/{id}/rows`; `POST /drafts/{id}/confirm`.
- `GET /jobs/{id}`, `GET /jobs/{id}/rows`, `POST /jobs/{id}/retry`.

- [ ] **Write RED:** auth/foreign IDs (404), safe 400/409/410/413/429, one confirmation/no preconfirm ledger writes, cursor/version binding, exact owner rate partitions and Retry-After. Generated DTO contract tests must cover decimal strings, original/corrected values, disjoint result counts and states.
- [ ] **Write BFF RED:** chunked/no-Content-Length payload over 3 MiB returns 413 and cancels forwarding; upload has 20-second deadline, ordinary routes remain five seconds; CSRF/header rules unchanged; delayed success never causes mutation retry; parser exceptions/row values are sanitized.
- [ ] **Implement:** authenticated endpoint composition and startup-validated limits. Apply upload body cap before binding, five upload/parse calls per minute per owner and local parsing concurrency four; enforce durable owner quotas in services. Add bounded import field/message codes to the existing closed BFF vocabulary. Stream-count the upload request cap even without Content-Length; avoid globally lengthening deadlines or weakening security. Fail closed on unsupported/oversized bodies.
- [ ] **Generate and verify:** `npm --prefix frontend run api:generate` then `api:check`; focused HTTP/proxy tests, backend build/format, frontend format/lint/types and existing BFF suite. Expected pass with only intended contract differences.
- [ ] **Commit:** `feat(api): expose bounded statement import workflows`. Controller may open an unassigned draft PR now to run packaging/audit/platform CI early; do not request whole-feature review until the UI is integrated.

## Task 6: Responsive upload, mapping, review and results

**Files:** create `frontend/src/features/imports/{adapter,types,import-workspace,upload-step,mapping-step,preview-step,import-job-status,import-results}` and focused tests; integrate through `features/onboarding/onboarding-flow.tsx`; add strict synthetic routes/files to `frontend/e2e/ledger-fixture.ts` and `frontend/e2e/imports.spec.ts`.

**Consumes:** generated contracts only. **Produces:** adapter methods matching Task 5 facade/route names; presentation types may differ, transport DTOs may not. Import workspace takes current owner key and owned account/category/source data and fences old async work on identity change.

- [ ] **Read pinned installed Next.js client-component guidance before code. Write RED:** file/base64 limits without corrupting encoding; explicit date/number/amount modes; column-index mapping with repeated labels; original vs corrected rows; version conflict/expiry; settled Keep/Skip before confirmation; no ledger POST before confirm; ambiguous upload/confirm/retry preserves same operation UUID and manual retry.
- [ ] **Write async/focus RED:** GET polling bounded/stops at terminal, 401, unmount and owner change; only private same-owner resource/operation pointer survives sign-in; no source contents in browser storage/URL; late responses cannot affect another user. Assert actual focus after mapping/review/confirmation/partial/failure actions while passive progress does not steal outside focus.
- [ ] **Implement:** existing components and styling, feature adapter via shared client, exact string/date rendering, paged edits (50/100 max), visible excluded/duplicate/conflicting states and explicit confirm that committed jobs cannot be undone. Poll status with bounded backoff and manual retry. Never calculate financial rules, evaluate cells or auto-resubmit mutations in the browser.
- [ ] **Browser GREEN:** 320/390/768/1024/1440/1920, keyboard and 200% root-font scaling; synthetic upload → mapping → corrections → confirmation → partial result → retry; same-file duplicate, new possible duplicate/review_changed and original ledger availability. Fixtures reject unexpected/external requests and contain only synthetic financial data; retain failure-only diagnostics.
- [ ] **Full frontend verification once:** API freshness, format/lint/types, all unit tests, production build/standalone then all Playwright tests. Local sandbox temp/socket failures use appropriate process permission, not product changes; do not repeat already green suites absent changes/failures.
- [ ] **Commit:** `feat(web): review and import mapped CSV statements`.

## Task 7: Operations, CI, independent acceptance and owner handoff

**Files:** update README, backend README, architecture/configuration/development docs; create `docs/runbooks/statement-import.md`; modify `.github/workflows/platform-ci.yml` and `tests/platform/test_contract.py` only for missing import coverage/settings. Other CI files change only for a named gap.

- [ ] **Document:** supported CSV grammar/conventions/caps, private storage/retention and seven-day retry window, source/fingerprint identity limitations, confirmation boundary, partial counts, worker leases/quotas/shutdown/restart, safe troubleshooting and future privacy deletion collection inventory. Explicitly separate no-ID possible matches from certain duplicates and root-font/axe evidence from manual physical accessibility acceptance.
- [ ] **Add missing live CI coverage:** preserve existing ledger/rate/normalization/demo tests and union `ImportPreparationMongoTests|ImportCommitMongoTests|ImportJobsMongoTests`; make actual restart verification reproducible without personal data. Keep production audit, container/Compose/auth, generated client, full frontend/browser and backend checks enforced. No force-fix/downgrade or advisory suppression.
- [ ] **Verify integration once:** full backend with live Mongo, full frontend including standalone/browser, platform contracts, formatting and `git diff --check`; reuse already green same-head results from Tasks 4/6 rather than blindly duplicating them. Docker-only local gaps require exact-head cloud evidence. No untracked generated artifacts or real financial test captures.
- [ ] **Independent review:** task reviewers already cover each task's spec/quality. One fresh whole-branch reviewer covers requirements, code quality, owner/privacy/security, accessibility and cross-task integration; inspect any named remaining risk separately only when necessary. One combined final fix wave, covering tests and scoped re-review. Do not duplicate completed review seats or broad suites.
- [ ] **GitHub workflow:** reconcile #12/#25 evidence and create/update PR to develop. Request at most two manual Codex review rounds, reserving the repository's ready-event automatic review as the third round; if that event is disabled, use a third manual request instead. Resolve relevant findings in original threads or give supported rebuttals. CI may run alongside local scoped review; never assign the owner while a finding/check/review is pending.
- [ ] **Final verification/handoff:** re-fetch exact unchanged head, every review/comment/thread and required CI, confirm no Critical/Important findings, assign gauthamrajkumarg and post concise evidence. Only the owner approves/merges; no auto-merge. Preserve working checkout. Copy final status/decisions to this chat's outputs before cleaning only this plan's ignored workspace.
- [ ] **Commit:** `docs: complete Sprint 4 statement import guidance`.

## Verification commands

Run from the repository root with the established local runtime environment. Each RED step runs its focused command before implementation and must fail for the named missing behavior; each GREEN step reruns it and must pass. Live tests require the existing isolated Mongo replica set and `LEDGER_LIVE_TESTS=1`.

| Task | Focused command |
|---|---|
| 1 | `dotnet test backend/tests/ExpenseTracker.UnitTests --filter "FullyQualifiedName~CsvStatementParserTests\|FullyQualifiedName~ImportRowParserTests\|FullyQualifiedName~ImportIdentityTests"` |
| 2 | `dotnet test backend/tests/ExpenseTracker.UnitTests --filter FullyQualifiedName~ImportPreparationTests` and `dotnet test backend/tests/ExpenseTracker.IntegrationTests --filter FullyQualifiedName~ImportPreparationMongoTests` |
| 3 | `dotnet test backend/tests/ExpenseTracker.UnitTests --filter FullyQualifiedName~ImportRowCommitterTests` and `dotnet test backend/tests/ExpenseTracker.IntegrationTests --filter FullyQualifiedName~ImportCommitMongoTests` |
| 4 | `dotnet test backend/tests/ExpenseTracker.UnitTests --filter "FullyQualifiedName~ImportJobServiceTests\|FullyQualifiedName~ImportJobRunnerTests"` and `dotnet test backend/tests/ExpenseTracker.IntegrationTests --filter FullyQualifiedName~ImportJobsMongoTests` |
| 5 | `dotnet test backend/tests/ExpenseTracker.IntegrationTests --filter "FullyQualifiedName~ImportApiTests\|FullyQualifiedName~OpenApiContractTests"`; `npm --prefix frontend test -- api-proxy`; `npm --prefix frontend run api:generate`; `npm --prefix frontend run api:check` |
| 6 | `npm --prefix frontend test -- src/features/imports`; `npm --prefix frontend run build`; `npm --prefix frontend run test:e2e -- imports.spec.ts` |
| 7 | `python -m unittest discover -s tests/platform -p test_contract.py`; `git diff --check` |

Full backend: `dotnet test backend/ExpenseTracker.sln`; build: `dotnet build backend/ExpenseTracker.sln -c Release`; format: `dotnet format backend/ExpenseTracker.sln --verify-no-changes`. Full frontend: `npm --prefix frontend run format:check`, `lint`, `typecheck`, `test`, `build`, then `test:e2e` (each script invoked separately). Expected: zero failing tests, clean formatting/lint/types, successful Release/production builds. Reuse passing same-head evidence as specified above.
## Controller execution notes and plan self-review

Execution preference is preserved from this conversation: subagent-driven, test-first, one product implementer at a time and one combined spec/quality reviewer per task. Baseline/brief/report/commit ranges live in a separate ignored plan workspace so quota interruptions resume rather than redo work. Independent read-only CI/review can overlap; no parallel product writers.

Coverage check: input/mapping/identity → Task 1; source/profile/private preparation/expiry → Task 2; original/claim/result atomicity/late matches → Task 3; job/retry/lease/restart/retention → Task 4; API/BFF/generated contracts → Task 5; complete accessible flow → Task 6; docs/live CI/review/tracking/handoff → Task 7. All five Review Focus items have named tests above. Cross-task model/facade names match the map; private repository hooks remain implementation choices.

The design is approved. This plan still requires the user's execution review under writing-plans; approval starts Task 1 without another execution-method question. Do not install/scaffold product code before that review.
