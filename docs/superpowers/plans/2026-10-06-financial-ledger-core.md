# Financial Ledger Core Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Deliver the responsive Sprint 2 ledger in which an authenticated user can onboard, manage accounts and categories, record and review transactions, and use deterministic one-line Quick Entry with mandatory confirmation.

**Architecture:** Extend the existing .NET 10 modular monolith with owner-scoped Domain entities, Application use cases, MongoDB repositories, minimal API endpoint modules, and OpenAPI-generated TypeScript contracts. Build a feature-first Next.js 16 transaction workspace that uses only the generated client; Quick Entry calls a non-persisting interpreter and confirms through the same authoritative transaction-create endpoint as the manual form.

**Tech Stack:** .NET 10, ASP.NET Core minimal APIs, MongoDB.Driver 3.12, xUnit, Next.js 16.3, React 19.2, TypeScript, Tailwind CSS 4, Radix primitives, openapi-fetch, Vitest/Testing Library, Playwright browser tests.

**Spec:** `docs/superpowers/specs/2026-10-06-financial-ledger-core-design.md`

## Global Constraints

- Backend remains ASP.NET Core 10/C# with Domain → Application → Infrastructure/API dependency direction; do not move backend business rules into TypeScript.
- MongoDB is the ledger system of record; Keycloak `(issuer, subject)` is the immutable ownership boundary.
- Every user-owned repository method requires `UserIdentity`; no lookup accepts only a resource identifier.
- ASP.NET OpenAPI is authoritative; every backend contract change includes regenerated `frontend/src/lib/api/generated/schema.d.ts`.
- Frontend product calls use `frontend/src/lib/api/client.ts` or feature adapters; no raw feature `fetch` and no handwritten transport DTOs.
- Money uses decimal-safe values and explicit ISO 4217 codes; transaction amounts are positive, while an account opening balance may be signed. Sprint 2 performs no currency conversion or mixed-currency aggregation.
- Quick Entry never persists directly and never auto-saves; confirmation always calls the ordinary transaction-create endpoint.
- Do not log raw Quick Entry text, merchant, note, amount, tokens, or other personal financial content.
- Core UI works from 320 through 1920 CSS pixels, at supported zoom/reflow, with no page-level horizontal overflow.
- WCAG 2.2 AA is the core-flow baseline; prediction, validation, and financial direction cannot rely on color alone.
- Use test-first development and preserve the user's unrelated work.

## Review Focus

- A valid identifier belonging to another user must look not-found and must never leak whether the resource exists; Tasks 1–3 add cross-user API and repository tests.
- Locale amounts, ambiguous symbols, multiple amounts, unsupported transfers/splits, and OCR-like text must produce a reviewable or unsupported draft rather than a confident wrong write; Task 6 adds the adversarial evaluation corpus and calibration gate.
- A transaction must not survive an archived/mismatched account or wrong-type category race; Task 3 tests authoritative revalidation at write time.
- Long currency values, translated labels, validation messages, and 400% reflow must keep every action reachable without page-level horizontal scrolling; Tasks 4–7 add component and browser tests.
- A stale edit must return a concurrency conflict and preserve the user's unsaved form values; Tasks 1–3 establish version tokens and Task 5 tests the recovery UI.

---

## File Structure

### Backend

