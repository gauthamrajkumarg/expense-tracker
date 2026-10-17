# Sprint 3 Historical Currency Normalization Design

**Status:** Proposed  
**Date:** 2026-10-17  
**Stories:** #23, #22  
**Depends on:** #8, #19

## Intent

Sprint 3 makes the cross-border ledger demonstrable without depending on a live market-data service. A signed-in developer can use a responsive ledger populated with synthetic accounts, transactions, and deterministic historical rates, inspect original and home-currency values side by side, and verify exactly how each conversion was produced.

The design must protect the product's central trust claim: original financial values never change, a missing historical rate never falls back to today's rate, and changing home currency never silently rewrites history. Live provider integration is deliberately deferred until this deterministic workflow is accepted.

## Scope

### In scope

- Decimal-safe historical conversion rules for supported ISO 4217 currencies.
- Application interfaces for historical rate retrieval and caching.
- A deterministic local/test rate provider with version-controlled fixtures.
- A durable MongoDB rate cache keyed by provider, source currency, target currency, and effective date.
- Append-only transaction-normalization snapshots with complete provenance.
- Explicit, owner-scoped recalculation after a home-currency change.
- Authenticated API contracts and generated TypeScript definitions.
- Responsive, accessible original-versus-normalized ledger presentation.
- Local-only, idempotent synthetic demo data.
- OpenTelemetry signals that contain no personal financial content.

### Deferred

- Live external rate providers, provider credentials, and Internet-dependent tests.
- Redis as a distributed rate-cache tier. Redis is reconsidered with live integration when multiple API replicas or provider quotas create a measured need.
- Dashboard aggregation, budgets, imports, forecasts, advice, transfers, and speculative multi-provider failover.

## Architectural decisions

### Preserve originals and append normalization snapshots

`FinancialTransaction` remains the source of truth for the account-linked original amount and currency. Normalization does not alter that document.

Each conversion produces an append-only `TransactionNormalizationSnapshot` containing:

- snapshot ID and owned transaction ID;
- exact owner issuer and subject;
- transaction version used as input;
- original amount and currency;
- normalized amount and home currency;
- rate expressed as **target-currency units per one source-currency unit**;
- provider and fixture/data-set version;
- provider effective date and optional effective timestamp;
- retrieval timestamp;
- rounding rule and resulting scale;
- status: `available`, `same_currency`, `stale`, or `unavailable`;
- a bounded reason code for non-available results.

Successful recalculation appends a snapshot; it never mutates or deletes an earlier one. Ordinary ledger reads expose the newest snapshot for the transaction's current version. If the profile home currency differs from that snapshot, the API returns it with `basisChanged=true` until the user explicitly recalculates. This makes the old basis visible without presenting it as current.

An unavailable result is also persisted. It contains the original values and provenance attempt but no invented normalized amount or rate.

### Application boundaries

Domain owns decimal-safe money, currency, conversion direction, and rounding invariants without referencing MongoDB, HTTP, or a provider SDK.

Application owns these contracts:

- `IHistoricalExchangeRateProvider` returns a typed available, stale, or unavailable result for a source/target/effective-date request.
- `IExchangeRateCache` loads and stores provider results by canonical key.
- `ITransactionNormalizationRepository` appends snapshots and returns the current snapshot for owned transactions.
- `TransactionNormalizationService` coordinates cache lookup, provider lookup, conversion, persistence, ownership, and explicit recalculation.

Infrastructure implements MongoDB cache/snapshot repositories and the deterministic provider. API remains the composition and transport boundary. Frontend accesses normalization only through the generated OpenAPI client.

### Rate and rounding rules

- Same-currency conversion is rate `1`, status `same_currency`, and never calls the provider.
- Direct fixture rates are preferred. An inverse may be derived only from an available opposite pair for the same provider and effective date; provenance records that derivation.
- Cross-rate triangulation is not part of this sprint.
- Rates and amounts travel through HTTP as invariant decimal strings.
- Multiplication uses exact decimal arithmetic. Only the final normalized amount is rounded once using midpoint-to-even and the target currency's committed ISO minor-unit metadata.
- The supported active-currency list and minor-unit table are deterministic repository data. Unsupported or non-active codes fail validation.
- Calendar dates are interpreted as transaction-local dates. No UTC conversion is used to choose another rate date.
- A missing date is unavailable. The system never substitutes a current or nearest date silently.

## Deterministic provider and cache

Version-controlled fixtures contain representative direct, inverse, same-currency, stale, and unavailable cases across date boundaries. Fixture records are synthetic and contain no copied customer or production data.

The provider exposes a stable provider name and data-set version. The cache key is:

`provider + dataSetVersion + sourceCurrency + targetCurrency + effectiveDate`

MongoDB enforces a unique simple-collation index on that key. Cache entries store the typed provider result and retrieval time. Deterministic fixture entries do not expire during a running release, but a changed data-set version creates new keys instead of overwriting provenance. The future live adapter will add an explicit freshness/retention policy without changing Application contracts.

Concurrent misses may perform duplicate reads, but unique upsert semantics must converge on one equivalent cache entry. Provider failures are not cached as available values. Negative caching, if implemented, is short, explicit, and covered by tests.

## Normalization flows

### Transaction creation and update

Transaction creation remains authoritative even when normalization is unavailable. After a successful ledger write, normalization runs as a separately observable step. A normalization failure cannot roll back or hide the original transaction.

Updates that change amount, currency-bearing account, or occurrence date require a new snapshot for the new transaction version. Until it is available, the original remains readable with an unavailable or pending normalization state. A snapshot for an older transaction version is retained for audit but not presented as current.

