# Sprint 5 Financial Organization Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Complete issues #29 and #24 with protected rule-based categorization, personal tags, reversible correction history, and explainable recurring-obligation review.

**Architecture:** Extend the existing transaction aggregate and categorization service for immutable embedded correction history and deterministic first-match rule precedence. Add a separate owner-scoped recurring application slice that derives candidates on demand and persists only decisions/audit events. Deliver each backend contract with its generated-client UI before moving to the next slice.

**Tech Stack:** ASP.NET Core 10/C#, MongoDB.Driver, xUnit, Next.js 16, React 19, TypeScript, Tailwind CSS, Vitest, Testing Library, Playwright.

**Spec:** `docs/superpowers/specs/2026-11-21-sprint5-financial-organization-design.md`

## Global Constraints

- Use the repository-pinned .NET SDK 10.0.100 and Node >=24.19.0 <25/npm 11.20.x through workspace-local or existing pinned runtimes; do not alter global installations or commit runtimes.
- Every data read/write takes `UserIdentity`; combine owner filters with resource IDs/fingerprints and return cross-owner resources as not found.
- Domain remains independent of ASP.NET Core, MongoDB, and Infrastructure.
- Manual/import classifications are protected; rules may change only `uncategorized` or `rule` assignments.
- First enabled matching rule by ascending priority then creation time wins.
- Store at most 100 immutable correction/audit events per transaction/decision; fail safely when full.
- Keep original currency/decimal values authoritative; recurring detection never converts currencies or creates future transactions.
- API errors and telemetry contain no merchant text, descriptions, notes, amounts, IDs, owner identity, rule content, or fingerprints.
- Regenerate and commit `frontend/src/lib/api/generated/schema.d.ts` with every HTTP contract change; frontend code uses only the generated shared client.
- Do not add packages, queues, workers, AI, notifications, payment/subscription cancellation, or bank connectivity.

## Review Focus

- A transaction created as manual/import must remain unchanged even when multiple rules match; Task 1 service and integration tests pin this.
- An attempted reversal after a newer transaction edit must conflict without appending history; Task 2 domain/Mongo tests pin this.
- Cadence boundary dates, month length, leap-year yearly gaps, and variable amounts must produce deterministic explanations; Task 4 parameterized tests pin this.
- A decision for one owner or a malformed/unknown fingerprint must disclose no other owner's candidate/decision; Task 5 API tests pin this.
- At 320px and 200% text, decision/history controls and evidence remain keyboard reachable without covering content; Tasks 3 and 6 component/Playwright tests pin this.

---

### Task 1: Protected rule precedence and classification domain

**Files:**
- Create: `backend/src/ExpenseTracker.Domain/Transactions/ClassificationCorrection.cs`
- Create: `backend/src/ExpenseTracker.Domain/Transactions/TransactionAssignmentSource.cs`
- Modify: `backend/src/ExpenseTracker.Domain/Transactions/FinancialTransaction.cs`
- Modify: `backend/src/ExpenseTracker.Application/Transactions/TransactionService.cs`
- Modify: `backend/src/ExpenseTracker.Application/Transactions/TransactionCreationCore.cs`
- Modify: `backend/src/ExpenseTracker.Application/Imports/ImportModels.cs`
- Modify: `backend/src/ExpenseTracker.Application/Imports/ImportPreparationService.cs`
- Modify: `backend/src/ExpenseTracker.Application/Organization/CategorizationModels.cs`
- Modify: `backend/src/ExpenseTracker.Application/Organization/CategorizationService.cs`
- Modify: `backend/src/ExpenseTracker.Application/Organization/ICategorizationRepository.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/Persistence/Ledger/TransactionDocument.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/Persistence/Organization/MongoCategorizationRepository.cs`
- Modify: `backend/src/ExpenseTracker.Api/Contracts/CategorizationContracts.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Ledger/FinancialTransactionTests.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Organization/CategorizationServiceTests.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Organization/CategorizationPersistenceTests.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Imports/ImportPreparationServiceTests.cs`
- Test: `backend/tests/ExpenseTracker.IntegrationTests/CategorizationApiTests.cs`