- `backend/src/ExpenseTracker.Domain/Common/EntityId.cs`: validated opaque entity identifiers.
- `backend/src/ExpenseTracker.Domain/Common/EntityVersion.cs`: optimistic-concurrency token.
- `backend/src/ExpenseTracker.Domain/Money/CurrencyCode.cs`: ISO 4217 validation and normalization.
- `backend/src/ExpenseTracker.Domain/Money/MoneyAmount.cs`: decimal-safe monetary value; consuming entities apply signed/positive rules.
- `backend/src/ExpenseTracker.Domain/Profiles/UserProfile.cs`: profile bootstrap and updates.
- `backend/src/ExpenseTracker.Domain/Accounts/FinancialAccount.cs`: account lifecycle and immutable opening balance.
- `backend/src/ExpenseTracker.Domain/Categories/Category.cs`: personal/system category rules.
- `backend/src/ExpenseTracker.Domain/Transactions/FinancialTransaction.cs`: transaction invariants and soft deletion.
- `backend/src/ExpenseTracker.Application/Profiles/*`: profile contracts/use cases.
- `backend/src/ExpenseTracker.Application/Accounts/*`: account contracts/use cases.
- `backend/src/ExpenseTracker.Application/Categories/*`: category contracts/use cases.
- `backend/src/ExpenseTracker.Application/Transactions/*`: CRUD, queries, cursor, summaries, and interpreter contracts.
- `backend/src/ExpenseTracker.Infrastructure/Persistence/Documents/*`: MongoDB-only document models.
- `backend/src/ExpenseTracker.Infrastructure/Persistence/Repositories/*`: owner-scoped MongoDB repository implementations.
- `backend/src/ExpenseTracker.Infrastructure/Persistence/LedgerIndexes.cs`: idempotent index creation.
- `backend/src/ExpenseTracker.Api/Endpoints/ProfileEndpoints.cs`: `/api/profile` transport boundary.
- `backend/src/ExpenseTracker.Api/Endpoints/AccountEndpoints.cs`: `/api/accounts` transport boundary.
- `backend/src/ExpenseTracker.Api/Endpoints/CategoryEndpoints.cs`: `/api/categories` transport boundary.
- `backend/src/ExpenseTracker.Api/Endpoints/TransactionEndpoints.cs`: CRUD/query transport boundary.
- `backend/src/ExpenseTracker.Api/Endpoints/TransactionInterpretationEndpoints.cs`: bounded non-persisting interpretation boundary.
- `backend/tests/ExpenseTracker.UnitTests/*`: Domain, Application, parsing, and evaluation tests.
- `backend/tests/ExpenseTracker.IntegrationTests/Ledger*Tests.cs`: authenticated endpoint and live-Mongo contracts.

### Frontend

- `frontend/src/app/page.tsx`: authenticated product entry that routes onboarding versus workspace.
- `frontend/src/features/onboarding/*`: profile and first-account flow.
- `frontend/src/features/accounts/*`: account presentation and editor.
- `frontend/src/features/categories/*`: category presentation and editor.
- `frontend/src/features/transactions/api.ts`: generated-client adapter only.
- `frontend/src/features/transactions/transaction-workspace.tsx`: responsive feature composition.
- `frontend/src/features/transactions/quick-entry.tsx`: text capture and interpretation request.
- `frontend/src/features/transactions/transaction-preview.tsx`: editable prediction preview.
- `frontend/src/features/transactions/transaction-form.tsx`: authoritative manual/confirmed form.
- `frontend/src/features/transactions/transaction-list.tsx`: desktop table/adaptive mobile cards.
- `frontend/src/features/transactions/transaction-filters.tsx`: URL-backed filters.
- `frontend/src/components/shell/product-shell.tsx`: mobile bottom navigation and desktop sidebar.
- `frontend/src/components/ui/{dialog,field,input,select,sheet}.tsx`: reusable accessible primitives.
- `frontend/e2e/ledger-responsive.spec.ts`: true-browser viewport, zoom/reflow, keyboard, and overflow checks.
- `frontend/playwright.config.ts`: local/CI browser-test configuration.

## Task 1: Domain primitives, profile bootstrap, and persistence test foundation

**Files:**
- Create: `backend/tests/ExpenseTracker.UnitTests/ExpenseTracker.UnitTests.csproj`
- Create: `backend/tests/ExpenseTracker.UnitTests/Money/MoneyTests.cs`
- Create: `backend/tests/ExpenseTracker.UnitTests/Profiles/UserProfileTests.cs`
- Create: `backend/src/ExpenseTracker.Domain/Common/EntityId.cs`
- Create: `backend/src/ExpenseTracker.Domain/Common/EntityVersion.cs`
- Create: `backend/src/ExpenseTracker.Domain/Money/CurrencyCode.cs`
- Create: `backend/src/ExpenseTracker.Domain/Money/MoneyAmount.cs`
- Create: `backend/src/ExpenseTracker.Domain/Profiles/UserProfile.cs`
- Create: `backend/src/ExpenseTracker.Application/Profiles/IUserProfileRepository.cs`
- Create: `backend/src/ExpenseTracker.Application/Profiles/UserProfileService.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Documents/UserProfileDocument.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Repositories/MongoUserProfileRepository.cs`
- Create: `backend/src/ExpenseTracker.Api/Endpoints/ProfileEndpoints.cs`
- Create: `backend/tests/ExpenseTracker.IntegrationTests/LedgerProfileTests.cs`
- Modify: `backend/ExpenseTracker.sln`
- Modify: `backend/src/ExpenseTracker.Infrastructure/DependencyInjection.cs`
- Modify: `backend/src/ExpenseTracker.Api/Program.cs`

