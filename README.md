# Expense Tracker

A privacy-first cross-border personal-finance application for freelancers and remote workers.

For single-owner startup, backup, and restore, see the [personal release and recovery guide](docs/runbooks/personal-release.md).

## Financial ledger

After sign-in, set a display name and home currency and create your first bank or cash account. The product workspace supports accounts, categories and account-linked income/expense transactions with filters, editable forms, version conflicts and confirmed deletion. Money travels as invariant decimal strings and retains its account currency; home currency is a preference, not an exchange-rate conversion or combined total.

Quick Entry prepares an editable draft with visible source/confidence labels. Nothing is saved until explicit confirmation through the ordinary transaction create endpoint. Its conservative deterministic grammar, unsupported cases and privacy limits are documented in [Quick Entry](docs/quick-entry.md). Manual Add transaction remains available. No hosted AI, training dataset or local model runtime is required.

Historical normalization keeps each original transaction amount and currency and records a separate dated snapshot with the target amount, rate, status, and provenance. Local development and tests use a small, deterministic fixture corpus; it is **not live market data**. Production has no configured cross-currency rate source yet and reports those results as unavailable. A private, opt-in synthetic demo ledger can exercise the fixture outcomes locally. See the [currency normalization runbook](docs/runbooks/currency-normalization.md) for rates, recalculation, demo setup, and operational limits.

Financial organization is explainable and reversible. Users can classify transactions, add personal tags, inspect correction history, and reverse the latest correction. Rules apply only to uncategorized or previously rule-classified transactions; manual and imported classifications remain protected. The recurring workspace groups likely obligations using transparent cadence and amount evidence, then lets the owner confirm, dismiss, correct, or reset each suggestion. See the [financial organization runbook](docs/runbooks/financial-organization.md) for precedence, limits, privacy, and troubleshooting. Tags and recurring suggestions are personal organization aids, not tax, accounting, or legal determinations.

Ledger writes and normalization snapshots require a transaction-capable MongoDB replica set; Aspire and Compose initialize the local single-node `rs0`. A standalone MongoDB server is insufficient. Ownership uses authenticated `(issuer, subject)`, never email or a resource ID alone. See [architecture](docs/architecture.md) and [development](docs/development.md) for boundaries and verification.

The production browser gate uses synthetic fixtures without live identity or financial services:

```bash
npm --prefix frontend ci
npm --prefix frontend run test:e2e:install
npm --prefix frontend run build
npm --prefix frontend run test:e2e
```

It exercises 320, 390, 768, 1024, 1440 and 1920 CSS-pixel layouts, keyboard/reflow and accessible preview/confirmation. CI retains bounded synthetic traces/screenshots only on failure.

## Statement import

Sprint 4 generic CSV import is implemented on this branch and awaits final integration acceptance. In the signed-in workspace, choose an account and stable import source, upload a supported CSV, select explicit column/date/number mappings, review corrections and possible duplicates, then confirm. Confirmation creates a durable job; accepted rows remain saved through partial failure. The [statement import runbook](docs/runbooks/statement-import.md) explains the 2 MiB/5,000-row limits, duplicate identity, retention, retry and recovery. No ledger rows are created before confirmation; confirmed jobs have no cancel or undo.

## Authentication foundation

The application includes Keycloak authentication for the Next.js BFF and Expo mobile client, PostgreSQL identity persistence, encrypted Redis browser sessions, ASP.NET Core JWT validation and global logout. Aspire is the primary development entry point; Docker Compose is the portable fallback. The [authentication operating guide](docs/runbooks/authentication.md) covers private settings, login, revocation, readiness and exact automated/manual acceptance limits.

## Repository layout

```text
.
├── backend/    # ASP.NET Core Web API and supporting projects
├── frontend/   # Next.js, TypeScript, and Tailwind CSS web application
├── mobile/     # Expo SDK 57 native authentication foundation
├── docs/       # Architecture and project documentation
└── .github/    # GitHub repository configuration
```

## Prerequisites

Install these tools before starting local development:

- .NET 10 SDK pinned by `backend/global.json`
- Node.js 24.21.0 and npm 11.20.0 (enforced by the frontend workspace)
- Docker Desktop with Docker Compose

## Start locally

