# Personal MVP Completion Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ship a private, Windows-first personal MVP with deterministic categorization, monthly cash-flow insight, one total budget, explainable runway, owner export, and verified backup/restore guidance.

**Architecture:** Add owner-scoped planning collections and query services behind the existing ASP.NET Core API, MongoDB repositories, and generated OpenAPI client. Keep all financial calculations server-authoritative and render them in focused Next.js feature modules. Deliver four vertical slices that remain independently testable and reviewable.

**Tech Stack:** ASP.NET Core 10, C#, MongoDB.Driver, xUnit, Next.js 16, React 19, TypeScript, Tailwind CSS, Vitest, Testing Library, Playwright, Docker Compose.

**Spec:** `docs/superpowers/specs/2026-10-26-personal-mvp-completion-design.md`

## Global Constraints

- This is a single-owner private release; do not add sharing, public hosting, bank connections, AI, native/offline work, or Kubernetes release assets.
- The API owns rule evaluation, financial aggregation, budget/runway calculations, authorization, and export assembly.
- Every repository operation accepts `UserIdentity`; resource IDs alone never authorize access.
- Use decimal-safe domain/application types and stored historical normalization snapshots. Never substitute current exchange rates.
- Imported and manually selected categories are protected; rules may update only categories previously assigned by the rule engine.
- Browser features use only the generated OpenAPI client. Regenerate and commit `frontend/src/lib/api/generated/schema.d.ts` with contract changes.
- Never log or trace merchant text, descriptions, notes, amounts, owner/resource IDs, rule content, or export content.
- Docker Desktop with Docker Compose is the supported Windows launcher. Backup MongoDB financial data and Keycloak PostgreSQL identities; Redis sessions are disposable.
- Recurring detection, category budgets, tax/reimbursement markers, and an in-app operations screen are stretch scope and do not gate completion.

## Review Focus

- A cross-owner rule, budget, dashboard, or export request must return no existence or financial-data signal; integration tests cover every new endpoint.
- A transaction with an imported or manual category must remain unchanged during rule application; categorization unit and Mongo tests pin this behavior.
- A month with missing normalization snapshots must return partial totals and excluded counts, never a falsely complete amount; insight tests cover mixed and fully missing rates.
- Runway with zero/negative liquid balance or no complete month must remain mathematically defined and clearly request a manual assumption where needed; planning tests cover each case.
- Export failure or cancellation must remove temporary artifacts and emit no financial content; export integration and privacy tests cover cleanup and telemetry output.

---

### Task 1: Deterministic categorization rules

**Files:**
- Create: `backend/src/ExpenseTracker.Domain/Organization/CategorizationRule.cs`
- Create: `backend/src/ExpenseTracker.Application/Organization/CategorizationModels.cs`
- Create: `backend/src/ExpenseTracker.Application/Organization/ICategorizationRepository.cs`
- Create: `backend/src/ExpenseTracker.Application/Organization/CategorizationService.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Organization/CategorizationDocuments.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Organization/MongoCategorizationRepository.cs`
- Create: `backend/src/ExpenseTracker.Api/Contracts/CategorizationContracts.cs`
- Create: `backend/src/ExpenseTracker.Api/Endpoints/CategorizationEndpoints.cs`
- Modify: `backend/src/ExpenseTracker.Domain/Transactions/FinancialTransaction.cs`
- Modify: `backend/src/ExpenseTracker.Application/Transactions/ITransactionRepository.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/Persistence/Ledger/TransactionDocument.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/Persistence/Ledger/MongoTransactionRepository.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/DependencyInjection.cs`
- Modify: `backend/src/ExpenseTracker.Api/Program.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Organization/CategorizationRuleTests.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Organization/CategorizationServiceTests.cs`
- Test: `backend/tests/ExpenseTracker.IntegrationTests/CategorizationApiTests.cs`
- Test: `backend/tests/ExpenseTracker.IntegrationTests/CategorizationMongoTests.cs`

**Interfaces:**
- Consumes: `UserIdentity`, `FinancialTransaction`, owned categories, and existing Mongo owner filters.
- Produces: `CategorizationRule`, `CategoryAssignmentSource` (`manual`, `import`, `rule`), `CategorizationService.PreviewAsync(UserIdentity, CategorizationRuleDraft, CancellationToken)`, and `CategorizationService.ApplyAsync(UserIdentity, Guid ruleId, CancellationToken)`.

