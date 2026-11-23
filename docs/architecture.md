# Architecture specification

## Purpose

Expense Tracker is a modular monolith for privacy-first cross-border personal finance. The first release prioritizes a simple deployment model, explicit module boundaries, and the ability to evolve without introducing distributed-system complexity.

## System context

```text
Browser
  │ HTTPS / JSON
  ▼
Next.js + TypeScript web application
  │ REST API
  ▼
ASP.NET Core Web API
  │ MongoDB driver
  ▼
MongoDB
```

The browser never connects directly to MongoDB. The API owns authentication, authorization, validation, business rules, and persistence.

## Repository structure

```text
.
├── backend/
│   ├── src/
│   │   ├── ExpenseTracker.Api/
│   │   ├── ExpenseTracker.Application/
│   │   ├── ExpenseTracker.Domain/
│   │   └── ExpenseTracker.Infrastructure/
│   └── tests/
│       ├── ExpenseTracker.UnitTests/
│       └── ExpenseTracker.IntegrationTests/
├── frontend/
│   ├── src/
│   │   ├── app/
│   │   ├── components/
│   │   ├── features/
│   │   ├── lib/
│   │   └── types/
│   └── tests/
├── docs/
│   └── decisions/
└── .github/
```

## Backend boundaries

### ExpenseTracker.Api

HTTP boundary and composition root.

Responsibilities:

- configure dependency injection and middleware
- expose REST endpoints and OpenAPI
- authenticate requests and enforce authorization
- translate application results into HTTP responses
- validate required configuration during startup

It may reference Application and Infrastructure. It must not contain persistence or domain rules.

### ExpenseTracker.Application

Use cases and application contracts.

Responsibilities:

- coordinate commands and queries
- define repository/service interfaces
- validate use-case input
- map domain results to application DTOs

It may reference Domain. It must not depend on ASP.NET Core, MongoDB, or other infrastructure concerns.

### ExpenseTracker.Domain

Core business model and rules.

Responsibilities:

- entities and value objects
- domain invariants
- domain-specific calculations

It has no project dependency on the other backend layers.

### ExpenseTracker.Infrastructure

External system implementations.

Responsibilities:

- MongoDB collections, mappings, and repositories
- OIDC, exchange-rate, and telemetry adapters
- clock or other platform integrations

It may reference Application and Domain. API selects and registers its implementations.

### Tests

- Unit tests exercise Domain and Application behavior without external services.
- Integration tests exercise API, configuration, authorization, and MongoDB integration using isolated test infrastructure.

## Frontend boundaries

### app

Application bootstrap, providers, routing, layouts, and global styles.

### features

Business capabilities grouped by domain, for example `auth`, `categories`, `transactions`, `dashboard`, `budgets`, and `exports`. A feature owns its screens, hooks, generated-client use cases, and feature-specific components.

### components

Reusable presentation components that are not tied to one business feature.

### lib

Shared infrastructure such as the HTTP client, configuration loader, date/currency formatting, and generic utilities.

### types

Cross-feature TypeScript types. Feature-only types remain inside their feature.

### tests

Cross-feature test setup and end-to-end or integration test support. Unit tests may live next to the source they cover.

## Dependency rules

```text
API ───────► Application ───────► Domain
 │                 ▲                ▲
 └──► Infrastructure ───────────────┘
```

- Domain must remain independent.
- Application depends only on Domain abstractions and models.
- Infrastructure implements contracts defined by Application.
- API is the composition root.
- Frontend features access the backend only through the generated shared TypeScript client; components do not call endpoints directly.
- No client input or token claim is trusted without server-side validation.

## API conventions

- Base path: `/api`
- JSON request and response bodies
- Resource-oriented routes
- Standard HTTP status codes
- Problem Details responses for errors
- UTC timestamps at system boundaries
- OpenAPI enabled in development
- `/health` endpoint for local and deployment health checks

API versioning is deferred until a breaking public contract exists.

### Generated frontend contract

ASP.NET Core OpenAPI at the API boundary is the sole authority for routes, request and response schemas, and status codes. Explicit generation creates temporary OpenAPI JSON and commits the generator-owned TypeScript definitions at `frontend/src/lib/api/generated/schema.d.ts`. Ordinary backend builds do not regenerate or rewrite this file.

