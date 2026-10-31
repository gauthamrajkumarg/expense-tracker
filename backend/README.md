# Backend

ASP.NET Core API for Expense Tracker.

## Structure

- `src/ExpenseTracker.Api`: HTTP endpoints, middleware, configuration, and dependency composition
- `src/ExpenseTracker.Application`: use cases and service/repository contracts
- `src/ExpenseTracker.Domain`: entities, value objects, and business rules
- `src/ExpenseTracker.Infrastructure`: MongoDB and other external-system implementations
- `tests/ExpenseTracker.UnitTests`: isolated domain/application tests
- `tests/ExpenseTracker.IntegrationTests`: API and persistence integration tests

See [the architecture specification](../docs/architecture.md) for dependency rules.

## Requirements

- .NET SDK 10.0; `global.json` permits later 10.0 feature bands
- Docker engine for the Aspire-managed MongoDB container

## Build

From the repository root:

```bash
dotnet restore backend/ExpenseTracker.sln
dotnet build backend/ExpenseTracker.sln --configuration Release --no-restore
```

## Run

The primary full-stack workflow starts the API with Aspire. Set AppHost MongoDB credentials in .NET user secrets and run it from the repository root:

```bash
dotnet user-secrets set "Parameters:mongodb-username" "local_user" --project backend/src/ExpenseTracker.AppHost
dotnet user-secrets set "Parameters:mongodb-password" "choose-a-private-password" --project backend/src/ExpenseTracker.AppHost
dotnet run --project backend/src/ExpenseTracker.AppHost --launch-profile http
```

Replace the example password. Aspire manages the authenticated MongoDB connection and dashboard. See the [local platform runbook](../docs/runbooks/local-platform.md) for the fresh-clone workflow and Compose fallback.

To run only the API against an already running MongoDB instance, set its private connection string through local configuration or environment variables, then:

```bash
dotnet run --project backend/src/ExpenseTracker.Api
```

Endpoints:

- `GET http://localhost:5000/alive`: process liveness
- `GET http://localhost:5000/health`: readiness, including verification of an authenticated, writable, transaction-capable MongoDB replica set
- `GET http://localhost:5000/api/status`: status route used by the web proxy
- `GET http://localhost:5000/openapi/v1.json`: development OpenAPI document

Override configuration using standard ASP.NET Core environment variables:

```powershell
$env:MongoDb__ConnectionString = "mongodb://localhost:27017"
$env:MongoDb__DatabaseName = "expense_tracker"
dotnet run --project backend/src/ExpenseTracker.Api
```

The application validates MongoDB settings at startup and reports the missing key when a required value is blank. A successful `/alive` with failing `/health` means the process is running but the database is unavailable or authentication failed. Keep connection strings and other secrets out of logs and issue reports.

## Statement import

Authenticated `/api/imports` provides owned sources/profiles, bounded JSON/base64 uploads, versioned preparation and corrections, confirmation, job/results reads, explicit retry and pre-confirmation cancellation. Transport types are generated from OpenAPI. Application import services share the ordinary transaction creation core and immutable receipts; Mongo atomically commits each original, claim, result and counter update. Best-effort normalization runs after that commit.

Two hosted worker loops and a cleanup service are composed into the API automatically. No separate broker, startup command or import environment setting is needed. Mongo must be a writable replica set. Read the [statement import runbook](../docs/runbooks/statement-import.md) before operating workers, inspecting failures or planning privacy deletion. CI requires the three live import persistence suites alongside the existing ledger suites.

## User profile

Authenticated `GET /api/profile` atomically bootstraps the caller's profile. The initial
profile has version `1` and nullable `displayName`, `email`, and `homeCurrency`. Identity
is always the validated Keycloak issuer and subject; email is optional metadata and
does not affect ownership. No ownership keys appear in the response.

`PUT /api/profile` accepts only `displayName`, `homeCurrency`, and the current `version`:

```json
{ "displayName": "Gautham", "homeCurrency": "THB", "version": 1 }
```

The display name is trimmed and must contain 1–100 characters. Currency codes are
normalized to uppercase and validated against the deterministic active ISO 4217
currency/fund subset in `Domain/Money/CurrencyCode.cs`; historic, test, metal,
no-currency and special accounting codes are excluded. A successful update returns
the profile with its version advanced once. A stale version returns `409`; reload
before retrying. Invalid fields and unknown request properties return `400`.
Profile errors use Problem Details, and unauthenticated requests return `401`.

Mongo stores one profile per exact issuer/subject pair using its unique `_id` index.
Updates compare owner, profile ID, and expected version atomically. Ordinary API
tests use an in-memory repository and need no MongoDB service. BSON mapping and
query filter tests provide the persistence test foundation; live Mongo verification
is a separate check.

## Accounts and categories

Authenticated account and category endpoints use the same exact issuer/subject
ownership boundary. Responses omit ownership keys; another owner's identifier
returns the same `404` Problem Details as a missing identifier.

- `GET /api/accounts` and `GET /api/categories?type=income|expense` list active resources.
  Add `includeArchived=true` to include archived records. Categories also include four
  immutable system defaults: Salary, Food, Other income, and Other expense.
- `POST /api/accounts` accepts `name`, `type` (`cash` or `bank`), `currency`,
  and `openingBalance`. Send the signed opening balance as a decimal **string**
  (for example `"-12.3400000000000000001"`) to retain precision across JavaScript
  clients. Unsupported precision is rejected rather than rounded.
- `POST /api/categories` accepts `name`, `transactionType` (`income` or `expense`),
  and optional `icon`/`colorToken`. Presentation tokens are opaque, trimmed,
  nonblank strings of at most 64 characters when supplied.
- `GET /api/accounts/{accountId}` and `GET /api/categories/{categoryId}` return
  an owned resource or a visible system category, including its status and version.
- `PATCH /api/accounts/{accountId}` accepts `name` and current `version`.
  Type, currency, and opening balance remain fixed after creation.
- `PATCH /api/categories/{categoryId}` accepts `name`, `transactionType`,
  current `version`, and optional presentation tokens. Omitted/null update tokens
  preserve the current values. A referenced category cannot change type.
- `DELETE /api/accounts/{accountId}?version=1` and
  `DELETE /api/categories/{categoryId}?version=1` archive an active personal
  resource and return its updated representation. Archived resources cannot be
  changed through these endpoints; no physical deletion occurs.

Names retain trimmed display form and contain 1–100 characters. Active names
are unique per owner after Unicode NFC and invariant uppercase normalization;
category uniqueness additionally includes transaction type. Archived names may
be reused. Invalid fields/unknown properties return `400`; duplicate names,
stale versions, archived mutations, and system-default mutations return `409`.

Mongo ledger initialization creates simple-collation lookup and partial unique
indexes and seeds system categories by stable ID with `$setOnInsert`. It runs
lazily on the first repository call, so contract generation needs no Mongo server.
Default tests replace both repositories with owner-scoped doubles.

`Application/Categories/ICategoryUsage` reads authoritative transaction history,
including deleted transactions, before a category type change.

## Transactions

Authenticated `/api/transactions` supports POST, GET by ID, PATCH by ID, and
DELETE by ID with `?version=1`. Delete returns `204` and preserves history;
ordinary reads and lists omit deleted transactions. Cross-owner IDs return `404`.
Create accepts `accountId`, `categoryId`, `transactionType` (`income`/`expense`),
positive decimal string `amount`, user-local `occurredOn` (`YYYY-MM-DD`), and
optional `note` (up to 1000 characters) and `currency` hint. Currency is copied
from the selected active account; a mismatched hint returns `400`. PATCH accepts
the same editable fields plus the current positive `version`; stale writes return
`409`. It is a complete replacement of these editable fields, so null/omitted
`note` clears the note. Active system categories and owned active personal
categories are accepted only when their type matches.