- [ ] **Step 1: Write failing domain tests**

Assert rule creation accepts only `merchant` or `description`, `contains` matching, `income` or `expense`, non-empty normalized text, an owned compatible category, and priority `1..1000`. Assert case-insensitive matching and rejection of control characters or text longer than 200 characters.

- [ ] **Step 2: Run the domain tests and verify failure**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests/ExpenseTracker.UnitTests.csproj --filter CategorizationRuleTests`

Expected: FAIL because the organization domain does not exist.

- [ ] **Step 3: Implement the rule domain and assignment provenance**

Add `CategorizationRule.Create(...)`, `Matches(FinancialTransaction)`, `Update(...)`, `Disable(...)`, and rehydration. Extend transactions with `CategoryAssignmentSource` and nullable `AppliedRuleId`; ordinary create/update uses `manual`, imports use `import`, and rule writes use `rule`.

- [ ] **Step 4: Write failing service and persistence tests**

Assert preview returns match count plus at most 50 transaction summaries without mutation; rules execute by ascending priority then creation time; apply changes only `rule`-assigned transactions or transactions explicitly marked uncategorized by the service; reapplying is repeat-safe; disabling a rule does not undo prior assignments; cross-owner IDs appear not found.

- [ ] **Step 5: Run service tests and verify failure**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests/ExpenseTracker.UnitTests.csproj --filter CategorizationServiceTests`

Expected: FAIL because repository and service interfaces are missing.

- [ ] **Step 6: Implement owner-scoped rule persistence and service orchestration**

Implement `ICategorizationRepository` CRUD/list methods, a Mongo unique owner/priority/name index, transaction candidate reads, and compare-and-set rule assignment updates. Register the repository and service without adding a background worker.

- [ ] **Step 7: Write failing endpoint and Mongo isolation tests**

Cover `GET/POST/PUT/DELETE /api/categorization-rules`, `POST /api/categorization-rules/preview`, and `POST /api/categorization-rules/{id}/apply`; assert validation problems, stale-version conflict, same-owner success, cross-owner 404, protected manual/import assignments, and no financial content in errors.

- [ ] **Step 8: Implement contracts/endpoints and verify the slice**

Run: `dotnet test backend/ExpenseTracker.sln --filter Categorization`

Expected: PASS.

- [ ] **Step 9: Regenerate the client and commit**

Run: `npm --prefix frontend run api:generate && npm --prefix frontend run api:check`

Commit: `feat: add explainable categorization rules`

---

### Task 2: Categorization management interface

**Files:**
- Create: `frontend/src/features/organization/types.ts`
- Create: `frontend/src/features/organization/adapter.ts`
- Create: `frontend/src/features/organization/rule-form.tsx`
- Create: `frontend/src/features/organization/rule-preview.tsx`
- Create: `frontend/src/features/organization/rule-manager.tsx`
- Test: `frontend/src/features/organization/adapter.test.ts`
- Test: `frontend/src/features/organization/rule-manager.test.tsx`
- Modify: `frontend/src/features/onboarding/ledger-entry.tsx`
- Modify: `frontend/e2e/ledger-fixture.ts`
- Modify: `frontend/e2e/ledger.spec.ts`

**Interfaces:**
- Consumes: Task 1 generated contracts and the shared API client.
- Produces: `RuleManager`, typed adapter functions `listRules`, `previewRule`, `saveRule`, `applyRule`, and an Organization section in the signed-in ledger workspace.

- [ ] **Step 1: Write failing adapter tests**

Assert each operation calls only its generated endpoint, maps problem responses to field/global errors, aborts stale owner requests, and never persists rule text in browser storage.

- [ ] **Step 2: Run adapter tests and verify failure**

Run: `npm --prefix frontend test -- src/features/organization/adapter.test.ts`

Expected: FAIL because the feature does not exist.

- [ ] **Step 3: Implement the generated-client adapter and types**

Expose the exact functions listed in Interfaces and reuse the existing authenticated same-origin client/error conventions.

- [ ] **Step 4: Write failing component tests**

Cover create/edit/disable, keyboard order, labelled inputs, preview count/sample, explicit apply confirmation, protected-category explanation, narrow layout, loading/empty/error states, focus after validation, and reduced-motion compatibility.

- [ ] **Step 5: Run component tests and verify failure**

