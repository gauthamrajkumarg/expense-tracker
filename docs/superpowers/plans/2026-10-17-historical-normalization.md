# Historical Currency Normalization Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Deliver a deterministic, auditable Sprint 3 currency-normalization workflow with local synthetic data, persisted provenance, explicit recalculation, and a responsive ledger UI.

**Architecture:** Original transactions remain authoritative. Application services obtain historical rates through replaceable provider/cache interfaces and append owner-scoped normalization snapshots in MongoDB; authenticated API responses expose the current snapshot and explicit recalculation commands. The Next.js UI consumes only generated contracts and renders original values, normalized values, and provenance without depending on a live provider.

**Tech Stack:** ASP.NET Core 10, C# Clean Architecture, MongoDB, OpenAPI, Next.js/React/TypeScript/Tailwind, Vitest, Playwright, xUnit, OpenTelemetry.

**Spec:** `docs/superpowers/specs/2026-10-17-historical-normalization-design.md`

## Global Constraints

- Preserve original transaction amount and currency; normalization never mutates the source transaction.
- Express rates as target-currency units per one source-currency unit and transport all monetary values/rates as invariant decimal strings.
- Round exactly once with midpoint-to-even using committed target-currency minor-unit metadata.
- Never substitute a current or nearest rate when the effective date is unavailable.
- Every user-owned read/write is scoped by exact authenticated issuer and subject.
- Live exchange-rate integration and Redis rate caching are deferred; deterministic local/test fixtures and MongoDB caching are required now.
- Demo data requires both an allowed non-production environment and private `DemoData:Enabled=true`; no public browser switch.
- Provider bodies, amounts, transaction IDs, merchant text, notes, and owner identifiers are excluded from telemetry.
- Backend contract changes and regenerated `frontend/src/lib/api/generated/schema.d.ts` ship together.

## Review Focus

- A zero, negative, excessive-scale, or overflowing rate/amount is rejected without partial snapshot persistence (Task 1 tests).
- Weekend/holiday/missing-date fixtures remain unavailable and never drift to another date (Tasks 1 and 2 tests).
- Transaction updates racing with normalization cannot expose a snapshot for the wrong transaction version (Task 3 tests).
- Recalculation interrupted between batches resumes without duplicate snapshots or cross-owner access (Tasks 3 and 4 tests).
- Production-like configuration cannot activate demo seeding even if `DemoData:Enabled=true` is supplied (Task 5 tests).

---

### Task 1: Define exact currency conversion rules and provider contracts

**Files:**
- Modify: `backend/src/ExpenseTracker.Domain/Money/CurrencyCode.cs`
- Create: `backend/src/ExpenseTracker.Domain/Money/CurrencyMinorUnits.cs`
- Create: `backend/src/ExpenseTracker.Application/ExchangeRates/HistoricalRate.cs`
- Create: `backend/src/ExpenseTracker.Application/ExchangeRates/IHistoricalExchangeRateProvider.cs`
- Create: `backend/src/ExpenseTracker.Application/ExchangeRates/IExchangeRateCache.cs`
- Create: `backend/src/ExpenseTracker.Application/ExchangeRates/CurrencyConverter.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Money/CurrencyConversionTests.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/ExchangeRates/ExchangeRateContractTests.cs`

**Interfaces:**
- Produces: `HistoricalRateRequest(string SourceCurrency, string TargetCurrency, DateOnly EffectiveDate)`.
- Produces: `HistoricalRateResult` with status `Available|Stale|Unavailable`, invariant rate string, provider, data-set version, effective timestamp, retrieval timestamp, and bounded reason.
- Produces: `IHistoricalExchangeRateProvider.GetAsync(HistoricalRateRequest, CancellationToken)`.
- Produces: `IExchangeRateCache.FindAsync(HistoricalRateCacheKey, CancellationToken)` and `StoreAsync(HistoricalRateCacheEntry, CancellationToken)`.
- Produces: `CurrencyConverter.Convert(MoneyAmount source, CurrencyCode target, ExactDecimal rate)` returning normalized `MoneyAmount` plus rounding metadata.