GET collection combines optional `accountId`, `categoryId`, `transactionType`,
`currency`, `from`, and `to` filters. Date boundaries are inclusive. `limit`
defaults to 50 and accepts 1–100. The response contains `items` and nullable
`nextCursor`, ordered by descending calendar date then descending canonical GUID
text. Pass the returned opaque URL-safe cursor with the same filters to continue;
it contains only order keys. Each page independently scopes ownership. Pagination
is a live keyset view; edits between requests may move items across page boundaries.

Account/category/transaction mutations use `ILedgerWriteCoordinator` and Mongo
multi-document transactions. Authoritative reference reads and reference-document
writes prevent snapshot write skew with archive/type changes across API instances.
The driver retries transient transaction conflicts and revalidates the winning
reference state. An unresolved commit acknowledgement is never converted into a
retryable `409`; clients must reconcile current ledger state before submitting a
new create. The web transaction form reinforces that rule for ambiguous server or
network failures instead of inviting an immediate retry. Internal reference revisions do not alter public resource versions.
Mongo **must be a replica set**: standalone Mongo cannot execute ledger writes.
Compose and Aspire bootstrap a single-node `rs0` with private node authentication;
both use `directConnection=true` for local/container addressing. This local topology
provides atomicity, not production high availability. Existing development volumes
are retained and initialized idempotently; node credentials stay in ignored settings.

Default HTTP tests use repository doubles. Opt into real Mongo contracts from
`backend/` against a disposable replica set:

```sh
LEDGER_LIVE_TESTS=1 LEDGER_MONGO_CONNECTION_STRING='mongodb://localhost:27017/?replicaSet=rs0&directConnection=true' dotnet test tests/ExpenseTracker.IntegrationTests --filter FullyQualifiedName~LedgerMongoIntegrationTests
```

Supply authentication through private environment configuration when required.
The live suite allocates uniquely named `ledger_contract_*` databases and removes
only those test databases. Platform CI runs it in the Compose network after Mongo
is healthy. Without `LEDGER_LIVE_TESTS=1`, every live ledger case reports a clear skip.

## Historical normalization

Transaction reads expose a nullable normalization snapshot alongside the unchanged original amount and currency. Snapshots are append-only, owner-scoped by exact authenticated issuer and subject, and matched to the current transaction version. The rate is target-currency units per one source-currency unit. Available conversions use exact decimal arithmetic and one midpoint-to-even final rounding at the target currency's committed minor-unit scale. Stale and unavailable rates retain provenance without a converted amount. A home-currency change can expose the previous current-version snapshot with `basisChanged=true` until explicit recalculation. The [normalization runbook](../docs/runbooks/currency-normalization.md) explains the full contract and fixture limits.

`POST /api/transactions/normalizations/recalculate` requires an operation UUID and accepts an optional opaque cursor and page limit 1–100. Retry a failed or uncertain page with the same UUID and incoming cursor; move to `nextCursor` only after accepting the page. The operation pins the target currency. Development/test environments use the committed deterministic `v1` fixture, with no date fallback or live network calls. Production has an unavailable provider until a separate live adapter is implemented. The private opt-in demo setting is documented in [configuration](../docs/configuration.md#optional-local-synthetic-demo-ledger).

For all live Mongo contracts against a disposable replica set, set `LEDGER_LIVE_TESTS=1` and the private `LEDGER_MONGO_CONNECTION_STRING`, then run from `backend/`:

```sh
dotnet test tests/ExpenseTracker.IntegrationTests --filter 'FullyQualifiedName~LedgerMongoIntegrationTests|FullyQualifiedName~ExchangeRateMongoIntegrationTests|FullyQualifiedName~TransactionNormalizationMongoTests|FullyQualifiedName~DemoDataMongoTests'
```

Platform CI runs this union in its isolated Compose network. The ordinary solution test command still runs deterministic coverage without live Mongo.