**Interfaces:**
- Consumes: `ICurrentUser.RequireIdentity(): UserIdentity`.
- Produces: `CurrencyCode.Create(string)`, `MoneyAmount.Create(decimal)`, `UserProfileService.GetOrCreateAsync(UserIdentity, CancellationToken)`, `UserProfileService.UpdateAsync(UserIdentity, UpdateUserProfileCommand, CancellationToken)`, and the authenticated `GET/PUT /api/profile` contracts.

- [ ] **Step 1: Write failing Domain tests**

Add tests named `CurrencyCode_normalizes_supported_iso_code`, `CurrencyCode_rejects_unknown_or_malformed_code`, `MoneyAmount_preserves_signed_decimal_precision`, `Profile_bootstrap_uses_issuer_and_subject_not_email`, and `Profile_update_advances_version` with exact assertions from the spec.

- [ ] **Step 2: Run the focused tests and verify the test project or types are missing**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests --filter "MoneyTests|UserProfileTests"`

Expected: FAIL because the test project/types do not exist.

- [ ] **Step 3: Add the unit-test project and minimal Domain primitives**

Add the xUnit project to `backend/ExpenseTracker.sln`. Implement immutable value types and `UserProfile` methods with signatures exercised by Step 1; do not reference ASP.NET Core or MongoDB.

- [ ] **Step 4: Run Domain tests and verify they pass**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests --filter "MoneyTests|UserProfileTests"`

Expected: PASS.

- [ ] **Step 5: Write failing profile service and endpoint tests**

Test idempotent bootstrap, allowed updates, invalid home currency, unauthenticated 401, and two identities sharing an email but receiving different profiles. Add a stale `version` update expecting `409 Conflict`.

- [ ] **Step 6: Implement profile repository, service, endpoint, and registrations**

Repository signatures must require `UserIdentity owner`. Endpoint DTOs exclude `ownerKey`; errors use Problem Details. Use an in-memory repository double in ordinary API tests so the default backend CI does not require MongoDB.

- [ ] **Step 7: Run focused and full backend verification**

Run: `dotnet test backend/ExpenseTracker.sln --filter "UserProfile|LedgerProfile"`

Then: `dotnet test backend/ExpenseTracker.sln`

Expected: PASS.

- [ ] **Step 8: Commit the profile foundation**

```bash
git add backend
git commit -m "feat(ledger): add user profile foundation"
```

## Task 2: Owner-scoped accounts and categories

**Files:**
- Create: `backend/src/ExpenseTracker.Domain/Accounts/FinancialAccount.cs`
- Create: `backend/src/ExpenseTracker.Domain/Categories/Category.cs`
- Create: `backend/src/ExpenseTracker.Application/Accounts/IFinancialAccountRepository.cs`
- Create: `backend/src/ExpenseTracker.Application/Accounts/FinancialAccountService.cs`
- Create: `backend/src/ExpenseTracker.Application/Categories/ICategoryRepository.cs`
- Create: `backend/src/ExpenseTracker.Application/Categories/CategoryService.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Documents/FinancialAccountDocument.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Documents/CategoryDocument.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Repositories/MongoFinancialAccountRepository.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Repositories/MongoCategoryRepository.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/LedgerIndexes.cs`
- Create: `backend/src/ExpenseTracker.Api/Endpoints/AccountEndpoints.cs`
- Create: `backend/src/ExpenseTracker.Api/Endpoints/CategoryEndpoints.cs`
- Create: `backend/tests/ExpenseTracker.UnitTests/Accounts/FinancialAccountTests.cs`
- Create: `backend/tests/ExpenseTracker.UnitTests/Categories/CategoryTests.cs`
- Create: `backend/tests/ExpenseTracker.IntegrationTests/LedgerAccountCategoryTests.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/DependencyInjection.cs`
- Modify: `backend/src/ExpenseTracker.Api/Program.cs`