Run: `npm --prefix frontend test -- src/features/organization/rule-manager.test.tsx`

Expected: FAIL because the components do not exist.

- [ ] **Step 6: Implement the organization UI**

Use existing `Card`, `Field`, `Input`, `Select`, `Button`, and `Dialog` components. Require preview before enabling Apply and announce the outcome through an accessible status region.

- [ ] **Step 7: Add the browser journey and verify the slice**

Extend the ledger fixture and Playwright test to create a rule, preview matches, apply it, and prove a manually categorized transaction is unchanged.

Run: `npm --prefix frontend run format:check && npm --prefix frontend run lint && npm --prefix frontend run typecheck && npm --prefix frontend test && npm --prefix frontend run test:e2e -- ledger.spec.ts`

Expected: all commands PASS.

- [ ] **Step 8: Commit**

Commit: `feat: add categorization rule workspace`

---

### Task 3: Monthly cash flow, budget, and runway API

**Files:**
- Create: `backend/src/ExpenseTracker.Application/Insights/InsightModels.cs`
- Create: `backend/src/ExpenseTracker.Application/Insights/IInsightRepository.cs`
- Create: `backend/src/ExpenseTracker.Application/Insights/MonthlyInsightService.cs`
- Create: `backend/src/ExpenseTracker.Domain/Planning/MonthlyBudget.cs`
- Create: `backend/src/ExpenseTracker.Application/Planning/IMonthlyBudgetRepository.cs`
- Create: `backend/src/ExpenseTracker.Application/Planning/MonthlyBudgetService.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Insights/MongoInsightRepository.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Planning/MonthlyBudgetDocument.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Planning/MongoMonthlyBudgetRepository.cs`
- Create: `backend/src/ExpenseTracker.Api/Contracts/InsightContracts.cs`
- Create: `backend/src/ExpenseTracker.Api/Endpoints/InsightEndpoints.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/DependencyInjection.cs`
- Modify: `backend/src/ExpenseTracker.Api/Program.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Insights/MonthlyInsightServiceTests.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Planning/MonthlyBudgetTests.cs`
- Test: `backend/tests/ExpenseTracker.IntegrationTests/InsightApiTests.cs`
- Test: `backend/tests/ExpenseTracker.IntegrationTests/InsightMongoTests.cs`

**Interfaces:**
- Consumes: active account opening balances, non-deleted transactions, normalization snapshots, home currency, and `UserIdentity`.
- Produces: `MonthlyInsightService.GetAsync(UserIdentity, YearMonth, RunwayAssumption?, CancellationToken)`, `MonthlyInsightResponse`, and owner-scoped `GET/PUT /api/budgets/{yyyy-MM}` plus `GET /api/insights/monthly?month=yyyy-MM&runwayExpense=...`.

- [ ] **Step 1: Write failing cash-flow aggregation tests**

Assert income, expense, net, category totals, and original-currency totals for a selected calendar month; exclude deleted transactions; use stored home-currency normalization; return `isPartial=true` plus excluded count for missing rates; never substitute a current rate.

- [ ] **Step 2: Write failing balance/runway tests**

Assert liquid balance equals active cash/bank opening balances plus all normalized income minus expenses through month end, including negative balances and excluding archived accounts. Divide by positive manual monthly expense or by the average of the latest one-to-three complete months; with no complete month require manual input; a zero/negative balance yields `0` months.