From a fresh clone, set all eight private AppHost parameters listed in the [local platform runbook](docs/runbooks/local-platform.md#prerequisites-and-private-settings), then run:

```bash
dotnet run --project backend/src/ExpenseTracker.AppHost --launch-profile http
```

Open the Aspire dashboard URL printed in the terminal, then the web app at http://localhost:3000/. API `/health` verifies MongoDB plus fresh exact-issuer metadata/JWKS; web `/health/ready` verifies Redis and OIDC. Process liveness remains dependency-independent. Stop with Ctrl+C. See the [local platform runbook](docs/runbooks/local-platform.md) for telemetry and the Compose fallback.

## API contract workflow

ASP.NET Core OpenAPI is the authoritative HTTP contract. The committed, generator-owned TypeScript definitions are at `frontend/src/lib/api/generated/schema.d.ts`; do not edit them by hand. From the repository root, run `npm --prefix frontend run api:generate` after an endpoint or transport response change and `npm --prefix frontend run api:check` to verify the committed output. Include backend contract changes and generated output in the same pull request. The [development guide](docs/development.md#generated-api-contract) covers prerequisites, frontend-directory commands, and troubleshooting.

## Native authentication development

The `mobile/` app uses Expo SDK 57 and the public Keycloak client `expense-tracker-mobile`. From the monorepo root run `npm --prefix mobile ci`, copy `mobile/.env.example` to `mobile/.env.local`, then create a development build with `npm --prefix mobile run android` (Android SDK/emulator required) or `npm --prefix mobile run ios` (macOS/Xcode required). Start an installed build with `npm --prefix mobile start`. Expo Go cannot provide the registered custom callback; use a native development build. The exact registered callback is `expensetracker://auth/callback`.

Start the documented Aspire/Compose identity topology first. Set `EXPO_PUBLIC_OIDC_ISSUER` and `EXPO_PUBLIC_API_BASE_URL` to endpoints reachable from the device. On an Android emulator the host is normally `10.0.2.2`; an iOS simulator can normally use `localhost`; physical devices need a reachable host/DNS name. Keycloak must publish the **same exact issuer** in discovery and access tokens as the app and API expect; changing only the mobile URL is insufficient. Align the local Keycloak public hostname and API issuer configuration for the chosen host. These variables contain public URLs only; never add a client secret. Release builds require explicit HTTPS URLs, while local HTTP is permitted only in development builds.

Sign in opens the system authentication browser with S256 PKCE; registration and password recovery use Keycloak’s pages. Access/ID tokens stay in memory and only refresh credentials go to device-only SecureStore. Current-device logout clears local credentials and posts logout to Keycloak; a fixed error reports incomplete remote sign out. All-device logout calls the typed protected API first, retains credentials for explicit retry on temporary failure, and clears them after confirmed revocation. Already-issued access tokens can remain valid for up to 15 minutes. The mobile API consumes the existing generated contract via a type-only import, so build from the full monorepo checkout.

Logout and browser deadlines discard pending login results, including delayed request preparation. Expo SDK 57 cannot programmatically dismiss Android Custom Tabs: close or return from the old tab before retrying sign in, because Expo keeps its authentication lock until that tab settles. Late callbacks cannot restore credentials. iOS dismissal is best effort. Task 9 physical-device smoke must verify Android timeout/logout, late return, manual close and subsequent retry, along with the real provider callback and secure storage.

Run `npm --prefix mobile run format:check`, `npm --prefix mobile run lint`, `npm --prefix mobile run typecheck`, `npm --prefix mobile test`, and `npm --prefix mobile run export` for static/unit/build verification. Real system-browser redirects, OS secure storage, and provider-wide revocation still require the device/provider smoke suite.

Both npm audit modes currently flag Expo 57 host-tooling chains involving [braces](https://github.com/advisories/GHSA-vfj7-8cjw-p6xm), [node-forge](https://github.com/advisories/GHSA-86w9-cpqp-85rv), and [uuid through xcode](https://github.com/advisories/GHSA-w5hq-g745-h8pq). The affected npm modules are absent from the verified Android/iOS exports. Preserve the Expo-compatible lockfile; monitor upstream Expo/xcode remediation and re-audit compatible updates. Do not apply npm’s suggested SDK downgrade or process untrusted glob patterns/certificates through the affected host tools.

## Local configuration

For separately run API/web processes, create local configuration files from the committed examples. The Aspire AppHost supplies these connections for its managed processes:

```powershell
Copy-Item backend/src/ExpenseTracker.Api/appsettings.Local.example.json backend/src/ExpenseTracker.Api/appsettings.Local.json
Copy-Item frontend/.env.example frontend/.env.local
```

On macOS or Linux:

```bash
cp backend/src/ExpenseTracker.Api/appsettings.Local.example.json backend/src/ExpenseTracker.Api/appsettings.Local.json
cp frontend/.env.example frontend/.env.local
```

The required settings are:

- `MongoDb:ConnectionString`: MongoDB connection string used by the backend
- `MongoDb:DatabaseName`: MongoDB database used by the backend
- Browser API path: the frontend always calls the same-origin relative `/api` path; Aspire, Compose, or the deployment gateway supplies environment-specific routing
- `API_BASE_URL` (required at server startup): server-only upstream for the Next.js proxy; never expose it with a `NEXT_PUBLIC_` prefix. Builds do not require it.
- Web authentication also requires `OIDC_ISSUER`, `OIDC_DISCOVERY_URL`, `OIDC_CLIENT_ID`, `OIDC_CLIENT_SECRET`, `OIDC_REDIRECT_URI`, `APP_ORIGIN`, `REDIS_URL` and `SESSION_ENCRYPTION_KEY`. Before standalone `npm --prefix frontend run dev`, replace the template's three private sentinels with matching realm/Redis credentials and an independently generated 64-hex session key; follow [local setup](docs/configuration.md#local-setup) for reachable host-local services.

Local configuration files are ignored by Git. Only the `appsettings.Local.example.json` and `.env.example` templates should be committed. Browser builds contain no environment-specific API origin, so one web image can be promoted unchanged between environments. Deployment environment variables use `MongoDb__ConnectionString` and `MongoDb__DatabaseName` and override the local JSON file. See [docs/configuration.md](docs/configuration.md) for the configuration contract and validation rules.

## Tech stack

- Backend: .NET Core Web API
- Database: MongoDB
- Frontend: Next.js + TypeScript
- Styling: Tailwind CSS
- Project management: GitHub Projects (Agile)

## MVP goals

- OIDC authentication with strict cross-user isolation
- Account-linked income and expense tracking
- Historical exchange-rate normalization with conversion provenance
- Safe statement import, explainable and reversible organization, and recurring-cost review
- Cash-flow, budget, and runway insights
- Privacy controls and a production-ready portfolio release

## Agile process

- Solo Agile using GitHub Projects
- Sprint-based delivery
- Issues represent user stories or setup tasks
- Pull requests are linked to issues

## Branches

- `main`: stable releases
- `develop`: integration branch
- Feature and sprint branches merge into `develop` through pull requests