- [ ] **Step 1: Write failing domain/contract tests**

Cover direct `USD→THB`, inverse `THB→USD`, same-currency rate `1`, JPY zero minor units, THB two minor units, midpoint-to-even, maximum supported amounts, unsupported currencies, zero/negative/excessive-scale rates, and absence of nearest/current-date fallback.

- [ ] **Step 2: Run the focused tests and confirm RED**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests --filter "FullyQualifiedName~CurrencyConversionTests|FullyQualifiedName~ExchangeRateContractTests"`

Expected: FAIL because the conversion metadata and interfaces do not exist.

- [ ] **Step 3: Implement the minimal domain metadata and Application contracts**

Keep Domain free of Infrastructure. Normalize codes through existing `CurrencyCode`; use exact decimal arithmetic and a committed supported-currency minor-unit map.

- [ ] **Step 4: Run focused and complete unit tests**

Run: `dotnet test backend/tests/ExpenseTracker.UnitTests`

Expected: PASS.

- [ ] **Step 5: Commit**

Commit: `feat(currency): define historical conversion rules`

### Task 2: Implement deterministic fixtures and durable Mongo rate caching

**Files:**
- Create: `backend/src/ExpenseTracker.Infrastructure/ExchangeRates/DeterministicRateOptions.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/ExchangeRates/DeterministicHistoricalRateProvider.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/ExchangeRates/DeterministicRateFixture.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/ExchangeRates/MongoExchangeRateCache.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Ledger/ExchangeRateCacheDocument.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/Persistence/Ledger/LedgerIndexes.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/DependencyInjection.cs`
- Create: `backend/src/ExpenseTracker.Api/Configuration/DeterministicRateSettings.cs`
- Create: `backend/src/ExpenseTracker.Api/Fixtures/exchange-rates.v1.json`
- Test: `backend/tests/ExpenseTracker.UnitTests/ExchangeRates/DeterministicRateProviderTests.cs`
- Test: `backend/tests/ExpenseTracker.IntegrationTests/ExchangeRateMongoIntegrationTests.cs`

**Interfaces:**
- Consumes: Task 1 provider/cache contracts and `HistoricalRateCacheKey`.
- Produces: provider name `deterministic-fixture`, data-set version `v1`, and Mongo unique key `(provider, dataSetVersion, sourceCurrency, targetCurrency, effectiveDate)` with simple collation.

- [ ] **Step 1: Write failing fixture/provider tests**

Assert exact direct, inverse, same-currency, stale, missing, weekend/date-boundary, malformed-fixture, and cancellation results. Assert fixture lookup never reaches another date.

- [ ] **Step 2: Write failing live Mongo cache tests**

Assert miss/store/hit, restart persistence, concurrent equivalent upserts, canonical currency keys, data-set-version isolation, and no available entry after provider failure.

- [ ] **Step 3: Run focused tests and confirm RED**

Run unit tests for `DeterministicRateProviderTests`; run `ExchangeRateMongoIntegrationTests` with the repository's live-ledger Mongo environment variables.

Expected: FAIL because provider/cache implementations and indexes do not exist.

- [ ] **Step 4: Implement fixture parsing, provider lookup, Mongo cache, settings validation, and DI**

Reject duplicate keys, non-positive rates, invalid currency codes, invalid dates, and excessive decimal scale at startup. Do not add Redis or a live HTTP client.

- [ ] **Step 5: Run focused tests and backend formatting**

Run: `dotnet test` for both focused suites, then `dotnet format backend/ExpenseTracker.sln --verify-no-changes`.

Expected: PASS.

- [ ] **Step 6: Commit**

Commit: `feat(currency): add deterministic historical rate provider`

### Task 3: Persist append-only normalization snapshots and coordinate normalization

**Files:**
- Create: `backend/src/ExpenseTracker.Application/Transactions/TransactionNormalization.cs`
- Create: `backend/src/ExpenseTracker.Application/Transactions/ITransactionNormalizationRepository.cs`
- Create: `backend/src/ExpenseTracker.Application/Transactions/TransactionNormalizationService.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Ledger/TransactionNormalizationDocument.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Ledger/MongoTransactionNormalizationRepository.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/Persistence/Ledger/LedgerIndexes.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/DependencyInjection.cs`
- Modify: `backend/tests/ExpenseTracker.UnitTests/TestUtilities/InMemoryLedgerRepositories.cs`
- Test: `backend/tests/ExpenseTracker.UnitTests/Ledger/TransactionNormalizationServiceTests.cs`
- Test: `backend/tests/ExpenseTracker.IntegrationTests/TransactionNormalizationMongoTests.cs`

**Interfaces:**
- Consumes: Task 1 conversion/provider/cache contracts and existing `UserIdentity`, transaction repository, and profile repository.
- Produces: `NormalizeAsync(UserIdentity owner, Guid transactionId, Guid operationId, CancellationToken)`.
- Produces: `RecalculatePageAsync(UserIdentity owner, Guid operationId, string? cursor, int limit, CancellationToken)` returning bounded outcome counts and continuation cursor.
- Produces: current snapshot selection by exact owner, transaction ID, transaction version, and requested home currency.

- [ ] **Step 1: Write failing Application service tests**

Cover cache hit/miss, same-currency bypass, unavailable persistence, append-only recalculation, profile basis change, transaction-version mismatch, transaction update race, provider failure, cancellation, owner isolation, and zero partial writes on invalid input.

- [ ] **Step 2: Write failing Mongo integration tests**

Cover append/restart persistence, exact owner keys, unique `(owner, operationId, transactionId, transactionVersion, targetCurrency)` replay, concurrent retries, current selection, and preservation after transaction edit/delete.

- [ ] **Step 3: Run focused tests and confirm RED**

Expected: FAIL because snapshot contracts and repository do not exist.

- [ ] **Step 4: Implement normalization orchestration and Mongo persistence**

Persist unavailable attempts; never mutate older snapshots. Re-read/compare transaction version before exposing a new snapshot. Keep provider failure separate from ledger-write success.

- [ ] **Step 5: Run focused, full backend, and live Mongo tests**

Run: `dotnet build backend/ExpenseTracker.sln`, `dotnet test backend/ExpenseTracker.sln`, plus opt-in live Mongo normalization tests.

Expected: PASS.

- [ ] **Step 6: Commit**

Commit: `feat(currency): persist normalization provenance`

### Task 4: Expose authenticated normalization and recalculation contracts

**Files:**
- Modify: `backend/src/ExpenseTracker.Api/Contracts/TransactionContracts.cs`
- Modify: `backend/src/ExpenseTracker.Api/Endpoints/TransactionEndpoints.cs`
- Modify: `backend/src/ExpenseTracker.Application/Transactions/TransactionQueries.cs`
- Modify: `backend/src/ExpenseTracker.Application/Transactions/TransactionService.cs`
- Modify: `frontend/src/lib/api/generated/schema.d.ts` (generator output only)
- Test: `backend/tests/ExpenseTracker.IntegrationTests/TransactionTests.cs`
- Test: `backend/tests/ExpenseTracker.IntegrationTests/TransactionNormalizationTests.cs`

**Interfaces:**
- Consumes: Task 3 normalization service and current snapshot query.
- Produces: normalization fields nested in transaction responses.
- Produces: `POST /api/transactions/normalizations/recalculate` with required operation UUID, optional opaque cursor, and bounded `limit`.
- Produces: response counts (`available`, `sameCurrency`, `stale`, `unavailable`, `failed`) plus nullable `nextCursor`.

- [ ] **Step 1: Write failing HTTP contract tests**

Cover owner-only list/read, every status representation, basis changed, current transaction version, validation, unknown JSON properties, anonymous/expired token, cross-user IDs, operation replay, bounded limit, continuation, partial failure, and cancellation.

- [ ] **Step 2: Run focused API tests and confirm RED**

Expected: FAIL because the response/endpoint contract is absent.

- [ ] **Step 3: Implement endpoints, DTO mapping, validation, and rate limits**

Do not accept owner identifiers or raw provider selection from the client. Keep original transaction readable for every normalization state.

- [ ] **Step 4: Regenerate and verify the TypeScript contract**

Run: `npm --prefix frontend run api:generate`, then `npm --prefix frontend run api:check`.

Expected: generated file is current and the check passes.

- [ ] **Step 5: Run complete backend verification**

Run: backend format, build, unit, integration, and live Mongo suites.

Expected: PASS.

- [ ] **Step 6: Commit**

Commit: `feat(api): expose transaction normalization provenance`

### Task 5: Add fail-closed local demo seeding

**Files:**
- Create: `backend/src/ExpenseTracker.Application/DemoData/IDemoDataSeeder.cs`
- Create: `backend/src/ExpenseTracker.Application/DemoData/DemoDataSeeder.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Ledger/DemoSeedMarkerDocument.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/Ledger/MongoDemoSeedRepository.cs`
- Modify: `backend/src/ExpenseTracker.Application/Profiles/UserProfileService.cs`
- Modify: `backend/src/ExpenseTracker.Api/Program.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/DependencyInjection.cs`
- Modify: `backend/src/ExpenseTracker.AppHost/AppHost.cs`
- Modify: `compose.yaml`
- Modify: `docs/configuration.md`
- Test: `backend/tests/ExpenseTracker.UnitTests/DemoData/DemoDataSeederTests.cs`
- Test: `backend/tests/ExpenseTracker.IntegrationTests/DemoDataConfigurationTests.cs`
- Test: `platform/tests/test_compose_contract.py`

**Interfaces:**
- Consumes: existing profile/account/category/transaction services and Task 3 normalization service.
- Produces: `EnsureSeededAsync(UserIdentity owner, CancellationToken)` keyed by exact owner plus seed data-set version.

- [ ] **Step 1: Write failing environment/configuration tests**

Assert Development/Test plus private enable flag seeds once; Production, missing flag, and public frontend variables never seed. Assert production startup rejects an attempted enable.

- [ ] **Step 2: Write failing idempotency and ownership tests**

Assert repeat/profile-bootstrap concurrency creates one synthetic ledger per exact owner/version and never changes an existing real ledger.

- [ ] **Step 3: Run focused tests and confirm RED**

Expected: FAIL because demo seeding is absent.

- [ ] **Step 4: Implement synthetic seed service, marker persistence, and local orchestration settings**

Use clearly synthetic names/amounts and fixture-covered dates. Do not create a production endpoint or browser-visible toggle.

- [ ] **Step 5: Run backend and platform contract verification**

Expected: PASS with no rendered secret or public demo flag.

- [ ] **Step 6: Commit**

Commit: `feat(dev): seed deterministic cross-border demo ledger`

### Task 6: Build the responsive normalization and provenance UI

**Files:**
- Modify: `frontend/src/features/transactions/types.ts`
- Modify: `frontend/src/features/transactions/adapter.ts`
- Create: `frontend/src/features/transactions/normalization-status.tsx`
- Create: `frontend/src/features/transactions/conversion-provenance.tsx`
- Create: `frontend/src/features/transactions/recalculation-panel.tsx`
- Modify: `frontend/src/features/transactions/transaction-list.tsx`
- Modify: `frontend/src/features/transactions/transaction-workspace.tsx`
- Modify: `frontend/src/components/ui/financial-amount.tsx`
- Test: corresponding `*.test.tsx` and `adapter.test.ts`
- Modify: `frontend/e2e/ledger-fixture.ts`
- Modify: `frontend/e2e/ledger.spec.ts`

**Interfaces:**
- Consumes: Task 4 generated normalization/recalculation contracts only through the shared client.
- Produces: accessible original/normalized presentation, provenance disclosure, basis-change warning, and confirmed resumable recalculation.

- [ ] **Step 1: Read the repository-pinned Next.js guidance relevant to changed client components**

Use `frontend/node_modules/next/dist/docs/` after dependency installation; record no framework behavior from memory when repository docs differ.

- [ ] **Step 2: Write failing adapter/component tests**

Cover decimal-string preservation; available, same-currency, stale, unavailable, basis-changed, loading, and failure displays; accessible provenance labels; confirmation; partial counts; cursor resume; 401; ambiguous request recovery; and compact/wide layouts.

- [ ] **Step 3: Run focused tests and confirm RED**

Run: `npm --prefix frontend test -- --run` with the changed transaction/UI test files.

Expected: FAIL because components and adapter methods do not exist.

- [ ] **Step 4: Implement adapters and focused components**

Keep business calculations on the API. Use text/icons as well as color. Original values remain visible in every state.

- [ ] **Step 5: Extend synthetic browser fixtures and responsive E2E tests**

Assert 320, 390, 768, 1024, 1440, and 1920 layouts, keyboard operation, 200% text zoom, provenance disclosure, unavailable originals, basis-change confirmation, and partial resume.

- [ ] **Step 6: Run full frontend verification**

Run: API check, format, lint, typecheck, all unit tests, production build, standalone packaging, and Playwright.

Expected: PASS.

- [ ] **Step 7: Commit**

Commit: `feat(web): review normalized ledger provenance`

### Task 7: Complete durable documentation and independent release gates

**Files:**
- Modify: `README.md`
- Modify: `backend/README.md`
- Modify: `docs/architecture.md`
- Modify: `docs/configuration.md`
- Modify: `docs/development.md`
- Create: `docs/runbooks/currency-normalization.md`
- Modify: `.github/workflows/backend-ci.yml`
- Modify: `.github/workflows/frontend-ci.yml`
- Modify: `.github/workflows/platform-ci.yml` only if an existing gate does not already execute the required deterministic/live-Mongo coverage.

**Interfaces:**
- Consumes: completed behavior from Tasks 1–6.
- Produces: reproducible setup/operations guidance and CI evidence; no new product behavior.

- [ ] **Step 1: Document contracts, fixture limits, provenance, recalculation, demo activation, telemetry, and live-provider deferral**

Commands and configuration names must match committed code. Clearly distinguish deterministic data from real market data.

- [ ] **Step 2: Add only missing CI coverage**

Ensure generated contracts, full backend/frontend suites, live Mongo normalization tests, production demo rejection, browser matrix, and container/platform checks execute on relevant paths.

- [ ] **Step 3: Run complete repository verification from a clean tree**

Run backend format/build/tests including opt-in live Mongo; frontend API/format/lint/type/test/build/package/E2E; platform contract and Compose smoke gates. Confirm `git diff --check` and no untracked generated artifacts.

Expected: all required checks pass or a documented external/manual acceptance remains explicitly bounded.

- [ ] **Step 4: Request independent reviews**

Use fresh reviewers for requirements, code quality, security/privacy, accessibility, and whole-branch integration. Codex Security review must cover owner isolation, provider validation, cache poisoning, secret handling, demo fail-closed behavior, and telemetry redaction. Fix/rebut every actionable finding and re-run affected verification.

- [ ] **Step 5: Reconcile GitHub tracking and prepare the PR**

Update #23 and #22 acceptance evidence, create a PR to `develop`, request GitHub Codex review, and follow the repository's maximum-three-round review/fix/re-review workflow. Only the owner may approve or merge.

- [ ] **Step 6: Commit**

Commit: `docs: complete Sprint 3 normalization guidance`