- [ ] **Step 3: Run insight tests and verify failure**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests/ExpenseTracker.UnitTests.csproj --filter "MonthlyInsightServiceTests|MonthlyBudgetTests"`

Expected: FAIL because insight/planning types are missing.

- [ ] **Step 4: Implement insight and budget domain/application services**

Use `DateOnly` month boundaries, `DecimalAmount`/`ExactDecimal`, immutable response records, and one owner/month/home-currency budget with optimistic versioning. Return calculation inputs, sample-month count, and excluded counts with every runway response.

- [ ] **Step 5: Write failing Mongo/API tests**

Cover invalid month/manual assumptions, missing profile, stale budget version, create/update/get, cross-owner 404, partial results, fewer-than-three-month average, category/currency grouping, archived and negative accounts, and stable decimal serialization.

- [ ] **Step 6: Implement persistence, contracts, endpoints, and registration**

Add owner/month unique budget index and bounded aggregation queries. Extend the API exception-handler path set to include `/api/budgets` and `/api/insights`.

- [ ] **Step 7: Verify backend and regenerate the client**

Run: `dotnet test backend/ExpenseTracker.sln --filter "Insight|Budget"`

Run: `npm --prefix frontend run api:generate && npm --prefix frontend run api:check`

Expected: all commands PASS.

- [ ] **Step 8: Commit**

Commit: `feat: add monthly insights budget and runway`

---

### Task 4: Personal dashboard interface

**Files:**
- Create: `frontend/src/features/insights/types.ts`
- Create: `frontend/src/features/insights/adapter.ts`
- Create: `frontend/src/features/insights/month-selector.tsx`
- Create: `frontend/src/features/insights/cash-flow-summary.tsx`
- Create: `frontend/src/features/insights/budget-card.tsx`
- Create: `frontend/src/features/insights/runway-card.tsx`
- Create: `frontend/src/features/insights/insight-dashboard.tsx`
- Test: `frontend/src/features/insights/adapter.test.ts`
- Test: `frontend/src/features/insights/insight-dashboard.test.tsx`
- Modify: `frontend/src/features/onboarding/ledger-entry.tsx`
- Modify: `frontend/e2e/ledger-fixture.ts`
- Create: `frontend/e2e/personal-mvp.spec.ts`

**Interfaces:**
- Consumes: Task 3 generated insight/budget contracts.
- Produces: `InsightDashboard` with selected-month state, budget editor, manual/trailing-average runway selection, and accessible partial-data explanations.

- [ ] **Step 1: Write failing adapter tests**

Assert typed month/budget/runway requests, abort-on-owner/month change, validation mapping, and no client-side recomputation of API totals.

- [ ] **Step 2: Implement the adapter and run its tests**

Run: `npm --prefix frontend test -- src/features/insights/adapter.test.ts`

Expected: PASS after implementation.

- [ ] **Step 3: Write failing dashboard tests**

Cover current/previous month selection, income/expense/net formatting, category/currency breakdowns, budget create/update, over-budget status without color-only meaning, manual and trailing-average runway, sample-size label, zero runway, partial-data warning with excluded count, loading/empty/error states, keyboard use, focus, reduced motion, and 320px layout.

- [ ] **Step 4: Implement the focused dashboard components**

Use `FinancialAmount` for amounts and semantic lists/tables for breakdowns. Render API-provided values only; display the exact calculation basis and home currency near runway.

- [ ] **Step 5: Add the end-to-end personal decision journey**

The fixture imports multi-currency activity, applies a rule, opens a month, sets the total budget, changes the runway assumption, and verifies partial-data messaging when one rate is absent.

- [ ] **Step 6: Verify the frontend slice**

Run: `npm --prefix frontend run format:check && npm --prefix frontend run lint && npm --prefix frontend run typecheck && npm --prefix frontend test && npm --prefix frontend run build && npm --prefix frontend run test:e2e -- personal-mvp.spec.ts`

Expected: all commands PASS.

- [ ] **Step 7: Commit**

Commit: `feat: add personal cash flow dashboard`

---

### Task 5: Complete owner export and personal recovery runbook

**Files:**
- Create: `backend/src/ExpenseTracker.Application/Exports/IUserDataExportReader.cs`
- Create: `backend/src/ExpenseTracker.Application/Exports/UserDataExportService.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Exports/MongoUserDataExportReader.cs`
- Create: `backend/src/ExpenseTracker.Api/Endpoints/ExportEndpoints.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/DependencyInjection.cs`
- Modify: `backend/src/ExpenseTracker.Api/Program.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Exports/UserDataExportServiceTests.cs`
- Test: `backend/tests/ExpenseTracker.IntegrationTests/ExportApiTests.cs`
- Test: `backend/tests/ExpenseTracker.IntegrationTests/ExportPrivacyTests.cs`
- Create: `frontend/src/features/exports/export-card.tsx`
- Test: `frontend/src/features/exports/export-card.test.tsx`
- Modify: `frontend/src/features/onboarding/ledger-entry.tsx`
- Create: `docs/runbooks/personal-release.md`
- Modify: `docs/README.md`
- Modify: `README.md`
- Modify: `tests/platform/test_ci_docs.py`

**Interfaces:**
- Consumes: all owner-scoped profile, account, category, transaction, normalization, import, categorization-rule, and budget readers.
- Produces: authenticated `GET /api/export` returning `application/zip`, with UTF-8 CSV files plus `manifest.json`; a UI download action; and verified Docker Desktop backup/restore instructions.

- [ ] **Step 1: Write failing export service tests**

Assert deterministic ZIP entry names, invariant decimal/date formatting, spreadsheet-formula escaping, CSV quoting, manifest schema/version, inclusion of every owner collection, exclusion of raw import statement bytes and other owners, bounded streaming, cancellation, and temporary-file cleanup.

- [ ] **Step 2: Run export tests and verify failure**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests/ExpenseTracker.UnitTests.csproj --filter UserDataExportServiceTests`