**Interfaces:**
- Consumes: existing `CategorizationRule`, owned categories, `FinancialTransaction`, and Mongo owner filters.
- Produces: `TransactionAssignmentSource` constants (`manual`, `import`, `uncategorized`, `rule`); `ClassificationCorrection`; `FinancialTransaction.ApplyClassification(...)`; `CategorizationPreview.WinningMatches/ShadowedMatches/ProtectedMatches`; `CategorizationApplyResult` with matched/applied/protected/shadowed/correction counts.

- [ ] **Step 1: Write failing transaction-domain tests**

Add tests proving tags default false, `uncategorized` requires the system fallback category, a rule assignment accepts only `uncategorized`/`rule`, manual/import assignments are protected, every changed category/tag appends one immutable correction, history rejects entry 101, and a changed transaction advances version exactly once. Add import preparation tests proving an uncorrected fallback-category proposal becomes `uncategorized`, while a mapped/corrected category remains `import`; ordinary manual creation with the fallback category remains `manual`.

- [ ] **Step 2: Run domain tests and verify RED**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests/ExpenseTracker.UnitTests.csproj --filter FinancialTransactionTests`

Expected: FAIL because assignment constants, tags, corrections, and classification methods do not exist.

- [ ] **Step 3: Implement classification domain and BSON compatibility**

Add exact signature `FinancialTransaction ApplyClassification(Category category, bool isTaxDeductible, bool isReimbursable, string source, Guid? appliedRuleId, string reasonCode, string? note, long expectedVersion, DateTimeOffset now)`. Add `AssignmentSource` to internal `CreateTransactionCommand` and its idempotency fingerprint; `TransactionCreationCore` passes it into the domain factory. Import preparation derives only `uncategorized` or `import` as specified above. Preserve backward compatibility by defaulting missing BSON tags/history and existing assignment provenance during rehydration.

- [ ] **Step 4: Write failing precedence/service tests**

Cover two matching rules in opposite priorities, creation-time tie breaking, selected-rule preview winning versus shadowed counts, protected manual/import counts, eligible uncategorized and prior-rule assignments, repeat application, disabled rules, and correction creation.

- [ ] **Step 5: Run categorization tests and verify RED**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests/ExpenseTracker.UnitTests.csproj --filter Categorization`

Expected: FAIL on missing winner/protected/history behavior.

- [ ] **Step 6: Implement rule winner evaluation and atomic Mongo replacement**

Change repository candidate assignment to compare-and-set replace the complete transaction document containing its appended correction. `CategorizationService` loads enabled rules in global order and applies the selected rule only when it is the first matching rule.

- [ ] **Step 7: Add API regression tests and update response contract**

Assert authenticated preview/apply returns winning, shadowed, protected and correction counts; cross-owner access remains 404; errors contain no financial text; previous response properties remain compatible.

- [ ] **Step 8: Verify and commit Task 1**

Run: `dotnet test backend/ExpenseTracker.sln --filter Categorization`

Expected: PASS.

Commit: `feat: protect classification precedence and history`

---

### Task 2: Classification correction API

**Files:**
- Create: `backend/src/ExpenseTracker.Application/Transactions/ClassificationModels.cs`
- Create: `backend/src/ExpenseTracker.Application/Transactions/ClassificationService.cs`
- Modify: `backend/src/ExpenseTracker.Application/Transactions/ITransactionRepository.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/Persistence/Ledger/MongoTransactionRepository.cs`
- Modify: `backend/src/ExpenseTracker.Api/Contracts/TransactionContracts.cs`
- Modify: `backend/src/ExpenseTracker.Api/Endpoints/TransactionEndpoints.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/DependencyInjection.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Ledger/ClassificationServiceTests.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Ledger/TransactionPersistenceTests.cs`
- Test: `backend/tests/ExpenseTracker.IntegrationTests/TransactionClassificationTests.cs`