**Interfaces:**
- Consumes: Task 1 identity, identifier, version, currency, and amount types.
- Produces: `FinancialAccountService` CRUD/archive operations; `CategoryService` list/create/update/archive operations; `GET/POST/PATCH/DELETE /api/accounts`; `GET/POST/PATCH/DELETE /api/categories`.

- [ ] **Step 1: Write failing account and category Domain tests**

Cover cash/bank type validation, immutable opening balance, archive transition, normalized per-owner name uniqueness, system-default immutability, personal-category ownership, type immutability when referenced, and stale version rejection.

- [ ] **Step 2: Run tests and verify failure**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests --filter "FinancialAccountTests|CategoryTests"`

Expected: FAIL because entities do not exist.

- [ ] **Step 3: Implement minimal Domain entities**

Expose behavior methods instead of public setters. Amount remains decimal; timestamps come from an injected application clock rather than `DateTime.UtcNow` inside Domain.

- [ ] **Step 4: Run Domain tests and verify pass**

Run the Step 2 command. Expected: PASS.

- [ ] **Step 5: Write failing Application/API tests**

Assert authenticated CRUD, bounded names, ISO currency validation, duplicate-name conflict, system-category mutation rejection, archive semantics, stale update conflict, unauthenticated 401, and cross-user IDs returning 404 for read/update/delete.

- [ ] **Step 6: Implement owner-scoped repositories, services, indexes, and endpoints**

Every repository signature begins with `UserIdentity owner`. Create indexes for owner/name/status and category owner/type/name/status. Seed system defaults idempotently without assigning a user owner.

- [ ] **Step 7: Regenerate and type-check the frontend contract**

Run: `npm --prefix frontend run api:generate`

Then: `npm --prefix frontend run api:check && npm --prefix frontend run typecheck`

Expected: generated definitions include profile/account/category routes and all checks pass.

- [ ] **Step 8: Run backend verification and commit**

Run: `dotnet test backend/ExpenseTracker.sln`

```bash
git add backend frontend/src/lib/api/generated/schema.d.ts
git commit -m "feat(ledger): add accounts and categories"
```

## Task 3: Transaction CRUD, filtering, pagination, and real Mongo contracts

**Files:**
- Create: `backend/src/ExpenseTracker.Domain/Transactions/FinancialTransaction.cs`
- Create: `backend/src/ExpenseTracker.Application/Transactions/ITransactionRepository.cs`
- Create: `backend/src/ExpenseTracker.Application/Transactions/TransactionCursor.cs`
- Create: `backend/src/ExpenseTracker.Application/Transactions/TransactionService.cs`
- Create: `backend/src/ExpenseTracker.Application/Transactions/TransactionQueries.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Documents/FinancialTransactionDocument.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Repositories/MongoTransactionRepository.cs`
- Create: `backend/src/ExpenseTracker.Api/Endpoints/TransactionEndpoints.cs`
- Create: `backend/tests/ExpenseTracker.UnitTests/Transactions/FinancialTransactionTests.cs`
- Create: `backend/tests/ExpenseTracker.UnitTests/Transactions/TransactionCursorTests.cs`
- Create: `backend/tests/ExpenseTracker.IntegrationTests/LedgerTransactionTests.cs`
- Create: `backend/tests/ExpenseTracker.IntegrationTests/LedgerMongoIntegrationTests.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/Persistence/LedgerIndexes.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/DependencyInjection.cs`
- Modify: `backend/src/ExpenseTracker.Api/Program.cs`
- Modify: `.github/workflows/platform-ci.yml`

**Interfaces:**
- Consumes: Task 2 account/category services and ownership contracts.
- Produces: `TransactionService.CreateAsync`, `GetAsync`, `UpdateAsync`, `DeleteAsync`; `TransactionQueries.ListAsync(UserIdentity, TransactionFilter, TransactionCursor?, int, CancellationToken)`; CRUD and cursor-paginated `/api/transactions` contracts.

- [ ] **Step 1: Write failing transaction and cursor unit tests**

Assert positive transaction amount, account-derived currency, type/category match, calendar date, soft delete, immutable owner, deterministic `(occurredOn,id)` cursor ordering, malformed cursor rejection, and stale version conflict.

- [ ] **Step 2: Run tests and verify failure**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests --filter "FinancialTransactionTests|TransactionCursorTests"`