The shared `openapi-fetch` transport is `frontend/src/lib/api/client.ts`. It uses `baseUrl: ""` because generated paths already include the `/api` prefix. Thus `GET /api/status` makes a same-origin browser request to `/api/status`, which the Next.js proxy forwards without path rewriting. The private upstream `API_BASE_URL` stays on the server. Frontend features use this client or adapters built on it; handwritten transport DTOs and raw fetch calls to feature endpoints would split the HTTP contract. Presentation view models may remain local when they differ from transport shapes.

Backend contract changes and regenerated definitions belong in the same pull request. `api:generate` updates the committed file and CI runs non-mutating `api:check` to reject stale output. See [development.md](development.md#generated-api-contract) for commands and failure handling.

## Data ownership

MongoDB is the expense-domain system of record. PostgreSQL is owned by Keycloak for identities/credentials/clients; Redis holds encrypted web sessions. Collections are owned by the backend and are not accessed directly by the frontend.

Implemented ledger collections include:

- user-owned expense profiles (no passwords or identity-provider credentials)
- bank/cash financial accounts
- categories
- transactions
- historical exchange-rate cache entries, transaction normalization snapshots, pinned recalculation operations and continuations
- exact-owner, versioned synthetic demo markers when privately enabled

### Financial ledger and its write boundary

The implemented ledger owns user profiles, bank/cash accounts, categories, account-linked transactions and historical normalization snapshots. Budgets, imports and recurring analysis remain future capabilities. Each repository read/write takes the authenticated `UserIdentity` `(issuer, subject)`; owner filters accompany resource IDs. System default categories are shared read-only references. Personal categories and accounts must be owned and compatible with the transaction type and currency. Archived references are retained for history but unavailable for new writes.

Domain value objects enforce positive transaction amounts, supported currencies and calendar dates. Transport money remains invariant decimal strings; display does not use floating-point arithmetic. An account determines transaction currency. Home currency does not convert balances, and the workspace does not sum different currencies. Updates/deletes carry expected versions and return conflict responses rather than silently overwriting concurrent changes. Deletion is soft; listing uses bounded stable cursor pagination.

Merchant is a first-class optional transaction field distinct from note. Persistence retains both display text and normalized merchant/note search keys. The bounded `query` list filter (at most 100 characters, no control characters) performs literal normalized merchant/note matching, not user-supplied regular expressions, within the authenticated owner's live transactions. It composes with the existing date/reference/type filters and cursor. Search/filter state is serialized in the URL, and changing it resets pagination. Historical labels and filters include archived references; new-entry selectors include only active references, and the server independently enforces that rule.

The authoritative `GET /api/transactions/summary` query reads all of the owner's non-deleted ledger entries and accounts in a MongoDB snapshot, independent of the loaded history page or its filters. Each account/currency has separate income, expense and available values; available is opening balance plus income minus expense. Archived accounts remain visible. There is no converted or mixed-currency grand total, and available is not a future-commitment or safe-to-spend calculation. Successful mutations and ambiguous-create reconciliation refresh these summaries.

After onboarding, users can update profile display name/home currency and rename or archive accounts using the existing versioned endpoints. Account currency and opening balance remain immutable. Historical transactions may retain and save against their unchanged archived account/category references, while creating with or switching to an archived reference remains invalid. Conflict recovery requires reloading the latest version and another explicit save. The transaction editor preserves dirty user fields while adopting all untouched latest fields, shows the latest server record and overlapping conflicts, and never silently overwrites unseen changes to untouched fields.

`TransactionService` is the authoritative transaction command path. The ordinary create/update/delete endpoints use that service and the ledger write coordinator. The frontend manual editor and Quick Entry preview share `TransactionForm` and the generated-client transaction adapter. Interpretation never calls creation or persists a prediction. Explicit confirmation sends an ordinary create request with a required client-generated nonempty `operationId` UUID; all normal ownership, reference, money and concurrency validation applies again. An explicit new submission gets a fresh UUID, so identical legitimate transactions are allowed.

`MongoLedgerWriteCoordinator` uses MongoDB sessions/transactions with snapshot reads and majority writes. Reference guards, mutable reference changes and transaction mutations must participate in this boundary to prevent stale or archived reference races. Account and personal-category guards use owner-scoped conflict-marker writes; immutable shared system categories remain read-only and therefore do not create cross-owner write contention. Definite transient transaction conflicts become `409` responses. Transaction creation and an immutable `transactionCreateReceipts` receipt commit atomically. The receipt is uniquely indexed by the exact authenticated issuer, subject, and operation UUID using simple collation and has no TTL. It stores a canonical fixed-field-order request SHA-256 fingerprint (including verbatim text fields) and the original result snapshot, with create timestamps aligned to MongoDB millisecond precision. A matching replay returns that original result and ID even after edits, soft deletion, reference archival, or application restart. Reusing the key with different content returns `409`. The service reconciles duplicate-key aborts and uncertain commit results through a primary/majority receipt read only after the write coordinator has unwound; absence of a receipt propagates the failure and never triggers an unkeyed create. The existing scoped transaction repository owns receipt operations through the same coordinator/session; no separate DI lifetime or background cleanup is introduced. Production MongoDB must support transactions (replica set or compatible sharded deployment); local Aspire/Compose bootstrap the single-node `rs0`. A standalone server cannot satisfy the ledger contract. Integration tests opt into an isolated replica-set fixture through `LEDGER_LIVE_TESTS=1` and `LEDGER_MONGO_CONNECTION_STRING`.

For a web create, `TransactionForm` retains one operation UUID and freezes the actual submitted payload, including Quick Entry edits, in profile-scoped browser session storage before sending. An ambiguous result closes the editor and keeps both Add transaction and Quick Entry blocked. The workspace restores pending recovery after reload, displays the submitted values, and offers only **Retry same save**, which sends that exact keyed POST. It unlocks creation and refreshes summaries/references only after the authoritative keyed success response. A failed retry or conflict retains the block; there is no history-scan acknowledgment or empty-list escape. Storage must be available before an initial create is sent. Recovery is scoped to the authenticated profile and the browser tab session; the server receipt is durable independently of browser storage. A closed tab, cleared browser storage, or another device cannot reconstruct a lost client request automatically.

### Quick Entry interpretation and privacy

The authenticated, separately rate-limited `POST /api/transactions/interpret` uses `ITransactionDraftInterpreter`. The current implementation parses one conservative deterministic line: optional type/currency/positive amount, merchant, date and exact account/category clauses, including standalone partial clauses. ISO dates are always supported; explicit locale context enables documented grouping/date formats, and supplied user-local date context enables today/yesterday. Missing or ambiguous fields remain unresolved unless a documented default, consistent merchant history, or deterministic rule supplies a labeled suggestion. Preferred account/home-currency defaults are low confidence; history/keyword/single-account/relative-date suggestions are medium confidence and carry warnings. These labels describe provenance, not calibrated probabilities, and every draft requires review. Unsupported input requires manual completion; narrowly formed transfers and splits retain only a safely recognized amount and currency. See [supported grammar and limits](quick-entry.md).

Ledger summaries stream the owner-scoped live amount projection from MongoDB and accumulate per-account directional totals with arbitrary-precision decimal arithmetic in the application. This avoids both .NET `decimal` overflow and MongoDB Decimal128's non-finite aggregate result while keeping memory proportional to the number of accounts rather than the number of transactions. A future high-volume phase can replace the scan with transactionally maintained materialized totals without changing the public summary contract.

Raw source text lives in browser component memory and the bounded request body, not browser storage or a training collection. An owner/normalized-merchant/date index supports a bounded exact merchant history lookup; notes never provide merchant identity. Raw input, search text, notes, merchants, amounts, predictions, credentials and tokens must never enter logs, telemetry or error bodies. The same-origin proxy preserves only bounded, allowlisted public Problem Details fields and validation messages, drops extensions/internal details, and replaces upstream server failures with generic errors. This lets field errors reach the corresponding form/filter controls without exposing upstream exception or financial data. Cancellation and safe generic failures preserve this boundary. No hosted AI or subscription dependency is introduced.

The interpreter interface is the future local-model seam: a later implementation could prepare the same review-required draft behind that interface after a separate design and privacy evaluation. It must preserve owner scoping, uncertainty, cancellation and the ordinary confirmed write path; no model bypass or model runtime exists in this MVP.

### Responsive product conventions

`ProductShell` provides semantic header/main/navigation and a skip link. Below 64rem, primary navigation is fixed at the bottom, transaction history uses cards and the editor occupies a full sheet. On these layouts at heights no greater than 30rem, navigation follows the content in normal flow to avoid obscuring controls during reflow/text scaling. At 64rem and above, navigation uses a sidebar, history uses a fixed-layout table and the editor uses a 36rem side sheet. Below 48rem, filters open in a labeled modal sheet with trapped/restored focus, Escape and an explicit close action; wider layouts retain inline filters. Cards/table expose the same date, account, category, type, amount, merchant, note and edit/delete actions. Long content wraps, controls preserve at least 44px targets, focus is visible, dialogs trap/restore focus and Escape dismisses idle overlays. Reduced motion disables button transitions and smooth scrolling. Financial meaning includes currency and income/expense text, not color alone.

The Playwright gate runs the production standalone app with synthetic interception at the generated-client HTTP boundary. It checks six supported widths, 1280px-at-400%-equivalent and 200%-equivalent reflow viewports, text scaling, keyboard flows and automated WCAG checks. This complements backend isolation/concurrency tests and real provider smoke rather than replacing them.

Every user-owned record uses the immutable authenticated `(issuer, subject)` identity. Email and username are not ownership keys. Repository queries must scope by that identity so object identifiers alone never grant access. The browser uses an opaque HttpOnly cookie; its server-only BFF attaches a validated bearer to the protected API. Expo uses a public client with system-browser S256 PKCE and refresh-only SecureStore. Global logout revokes Keycloak before indexed Redis sessions; issued access tokens remain valid until natural expiry, capped at 15 minutes.

### Historical normalization

Normalization is an Application use case behind exchange-rate provider/cache and snapshot-repository interfaces. It reads the original transaction and the owner's home currency, then appends a separate MongoDB snapshot; it never changes the source transaction. Rates mean target-currency units per one source-currency unit. Decimal strings, the supported-currency minor-unit map, and one midpoint-to-even rounding step avoid browser floating-point conversion. Snapshots retain the original and normalized amounts, rate, provider, data-set version, effective date and optional timestamp, retrieval/creation times, derivation, status, reason, and rounding rule.

Development and test environments register the validated `v1` deterministic fixture provider. Exact date and currency-pair lookup may derive an inverse available rate, but never selects a nearby or current date. The Mongo rate cache keys provider, data-set version, pair and date; unavailable provider results are not cached. Production and other environments register an unavailable provider, with no live market request or Redis rate cache. A future live adapter needs a separate design for credentials, timeout, retry/backoff and circuit policy. The current boundary handles cancellation and provider failure without changing the original ledger.

Each snapshot and recalculation operation is keyed to the exact authenticated issuer and subject. An operation UUID pins the target home currency; opaque continuations identify saved page positions. Replaying a page uses the same UUID and incoming cursor, so an interrupted client can recover without duplicating snapshots. A version-gated current read excludes snapshots for an edited or deleted transaction. When the user's home currency changes, the latest current-version snapshot can remain visible with `basisChanged=true` until explicit recalculation. The API returns original transactions even when normalization is unavailable or its best-effort write fails. See the [runbook](runbooks/currency-normalization.md) for HTTP and operational details.

## Configuration

Backend settings use ASP.NET Core hierarchical keys:

- `MongoDb:ConnectionString`
- `MongoDb:DatabaseName`

The browser uses the same-origin relative `/api` path, which the Next.js server proxies to the API. No environment-specific API origin is exposed through a `NEXT_PUBLIC_` variable. The server requires a validated `API_BASE_URL` at runtime; Aspire and Compose supply it to the server process. Image builds do not need this setting.

Required server configuration must be validated at startup. Secrets and server-only values must not be shipped to the browser or committed to Git. See [configuration.md](configuration.md).

## Security baseline

- delegate credentials and identity lifecycle to the approved OIDC provider; do not store passwords or issue custom identity tokens
- never log credentials, authentication tokens, or connection strings
- enforce authorization on every user-owned resource
- validate request bodies and route/query parameters
- configure CORS with explicit development and deployment origins
- return safe errors without internal stack traces outside development

## Observability

OpenTelemetry exports bounded authentication duration/category without tokens, cookies, callback parameters, credentials, email, raw subjects or provider bodies. API `/alive` and web `/health/live` are dependency-independent; API `/health` checks MongoDB plus exact provider metadata/JWKS and web `/health/ready` checks Redis plus OIDC. Fresh checks fail closed with safe 503 responses and five-second authentication deadlines. Ordinary API token validation remains independent of Redis. Collector failure does not gate readiness. See the [authentication operating guide](runbooks/authentication.md) for orchestration, persistence, recovery and remaining physical-device acceptance.

## Evolution rules

Use an architecture decision record in `docs/decisions/` when a change:

- introduces a new external service or datastore
- changes authentication or authorization strategy
- changes the dependency direction above
- creates a new deployable component
- adopts a convention affecting multiple features

This specification is intentionally small. New layers or services require a demonstrated need rather than anticipated complexity.

## Statement import boundary

Domain `Imports` owns bounded UTF-8 CSV parsing, explicit mapping conventions and versioned source identities. Application `Imports` owns preparation, immutable frozen commands, confirmation/retry and execution ports. Infrastructure implements private Mongo storage, owner quotas, transactional duplicate claims, lease fencing and hosted workers; API owns authenticated transport and limits. The web import feature consumes the generated client through the authenticated BFF.

Preparation never creates ledger originals. Confirmation atomically freezes reviewed rows into a durable job and removes upload bytes. Each row reuses the shared ordinary creation core; its original, immutable receipt, duplicate claim, result and progress transition commit together. Normalization follows the outer commit. Unknown outcomes reconcile independently against persisted receipts/claims/results, using the same row operation UUID. Exact issuer/subject ownership and simple collation apply throughout.

A certain source identity duplicate differs from a financial fingerprint possible match. A Keep decision authorizes only reviewed candidates; a later external match rejects that row as `review_changed`. Claims survive ledger edits/soft deletion. See the [runbook](runbooks/statement-import.md) for identity limitations, retention and collection inventory. Sprint 4 implementation remains subject to final integration acceptance.

## Financial organization boundary

Transaction classification records provenance as `manual`, `import`, `uncategorized`, or `rule`. Manual and imported classifications are protected from automatic rules. Only uncategorized or previously rule-classified transactions are eligible, and the winning rule is selected globally by ascending priority, then creation time, then stable identifier. This order is deterministic across restarts and repository implementations. Personal tags are bounded owner-authored labels for organization only; neither tags nor classification responses make tax, accounting, or legal claims.

Every manual classification change appends an immutable before/after correction entry with actor, reason, and timestamp. History is embedded with the transaction and capped at the latest 100 entries. Reversal applies only to the latest unreversed correction, restores its previous category and tags, records the reversal, changes provenance to manual, and clears any rule attribution. Transaction writes continue through the owner-scoped versioned repository and compare the complete document, so simultaneous edits fail instead of silently discarding classification history.

Recurring detection is a pure, bounded Application calculation over the authenticated owner's expense transactions. It groups normalized merchant and currency, requires at least three occurrences, and evaluates daily, weekly, monthly, quarterly, or annual cadence windows. A candidate needs at least two-thirds of adjacent gaps within its cadence window. Stable amounts must remain within the greater of five percent or one currency minor unit; otherwise the candidate is explicitly marked variable. Evidence returned to the UI includes occurrence count, cadence, amount behavior, date range, and transaction references so the suggestion is reviewable rather than opaque.

Candidate fingerprints are versioned SHA-256 identifiers derived without issuer, subject, merchant display text, notes, or amounts. Review decisions are stored separately under exact `(issuer, subject, fingerprint)` ownership with optimistic concurrency, a unique owner/fingerprint index, and at most 100 audit entries. Confirm, dismiss, and correct preserve evidence; reset makes the current decision inactive without deleting its audit trail. Detection reads at most 5,000 eligible transactions and returns a safe capacity error rather than producing a partial answer when that bound is exceeded.

Financial strings, merchant names, notes, amounts, tags, candidate evidence, and correction reasons must not enter logs or telemetry. Metrics may contain only bounded operational categories and counts. The feature introduces no hosted classifier or external recurring-analysis service. See the [financial organization runbook](runbooks/financial-organization.md) for user behavior, operational limits, and verification.