**Interfaces:**
- Consumes: Task 1 classification aggregate/history and existing category repository.
- Produces: `UpdateClassificationCommand(Guid CategoryId, bool IsTaxDeductible, bool IsReimbursable, long Version, string? Note)`; `CorrectionCursor`; `CorrectionPage`; `ClassificationService.UpdateAsync(...)`, `ListCorrectionsAsync(...)`, and `ReverseAsync(...)`; generated HTTP contracts for classification/history/reversal.

- [ ] **Step 1: Write failing application tests**

Cover category/tag update, no-op rejection, note validation, owner-only category lookup, newest-first correction paging (`limit` 1..50), safe cursor parsing, reversing only the latest unreversed correction, stale transaction state, already-reversed correction, and reversal output becoming manual with no applied rule.

- [ ] **Step 2: Run focused tests and verify RED**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests/ExpenseTracker.UnitTests.csproj --filter Classification`

Expected: FAIL because classification service/contracts are absent.

- [ ] **Step 3: Implement application service and repository reads**

Use existing `ILedgerWriteCoordinator` for update/reversal. Keep corrections embedded; repository history projection returns only the owned transaction's bounded correction slice.

- [ ] **Step 4: Write failing HTTP/Mongo tests**

Cover `PATCH /api/transactions/{transactionId}/classification`, `GET /api/transactions/{transactionId}/corrections`, and `POST /api/transactions/{transactionId}/corrections/{correctionId}/reverse`; assert success, validation 400, stale 409, anonymous 401, cross-owner 404, atomic state/history, cursor stability, and safe errors.

- [ ] **Step 5: Implement endpoints/contracts and dependency registration**

Extend `TransactionResponse` with tags, assignment provenance, applied rule ID, and correction count. Do not break existing create/update requests.

- [ ] **Step 6: Regenerate the client and verify Task 2**

Run: `npm --prefix frontend run api:generate`

Run: `npm --prefix frontend run api:check`

Run: `dotnet test backend/ExpenseTracker.sln --filter "Classification|TransactionClassification"`

Expected: all PASS.

- [ ] **Step 7: Commit Task 2**

Commit: `feat: add reversible transaction classification`

---

### Task 3: Classification and history interface

**Files:**
- Create: `frontend/src/features/transactions/classification-editor.tsx`
- Create: `frontend/src/features/transactions/correction-history.tsx`
- Create: `frontend/src/features/transactions/classification.test.tsx`
- Modify: `frontend/src/features/transactions/types.ts`
- Modify: `frontend/src/features/transactions/adapter.ts`
- Modify: `frontend/src/features/transactions/adapter.test.ts`
- Modify: `frontend/src/features/transactions/transaction-list.tsx`
- Modify: `frontend/src/features/transactions/transaction-workspace.tsx`
- Modify: `frontend/src/features/organization/rule-preview.tsx`
- Modify: `frontend/src/features/organization/rule-manager.tsx`
- Modify: `frontend/src/features/organization/rule-manager.test.tsx`
- Modify: `frontend/e2e/ledger-fixture.ts`
- Modify: `frontend/e2e/ledger.spec.ts`

**Interfaces:**
- Consumes: Task 2 generated transaction/classification contracts and Task 1 richer rule results.
- Produces: adapter functions `updateClassification`, `listCorrections`, `reverseCorrection`; `ClassificationEditor`; `CorrectionHistory`; transaction-row actions and refreshed rule outcome copy.

- [ ] **Step 1: Write failing adapter tests**

Assert generated endpoint/path/query/body usage, abort propagation, field/global problem mapping, stale 409 handling, and no browser storage of correction data.

- [ ] **Step 2: Run adapter tests and verify RED**

Run: `npm --prefix frontend test -- src/features/transactions/adapter.test.ts`

Expected: FAIL on missing functions.

- [ ] **Step 3: Implement typed adapters**

Reuse the existing `read`/`LedgerError` conventions and generated types only.

- [ ] **Step 4: Write failing component tests**

Cover personal-tag wording, category/tag save, loading/empty/history/error states, category and tag before/after labels, provenance, safe reversal availability, conflict reload, focus return, live-region outcomes, keyboard operation, 320px layout classes, and rule winning/shadowed/protected copy.

- [ ] **Step 5: Implement UI and refresh composition**

Use the existing `Sheet`, `Dialog`, `Field`, `Button`, and status patterns. Refresh the transaction page/provider revision after classification or reversal without replacing newer state from a concurrent action.

- [ ] **Step 6: Add browser journey**

Create/import transactions, prove rule priority and protected manual/import classifications, add both personal tags, inspect correction history, reverse the latest correction, and verify focus/content at 320px and 200% text.

- [ ] **Step 7: Verify and commit Task 3**

Run: `npm --prefix frontend run format:check && npm --prefix frontend run lint && npm --prefix frontend run typecheck`

Run: `npm --prefix frontend test -- src/features/transactions src/features/organization`

Run: `npm --prefix frontend run test:e2e -- ledger.spec.ts`

Expected: all PASS.

Commit: `feat: add classification and correction review`

---

### Task 4: Deterministic recurring detector

**Files:**
- Create: `backend/src/ExpenseTracker.Domain/Recurring/RecurringCadence.cs`
- Create: `backend/src/ExpenseTracker.Domain/Recurring/RecurringDecision.cs`
- Create: `backend/src/ExpenseTracker.Application/Recurring/RecurringModels.cs`
- Create: `backend/src/ExpenseTracker.Application/Recurring/RecurringFingerprint.cs`
- Create: `backend/src/ExpenseTracker.Application/Recurring/RecurringDetector.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Recurring/RecurringDecisionTests.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Recurring/RecurringDetectorTests.cs`

**Interfaces:**
- Consumes: owned `FinancialTransaction` values, existing merchant normalization, original currency, and exact decimal amounts.
- Produces: `RecurringCadence` (`weekly`, `monthly`, `quarterly`, `yearly`); `RecurringCandidate`; `RecurringEvidence`; `RecurringFingerprint.Create(string normalizedMerchant, string currency, string cadence)`; `RecurringDetector.Detect(IReadOnlyList<FinancialTransaction>)`.

- [ ] **Step 1: Write failing cadence/fingerprint tests**

Use parameterized boundaries 6/8 and 5/9 days, 26/35 and 25/36, 80/100 and 79/101, 350/380 and 349/381; cover leap-year dates, stable versioned fingerprints, invalid cadence, missing merchant, income/deleted exclusion, and cross-currency separation.

- [ ] **Step 2: Write failing amount/evidence tests**

Cover minimum three occurrences, two-thirds gap threshold, exact/within-5%/one-minor-unit stability, variable amount range, outlier rejection, median amount, next expected date, evidence ordering, and no fabricated confidence.

- [ ] **Step 3: Run detector tests and verify RED**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests/ExpenseTracker.UnitTests.csproj --filter Recurring`