Expected: FAIL because transaction types are missing.

- [ ] **Step 3: Implement Domain transaction and opaque cursor**

Use URL-safe opaque cursor encoding that contains only order keys, not owner information. Cursor decoding returns a validation result rather than throwing transport exceptions.

- [ ] **Step 4: Run unit tests and verify pass**

Run the Step 2 command. Expected: PASS.

- [ ] **Step 5: Write failing transaction API tests**

Cover create/get/update/delete, wrong account owner, wrong category owner/type, archived references, mismatched client currency, filters, bounded limit, stable next cursor, deleted omission, stale update, authentication, and cross-user 404 behavior.

- [ ] **Step 6: Implement services, repository, indexes, and endpoints**

Re-read account and category authoritatively during create/update. Map validation to 400/422, duplicate/concurrency to 409, inaccessible IDs to 404, and successful soft delete to 204.

- [ ] **Step 7: Add opt-in live-Mongo contract tests**

Under `LEDGER_LIVE_TESTS=1`, use the configured disposable Compose MongoDB to verify BSON decimal representation, unique/profile indexes, owner-prefixed queries, cursor ordering, and soft-delete filtering. Skip with a clear message when the variable is absent.

- [ ] **Step 8: Add the live ledger filter to Compose CI**

After Compose is healthy, run `dotnet test tests/ExpenseTracker.IntegrationTests --filter FullyQualifiedName~LedgerMongoIntegrationTests` with `LEDGER_LIVE_TESTS=1`.

- [ ] **Step 9: Regenerate contracts and run verification**

Run:

```bash
npm --prefix frontend run api:generate
npm --prefix frontend run api:check
dotnet test backend/ExpenseTracker.sln
npm --prefix frontend run typecheck
```

Expected: PASS.

- [ ] **Step 10: Commit transaction core**

```bash
git add backend frontend/src/lib/api/generated/schema.d.ts .github/workflows/platform-ci.yml
git commit -m "feat(ledger): add transaction lifecycle"
```

## Task 4: Responsive product shell and onboarding

**Files:**
- Create: `frontend/src/components/shell/product-shell.tsx`
- Create: `frontend/src/components/shell/product-shell.test.tsx`
- Create: `frontend/src/components/ui/field.tsx`
- Create: `frontend/src/components/ui/input.tsx`
- Create: `frontend/src/components/ui/select.tsx`
- Create: `frontend/src/features/onboarding/api.ts`
- Create: `frontend/src/features/onboarding/onboarding-flow.tsx`
- Create: `frontend/src/features/onboarding/onboarding-flow.test.tsx`
- Create: `frontend/src/features/accounts/account-form.tsx`
- Create: `frontend/src/features/categories/category-manager.tsx`
- Modify: `frontend/src/app/page.tsx`
- Modify: `frontend/src/app/page.test.tsx`
- Modify: `frontend/src/app/globals.css`
- Modify: `frontend/src/components/ui/button.tsx`

**Interfaces:**
- Consumes: generated profile/account/category contracts from Tasks 1–2.
- Produces: `ProductShell({ children, accountControls })`, onboarding completion, first-account creation, and reusable 44px-minimum form controls.

- [ ] **Step 1: Read the installed Next.js App Router guidance relevant to server/client boundaries**

Read only the relevant documents under `frontend/node_modules/next/dist/docs/` before choosing server versus client component boundaries. Record no speculative framework changes.

- [ ] **Step 2: Write failing shell and onboarding component tests**

Assert phone bottom navigation, desktop sidebar semantics, skip link, 44px control classes, unauthenticated sign-in behavior, authenticated profile bootstrap, first-account validation, successful onboarding transition, focus on the first invalid field, and axe with no violations.

- [ ] **Step 3: Run focused frontend tests and verify failure**

Run: `npm --prefix frontend test -- src/components/shell/product-shell.test.tsx src/features/onboarding/onboarding-flow.test.tsx src/app/page.test.tsx`

Expected: FAIL because new components do not exist.

- [ ] **Step 4: Implement generated-client adapters and responsive shell**

Adapters may map transport types to presentation view models but may not duplicate backend validation. Use CSS/Tailwind breakpoints and container behavior, never user-agent device detection.