### Ledger read

The paginated ledger response returns original fields plus an optional normalization view:

- normalized amount/currency;
- rate and direction;
- provider/data-set version;
- effective and retrieval timestamps;
- status and bounded reason;
- `basisChanged` and `transactionVersionCurrent` indicators.

Existing owner, filter, and deterministic cursor rules remain authoritative. Snapshot lookup is scoped by exact authenticated owner plus transaction ID; a transaction ID alone never authorizes access.

### Home-currency change and recalculation

Changing profile home currency does not rewrite snapshots. The UI explains that existing normalized values retain their prior basis and offers an explicit recalculation action.

Recalculation is an authenticated, owner-scoped command with an idempotency operation UUID. It processes a bounded page/batch and returns counts for available, same-currency, stale, unavailable, and failed items plus a continuation token when more work remains. Repeating the same operation is safe. Partial failure preserves successful snapshots and original transactions and can be resumed without duplicating a snapshot for the same operation, transaction version, and target currency.

## Local demo data

Demo data is available only when both conditions are true:

1. the API environment is `Development` or an automated-test environment; and
2. the private `DemoData:Enabled` setting is explicitly true.

When enabled, an idempotent Application service seeds the authenticated local user's ledger on profile bootstrap. It creates fixed synthetic accounts, categories, transactions, and normalization cases only when the seed marker for that exact owner and data-set version is absent. It never runs in production, never uses real names or financial values, and cannot be enabled through a public browser variable.

The UI has no production-visible demo switch. Local developers can disable seeding and use the ordinary empty/onboarding flow.

## Responsive UI

The transaction workspace remains the primary surface.

- Wide layouts show original and normalized amounts as separate labelled values rather than an ambiguous combined total.
- Compact layouts place the normalized value and status beneath the original amount.
- Provenance details disclose rate, direction, effective date, source, data-set version, retrieval time, rounding basis, and status.
- `stale`, `unavailable`, `basis changed`, and `failed` use text and iconography in addition to color.
- Unavailable normalization never hides or disables the original transaction.
- Home-currency changes show an explanatory recalculation panel with explicit confirmation, progress, partial-result counts, retry/resume, and keyboard-operable controls.
- Loading, empty, mixed-status, and failure states work from 320 to 1920 CSS pixels and at 200% text zoom.

## Failure and security behavior

- Provider timeouts and failures yield bounded unavailable/failure categories; raw provider bodies are not returned or logged.
- No automatic retry occurs in the deterministic provider. The future live adapter owns bounded retry/backoff and circuit-breaker policy.
- Telemetry records provider name, outcome, cache hit/miss, duration bucket, and currency-pair classification only. It excludes owner identifiers, transaction IDs, amounts, notes, merchants, and raw response bodies.
- Cache and snapshot documents use exact owner and canonical-key indexes. Cross-user reads return the same not-found behavior as missing resources.
- Demo seeding is fail-closed outside allowed environments and receives an automated production-configuration rejection test.
- MCPs and Codex plugins are development reviewers only. They receive no personal financial data and are not runtime dependencies.

Codex Security should review the threat model, authorization boundaries, secret handling, provider validation, cache poisoning risks, and telemetry redaction before PR readiness. Redis guidance may inform the future distributed cache; it does not justify adding Redis to this sprint's rate path.

## Testing strategy

### Domain and Application

- Direct, inverse, and same-currency conversion.
- Exact multiplication, target minor units, midpoint-to-even rounding, large values, and unsupported currencies.
- Effective-date boundaries with no silent nearest/current fallback.
- Cache hit/miss, canonical pair keys, data-set versioning, concurrency, stale, unavailable, and provider failure.
- Snapshot append/current-selection behavior across transaction updates and home-currency changes.
- Idempotent bounded recalculation, continuation, partial failure, and resume.
- Exact issuer/subject ownership and cross-user denial.

### Infrastructure and API

- MongoDB unique indexes, owner filters, concurrent cache upserts, append-only snapshots, and restart persistence.
- Authenticated contracts for ledger normalization and recalculation.
- Validation, Problem Details, idempotency, cancellation, and generated OpenAPI compatibility.
- Telemetry allowlist verification with no personal financial content.
- Demo seeding idempotency and production fail-closed behavior.

### Frontend

- Generated-client adapter behavior and decimal-string preservation.
- Original/normalized/provenance rendering for every status.
- Basis-change explanation and explicit recalculation confirmation.
- Partial progress, retry/resume, authorization expiry, and failure states.
- Keyboard, screen-reader semantics, 200% zoom, and responsive browser coverage at the established viewport matrix.

No deterministic test depends on Internet access, a live market service, or real financial data.

## Delivery sequence

1. Money/rate rules, fixture corpus, provider/cache interfaces, and deterministic provider (#23).
2. MongoDB rate cache, normalization snapshots, service orchestration, telemetry, and live persistence tests (#23).
3. Authenticated ledger/recalculation contracts and generated TypeScript client (#22).
4. Local-only idempotent demo seeding (#22).
5. Responsive ledger normalization/provenance UI and explicit recalculation flow (#22).
6. Independent security, accessibility, contract, and whole-branch review before owner handoff.

## Acceptance boundary

Sprint 3 is complete when a fresh local/test environment can produce a fully usable synthetic cross-border ledger, every displayed normalized value is reproducible from persisted provenance, missing data remains explicit, a home-currency change requires confirmed recalculation, all data access is owner-scoped, and the complete deterministic suite passes without a live exchange-rate provider.