Expected: FAIL because recurring domain/application types are absent.

- [ ] **Step 4: Implement detector and decision domain**

Keep the algorithm pure and culture-invariant. Fingerprints use a version prefix plus lowercase hex SHA-256 over normalized merchant, ISO currency, and cadence; never include owner identity.

- [ ] **Step 5: Verify and commit Task 4**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests/ExpenseTracker.UnitTests.csproj --filter Recurring`

Expected: PASS.

Commit: `feat: detect explainable recurring expenses`

---

### Task 5: Recurring decisions and API

**Files:**
- Create: `backend/src/ExpenseTracker.Application/Recurring/IRecurringRepository.cs`
- Create: `backend/src/ExpenseTracker.Application/Recurring/RecurringService.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Recurring/RecurringDecisionDocument.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Recurring/MongoRecurringRepository.cs`
- Create: `backend/src/ExpenseTracker.Api/Contracts/RecurringContracts.cs`
- Create: `backend/src/ExpenseTracker.Api/Endpoints/RecurringEndpoints.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/Persistence/Ledger/LedgerIndexes.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/DependencyInjection.cs`
- Modify: `backend/src/ExpenseTracker.Api/Program.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Recurring/RecurringServiceTests.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Recurring/RecurringPersistenceTests.cs`
- Test: `backend/tests/ExpenseTracker.IntegrationTests/RecurringApiTests.cs`

**Interfaces:**
- Consumes: Task 4 detector/candidate/decision types.
- Produces: `IRecurringRepository.ListExpenseTransactionsAsync(UserIdentity, int max, ...)`, decision CRUD/CAS methods, `RecurringService.ListAsync(...)`, `PutDecisionAsync(...)`, `ResetDecisionAsync(...)`, and authenticated recurring endpoints.

- [ ] **Step 1: Write failing service/reconciliation tests**

Cover exact decision reapplication, confirmed/likely/dismissed partitions, corrected name/cadence, first PUT creates version 1, later PUT requires version, reset retains audit, vanished evidence excluded from active results, new fingerprint not inheriting stale decision, 100-event cap, and 5000-transaction bounded-read failure.

- [ ] **Step 2: Run service tests and verify RED**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests/ExpenseTracker.UnitTests.csproj --filter RecurringService`