- [ ] **Step 5: Implement onboarding and reusable form controls**

Keep account currency explicit, preserve errors, and move focus predictably. Remove static demo content from the authenticated product route once real profile state is wired.

- [ ] **Step 6: Run focused and full frontend checks**

Run:

```bash
npm --prefix frontend test -- src/components/shell/product-shell.test.tsx src/features/onboarding/onboarding-flow.test.tsx src/app/page.test.tsx
npm --prefix frontend run lint
npm --prefix frontend run typecheck
npm --prefix frontend test
```

Expected: PASS.

- [ ] **Step 7: Commit shell and onboarding**

```bash
git add frontend
git commit -m "feat(web): add responsive ledger onboarding"
```

## Task 5: Responsive manual transaction workspace

**Files:**
- Create: `frontend/src/components/ui/dialog.tsx`
- Create: `frontend/src/components/ui/sheet.tsx`
- Create: `frontend/src/features/transactions/api.ts`
- Create: `frontend/src/features/transactions/types.ts`
- Create: `frontend/src/features/transactions/transaction-workspace.tsx`
- Create: `frontend/src/features/transactions/transaction-workspace.test.tsx`
- Create: `frontend/src/features/transactions/transaction-form.tsx`
- Create: `frontend/src/features/transactions/transaction-form.test.tsx`
- Create: `frontend/src/features/transactions/transaction-list.tsx`
- Create: `frontend/src/features/transactions/transaction-list.test.tsx`
- Create: `frontend/src/features/transactions/transaction-filters.tsx`
- Create: `frontend/src/features/transactions/transaction-filters.test.tsx`
- Modify: `frontend/src/app/page.tsx`
- Modify: `frontend/src/app/globals.css`

**Interfaces:**
- Consumes: generated transaction/account/category contracts and `ProductShell`.
- Produces: `TransactionWorkspace`, `TransactionForm({ initialDraft?, mode, onSaved })`, adaptive `TransactionList`, and URL-backed `TransactionFilters`.

- [ ] **Step 1: Write failing adapter and form tests**

Assert generated-client use, no independent currency field, account-derived currency display, type-compatible categories, preserved values after validation/network/conflict errors, create/edit success, delete confirmation, and focus return after sheet/dialog close.

- [ ] **Step 2: Write failing list/filter/workspace tests**

Assert loading, empty, retry, paginated results, mixed currencies shown separately, URL filter serialization, stale response cancellation, desktop table semantics, equivalent mobile-card information/actions, large amount labels, and non-color income/expense cues.

- [ ] **Step 3: Run focused tests and verify failure**

Run: `npm --prefix frontend test -- src/features/transactions`

Expected: FAIL because the feature files do not exist.

- [ ] **Step 4: Implement generated-client adapter and workspace state**

Keep server filters canonical in the URL. Do not calculate a mixed-currency total. Cancel or ignore stale requests when filters change.

- [ ] **Step 5: Implement manual form, adaptive editor, list, and filters**

Use a full-screen/bottom-sheet composition below the chosen content breakpoint and a side sheet above it. Render a semantic table only where it fits; mobile cards expose the same labels and actions.

- [ ] **Step 6: Run frontend verification**

Run:

```bash
npm --prefix frontend test -- src/features/transactions
npm --prefix frontend run format:check
npm --prefix frontend run lint
npm --prefix frontend run typecheck
npm --prefix frontend test
npm --prefix frontend run build
```

Expected: PASS.

- [ ] **Step 7: Commit manual workspace**

```bash
git add frontend
git commit -m "feat(web): add responsive transaction workspace"
```

## Task 6: Deterministic Quick Entry and confirmation preview

