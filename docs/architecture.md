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

### Financial ledger and its write boundary

The implemented ledger owns user profiles, bank/cash accounts, categories and account-linked transactions. Budgets, conversion, imports and recurring analysis remain future capabilities. Each repository read/write takes the authenticated `UserIdentity` `(issuer, subject)`; owner filters accompany resource IDs. System default categories are shared read-only references. Personal categories and accounts must be owned and compatible with the transaction type and currency. Archived references are retained for history but unavailable for new writes.

Domain value objects enforce positive transaction amounts, supported currencies and calendar dates. Transport money remains invariant decimal strings; display does not use floating-point arithmetic. An account determines transaction currency. Home currency does not convert balances, and the workspace does not sum different currencies. Updates/deletes carry expected versions and return conflict responses rather than silently overwriting concurrent changes. Deletion is soft; listing uses bounded stable cursor pagination.

`TransactionService` is the authoritative transaction command path. The ordinary create/update/delete endpoints use that service and the ledger write coordinator. The frontend manual editor and Quick Entry preview share `TransactionForm` and the generated-client transaction adapter. Interpretation never calls creation or persists a prediction. Explicit confirmation sends exactly one ordinary create request; all normal ownership, reference, money and concurrency validation applies again.

`MongoLedgerWriteCoordinator` uses MongoDB sessions/transactions with snapshot reads and majority writes. Reference guards, reference changes and transaction mutations must participate in this boundary to prevent stale or archived reference races. Production MongoDB must support transactions (replica set or compatible sharded deployment); local Aspire/Compose bootstrap the single-node `rs0`. A standalone server cannot satisfy the ledger contract. Integration tests opt into an isolated replica-set fixture through `LEDGER_LIVE_TESTS=1` and `LEDGER_MONGO_CONNECTION_STRING`.

### Quick Entry interpretation and privacy

The authenticated, separately rate-limited `POST /api/transactions/interpret` uses `ITransactionDraftInterpreter`. The current implementation parses one conservative deterministic line: type/currency/positive amount, optional merchant, explicit ISO date and exact account/category clauses. Missing or ambiguous fields remain unresolved; unsupported input requires manual completion. Source/confidence labels describe provenance, not calibrated probabilities, and every draft requires review. See [supported grammar and limits](quick-entry.md).

Raw source text lives in browser component memory and the bounded request body, not browser storage or a training collection. Owner-scoped existing recent notes can provide exact merchant history suggestions. Raw input, notes, merchants, amounts, predictions, credentials and tokens must never enter logs, telemetry or error bodies. Cancellation and safe generic failures preserve this boundary. No hosted AI or subscription dependency is introduced.

The interpreter interface is the future local-model seam: a later implementation could prepare the same review-required draft behind that interface after a separate design and privacy evaluation. It must preserve owner scoping, uncertainty, cancellation and the ordinary confirmed write path; no model bypass or model runtime exists in this MVP.

### Responsive product conventions

`ProductShell` provides semantic header/main/navigation and a skip link. Below 64rem, primary navigation is fixed at the bottom, transaction history uses cards and the editor occupies a full sheet. On these layouts at heights no greater than 30rem, navigation follows the content in normal flow to avoid obscuring controls during reflow/text scaling. At 64rem and above, navigation uses a sidebar, history uses a fixed-layout table and the editor uses a 36rem side sheet. Cards/table expose the same date, account, category, type, amount, note and edit/delete actions. Long content wraps, controls preserve at least 44px targets, focus is visible, dialogs trap/restore focus and Escape dismisses idle overlays. Reduced motion disables button transitions and smooth scrolling. Financial meaning includes currency and income/expense text, not color alone.

The Playwright gate runs the production standalone app with synthetic interception at the generated-client HTTP boundary. It checks six supported widths, 1280px-at-400%-equivalent and 200%-equivalent reflow viewports, text scaling, keyboard flows and automated WCAG checks. This complements backend isolation/concurrency tests and real provider smoke rather than replacing them.

Every user-owned record uses the immutable authenticated `(issuer, subject)` identity. Email and username are not ownership keys. Repository queries must scope by that identity so object identifiers alone never grant access. The browser uses an opaque HttpOnly cookie; its server-only BFF attaches a validated bearer to the protected API. Expo uses a public client with system-browser S256 PKCE and refresh-only SecureStore. Global logout revokes Keycloak before indexed Redis sessions; issued access tokens remain valid until natural expiry, capped at 15 minutes.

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