Expected: FAIL on missing repository/service.

- [ ] **Step 3: Implement owner-scoped Mongo repository and service**

Create unique `(owner.issuer, owner.subject, fingerprint)` index. Use simple collation, exact fingerprint validation, one-document compare-and-set writes, bounded audit arrays, and safe count-only telemetry.

- [ ] **Step 4: Write failing API/isolation tests**

Cover `GET /api/recurring-candidates`, `PUT /api/recurring-candidates/{fingerprint}/decision`, and `DELETE .../decision`; assert anonymous 401, malformed 400, unknown/cross-owner 404, stale 409, first/updated/reset success, includeDismissed behavior, safe error bodies, and persisted decision reconciliation after rerun.

- [ ] **Step 5: Implement contracts/endpoints and register dependencies**

Return original-currency amount/range, cadence, next date, occurrence/evidence summaries, uncertainty explanation, decision state/version, and corrected display values.

- [ ] **Step 6: Regenerate client and verify Task 5**

Run: `npm --prefix frontend run api:generate && npm --prefix frontend run api:check`

Run: `dotnet test backend/ExpenseTracker.sln --filter Recurring`

Expected: all PASS.

- [ ] **Step 7: Commit Task 5**

Commit: `feat: persist recurring review decisions`

---

### Task 6: Recurring workspace route

**Files:**
- Create: `frontend/src/features/recurring/types.ts`
- Create: `frontend/src/features/recurring/adapter.ts`
- Create: `frontend/src/features/recurring/recurring-card.tsx`
- Create: `frontend/src/features/recurring/recurring-workspace.tsx`
- Create: `frontend/src/features/recurring/adapter.test.ts`
- Create: `frontend/src/features/recurring/recurring-workspace.test.tsx`
- Create: `frontend/src/app/(workspace)/recurring/page.tsx`
- Modify: `frontend/src/components/shell/workspace-routes.ts`
- Modify: `frontend/src/components/shell/product-shell.test.tsx`
- Modify: `frontend/src/components/shell/breadcrumbs.test.tsx`
- Modify: `frontend/src/features/workspace/workspace-pages.tsx`
- Modify: `frontend/src/features/workspace/workspace-pages.test.tsx`
- Modify: `frontend/e2e/ledger-fixture.ts`
- Modify: `frontend/e2e/routing.spec.ts`
- Modify: `frontend/e2e/ledger.spec.ts`