**Files:**
- Create: `backend/src/ExpenseTracker.Application/Transactions/Interpretation/ITransactionDraftInterpreter.cs`
- Create: `backend/src/ExpenseTracker.Application/Transactions/Interpretation/TransactionDraft.cs`
- Create: `backend/src/ExpenseTracker.Application/Transactions/Interpretation/DeterministicTransactionDraftInterpreter.cs`
- Create: `backend/src/ExpenseTracker.Application/Transactions/Interpretation/InterpretationRules.cs`
- Create: `backend/src/ExpenseTracker.Api/Endpoints/TransactionInterpretationEndpoints.cs`
- Create: `backend/tests/ExpenseTracker.UnitTests/Transactions/QuickEntryCorpus.cs`
- Create: `backend/tests/ExpenseTracker.UnitTests/Transactions/TransactionDraftInterpreterTests.cs`
- Create: `backend/tests/ExpenseTracker.IntegrationTests/TransactionInterpretationEndpointTests.cs`
- Create: `frontend/src/features/transactions/quick-entry.tsx`
- Create: `frontend/src/features/transactions/quick-entry.test.tsx`
- Create: `frontend/src/features/transactions/transaction-preview.tsx`
- Create: `frontend/src/features/transactions/transaction-preview.test.tsx`
- Modify: `backend/src/ExpenseTracker.Api/Program.cs`
- Modify: `frontend/src/features/transactions/api.ts`
- Modify: `frontend/src/features/transactions/transaction-workspace.tsx`
- Modify: `frontend/src/features/transactions/transaction-form.tsx`

**Interfaces:**
- Consumes: Task 3 account/category/merchant history and create-transaction path; Task 5 form/workspace.
- Produces: `ITransactionDraftInterpreter.InterpretAsync(UserIdentity, InterpretTransactionRequest, CancellationToken)`, field-level `DraftField<T>(Value, Source, Confidence, Warning?)`, `POST /api/transactions/interpret`, `QuickEntry`, and `TransactionPreview`.

- [ ] **Step 1: Write the failing supported-grammar corpus tests**

Pin routine inputs for ISO/symbol currencies, locale decimals, explicit dates, income/expense keywords, merchant history, home-currency defaults, category/account suggestions, and incomplete input. Require exact supported-field output and source labels.

- [ ] **Step 2: Write failing adversarial and calibration tests**

Include ambiguous `$`/`¥`, multiple amounts/currencies, transfer fees, splits, refunds, written numbers, OCR-like mistakes, unsupported transfers, and missing amounts. Assert unsupported/unresolved results and require `RequiresReview=true` whenever a required field is incorrect or unresolved.