Expected: FAIL because export services are missing.

- [ ] **Step 3: Implement the export reader/service**

Stream records through `ZipArchive` entries; prefix cells beginning with `=`, `+`, `-`, or `@` with a single quote; include a manifest with export timestamp, home currency, schema version `1`, and per-file row counts; dispose every stream and delete temporary files in `finally`.

- [ ] **Step 4: Write failing API/privacy tests**

Cover authentication, cross-owner exclusion, media type/file name, cancellation cleanup, bounded safe error responses, and captured logs/traces containing none of the seeded financial values or identifiers.

- [ ] **Step 5: Implement the endpoint and UI download action**

Map `/api/export` behind authorization and add an Export card with progress, safe failure text, and no archive persistence in browser storage.

- [ ] **Step 6: Write the Windows personal-release runbook and contract test**

Document Docker Desktop prerequisite; `.env.example` setup; `docker compose up --build --detach --wait`; health/sign-in verification; safe stop; backup of `mongodb-data` and `keycloak-postgres-data`; Redis session exclusion; restore into the same application version; post-restore sign-in plus account/transaction count verification; and explicit warnings for `down --volumes`.

- [ ] **Step 7: Verify export and documentation**

Run: `dotnet test backend/ExpenseTracker.sln --filter Export`

Run: `npm --prefix frontend run format:check && npm --prefix frontend run lint && npm --prefix frontend run typecheck && npm --prefix frontend test`

Run: `python -m unittest tests.platform.test_ci_docs -v`

Expected: all commands PASS.

- [ ] **Step 8: Commit**

Commit: `feat: add owner export and personal recovery guide`

---

### Task 6: Full personal MVP verification and handoff

**Files:**
- Modify only when verification exposes a defect: files owned by Tasks 1–5
- Delete: `frontend/e2e/manual-import-preview.spec.ts`

**Interfaces:**
- Consumes: completed Tasks 1–5.
- Produces: a clean branch, complete verification evidence, updated PR, and owner-ready personal MVP.

- [ ] **Step 1: Remove the temporary synthetic preview spec**

Delete only `frontend/e2e/manual-import-preview.spec.ts`; confirm no other user file is removed.

- [ ] **Step 2: Run the complete repository verification**

Run: `dotnet format backend/ExpenseTracker.sln --verify-no-changes`

Run: `dotnet test backend/ExpenseTracker.sln`

Run: `npm --prefix frontend run format:check && npm --prefix frontend run lint && npm --prefix frontend run typecheck && npm --prefix frontend test && npm --prefix frontend run build && npm --prefix frontend run api:check`

Run: `python -m unittest discover tests/platform -v`

Expected: all commands PASS with no stale generated contract.

- [ ] **Step 3: Run the supported-stack smoke when Docker Desktop is available**

Run the documented isolated Compose smoke, personal Playwright journey, export inspection, backup, destructive test-project reset, restore, sign-in, and account/transaction count verification. If Docker Desktop is unavailable, record this as an explicit owner-machine acceptance item; do not claim it passed.

- [ ] **Step 4: Perform accessibility and privacy review**

Verify keyboard-only use, visible focus, labels, status announcements, 320px layout, contrast, reduced motion, safe exports, owner isolation, and absence of financial content in telemetry/error output.

- [ ] **Step 5: Request whole-branch review and resolve findings**

Require no Critical or Important findings and rerun affected checks after every fix.

- [ ] **Step 6: Commit verification fixes, push, and open/update the PR**

Commit only verified fixes. Target `develop`; never approve, enable auto-merge, or merge.

- [ ] **Step 7: Re-fetch the exact PR head and hand off**

Confirm the head SHA is unchanged, all required CI is green, every actionable thread is resolved, and acceptance criteria are met before assigning the repository owner.