**Interfaces:**
- Consumes: Task 5 generated recurring contracts and the authenticated workspace registry.
- Produces: adapter functions `listRecurring`, `putRecurringDecision`, `resetRecurringDecision`; `RecurringWorkspace`; authenticated `/recurring` menu route and breadcrumb.

- [ ] **Step 1: Write failing adapter tests**

Assert generated endpoint usage, `includeDismissed`, first write without version, later write/reset with version, timeout/abort, and validation/conflict/auth error mapping.

- [ ] **Step 2: Run adapter tests and verify RED**

Run: `npm --prefix frontend test -- src/features/recurring/adapter.test.ts`

Expected: FAIL because recurring frontend does not exist.

- [ ] **Step 3: Implement adapters and typed view models**

Keep server-provided cadence/amount/uncertainty authoritative; only format dates and original-currency values for presentation.

- [ ] **Step 4: Write failing component/routing tests**

Cover confirmed/likely/dismissed sections, collapsed dismissed default, empty/loading/error/retry, evidence expansion, confirm/dismiss/correct/reset, stale conflict reload, focus/status behavior, long merchant names, amount ranges, no next date, keyboard access, 320px/200% layout, menu active state, breadcrumb, and anonymous return path.

- [ ] **Step 5: Implement recurring page and registry entry**

Use existing workspace shell and accessible controls. Do not add a second navigation source.

- [ ] **Step 6: Add browser journeys**

Verify direct `/recurring` routing; confirm one likely candidate, dismiss another, correct name/cadence, reload and prove persistence, reveal dismissed candidates, reset a decision, and navigate back/forward at mobile and desktop widths.

- [ ] **Step 7: Verify and commit Task 6**

Run: `npm --prefix frontend run format:check && npm --prefix frontend run lint && npm --prefix frontend run typecheck`

Run: `npm --prefix frontend test -- src/features/recurring src/components/shell src/features/workspace`

Run: `npm --prefix frontend run test:e2e -- routing.spec.ts ledger.spec.ts`

Expected: all PASS.

Commit: `feat: add recurring obligations workspace`

---

### Task 7: Sprint verification and backlog reconciliation

**Files:**
- Modify: `docs/architecture.md`
- Modify: `README.md`
- Create: `docs/runbooks/financial-organization.md`
- Modify: `docs/superpowers/specs/2026-11-21-sprint5-financial-organization-design.md` only if implementation evidence requires a documented clarification.

**Interfaces:**
- Consumes: Tasks 1–6 completed behavior.
- Produces: durable behavior/privacy/limit documentation and verification evidence suitable for closing issues #29 and #24.

- [ ] **Step 1: Update durable documentation**

Document rule eligibility/precedence, personal-tag disclaimer, correction/reversal limits, recurring cadence/amount rules, decision persistence, bounded-analysis errors, privacy/telemetry boundaries, and local verification commands.

- [ ] **Step 2: Run backend gates**

Run: `dotnet format backend/ExpenseTracker.sln --verify-no-changes`

Run: `dotnet build backend/ExpenseTracker.sln -warnaserror`

Run: `dotnet test backend/ExpenseTracker.sln`

Expected: all PASS.

- [ ] **Step 3: Run frontend/contract gates**

Run: `npm --prefix frontend run format:check`

Run: `npm --prefix frontend run lint`

Run: `npm --prefix frontend run typecheck`

Run: `npm --prefix frontend test`

Run: `npm --prefix frontend run api:check`

Run: `npm --prefix frontend run build`

Expected: all PASS.

- [ ] **Step 4: Run the full browser suite**

Run: `npm --prefix frontend run test:e2e`

Expected: all Playwright tests PASS at every configured viewport.

- [ ] **Step 5: Review acceptance criteria and commit**

Map every #29/#24 acceptance criterion to an implementation/test/doc artifact; record any explicit exception before claiming sprint completion.

Commit: `docs: complete sprint 5 financial organization`