- [ ] **Step 3: Run interpreter tests and verify failure**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests --filter TransactionDraftInterpreterTests`

Expected: FAIL because interpreter types are missing.

- [ ] **Step 4: Implement the minimal deterministic interpreter**

Rules are ordered, individually named, and culture-explicit. Prefer unresolved over guessed. Merchant-history queries require the owner. No raw input is logged or stored.

- [ ] **Step 5: Run corpus tests and record metrics**

Run the Step 3 command. Expected: PASS with 100% documented supported grammar and zero unsafe adversarial drafts. Emit per-field/scenario metrics only from non-sensitive fixture labels.

- [ ] **Step 6: Write failing endpoint privacy/rate/validation tests**

Assert authentication, bounded text length, independent rate limit, safe errors, cancellation, owner-scoped history, absence of raw text/amount in captured logs, and no transaction persisted by interpretation.

- [ ] **Step 7: Implement interpretation endpoint and registrations**

Return 200 for safe partial drafts with warnings; reserve Problem Details for malformed requests or service failures. Do not call transaction creation.

- [ ] **Step 8: Regenerate frontend API contract**

Run: `npm --prefix frontend run api:generate && npm --prefix frontend run api:check`

Expected: interpretation schema includes field source, confidence, warnings, and unsupported-operation status.

- [ ] **Step 9: Write failing Quick Entry and preview tests**

Assert keyboard focus shortcut, text preserved on failure, editable preview, uncertainty labels, unsupported-operation messaging, manual-form prefill, no submit without explicit confirmation, and confirmation calling the ordinary create adapter exactly once.

- [ ] **Step 10: Implement Quick Entry and preview composition**

Keep Quick Entry full-width on phones and visually primary at larger widths. Escape closes preview without losing source text; confirmation remains a deliberate labelled action.

- [ ] **Step 11: Run full contract/backend/frontend verification**

Run:

```bash
dotnet test backend/ExpenseTracker.sln
npm --prefix frontend run api:check
npm --prefix frontend run format:check
npm --prefix frontend run lint
npm --prefix frontend run typecheck
npm --prefix frontend test
npm --prefix frontend run build
```

Expected: PASS.

- [ ] **Step 12: Commit Quick Entry**

```bash
git add backend frontend
git commit -m "feat(ledger): add deterministic quick entry"
```

## Task 7: Browser-level responsive, accessibility, privacy, and documentation gate

**Files:**
- Create: `frontend/playwright.config.ts`
- Create: `frontend/e2e/ledger-responsive.spec.ts`
- Create: `frontend/e2e/ledger-keyboard.spec.ts`
- Create: `frontend/e2e/fixtures/ledger-api.ts`
- Modify: `frontend/package.json`
- Modify: `frontend/package-lock.json`
- Modify: `.github/workflows/frontend-ci.yml`
- Modify: `docs/architecture.md`
- Modify: `docs/development.md`
- Modify: `README.md`

**Interfaces:**
- Consumes: all previous tasks' product flows.
- Produces: reproducible Playwright gates, responsive acceptance evidence, and durable ledger/Quick Entry development documentation.

- [ ] **Step 1: Install and pin Playwright test tooling**

Run: `npm --prefix frontend install --save-dev --save-exact @playwright/test`

Add scripts `test:e2e` and `test:e2e:install` without replacing Vitest.

- [ ] **Step 2: Write failing responsive browser tests**

At 320, 390, 768, 1024, 1440, and 1920 pixel widths, assert `document.documentElement.scrollWidth <= document.documentElement.clientWidth`, reachable navigation, Quick Entry, filters, add/edit actions, adaptive editor/list modes, long merchant/category strings, validation text, and large currency amounts.

- [ ] **Step 3: Write failing reflow and keyboard tests**

Exercise browser zoom/reflow equivalents, text scaling where supported, Tab/Shift+Tab order, focus trapping/return, Escape behavior, reduced motion, and complete Quick Entry → preview → confirm plus manual fallback workflows.

- [ ] **Step 4: Run browser tests and verify the initial failures**

Run: `npm --prefix frontend run test:e2e`

Expected: FAIL until configuration/fixtures and any discovered responsive issues are complete.

- [ ] **Step 5: Add deterministic API fixtures and fix only evidenced UI defects**

Intercept generated-client network boundaries with representative authenticated ledger data. Do not weaken assertions or add unrelated visual redesign.

- [ ] **Step 6: Run browser tests and verify pass**

Run: `npm --prefix frontend run test:e2e`

Expected: PASS at every viewport with no horizontal-overflow or keyboard failures.

- [ ] **Step 7: Add the browser suite to frontend CI**

Install the pinned Chromium browser/dependencies, build/start the Next.js standalone output, run Playwright, and upload bounded traces/screenshots only on failure. Fixtures must contain no secrets or real financial data.

- [ ] **Step 8: Update durable documentation**

Document ledger boundaries, one authoritative write path, interpretation privacy, unsupported Sprint 2 behavior, responsive conventions, test commands, and the future local-model seam. Remove statements that present the static demo as the product experience.

- [ ] **Step 9: Run complete repository verification**

Run:

```bash
python scripts/validate_agent_configuration.py
dotnet format backend/ExpenseTracker.sln whitespace --verify-no-changes
dotnet format backend/ExpenseTracker.sln analyzers --verify-no-changes
dotnet build backend/ExpenseTracker.sln --configuration Release
dotnet test backend/ExpenseTracker.sln --configuration Release --no-build
npm --prefix frontend run api:check
npm --prefix frontend run format:check
npm --prefix frontend run lint
npm --prefix frontend run typecheck
npm --prefix frontend test
npm --prefix frontend run build
npm --prefix frontend run test:e2e
```

Expected: every command exits 0.

- [ ] **Step 10: Commit verification and documentation**

```bash
git add frontend .github/workflows/frontend-ci.yml README.md docs
git commit -m "test(ledger): verify responsive product flows"
```

## Final branch review

- [ ] Confirm the branch contains only Sprint 2 ledger/spec/plan work.
- [ ] Re-run the complete verification command set from Task 7.
- [ ] Request a fresh whole-branch correctness, security, privacy, accessibility, responsive, and architecture review.
- [ ] Resolve or technically rebut every actionable review finding in its original thread before owner handoff.
- [ ] If a PR is created, verify its head SHA, required checks, and unresolved conversations immediately before assigning it to the repository owner.
- [ ] Do not approve, auto-merge, or merge; only the repository owner performs final approval and merge.
