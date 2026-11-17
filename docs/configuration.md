# Environment configuration

The backend supports an ignored local JSON file for development and environment variables for deployment. The Next.js frontend uses an ignored `.env.local` file. Deployed values should come from the target platform's secret/configuration system.

For the primary Aspire workflow, store the private MongoDB, Keycloak, Redis and session-encryption parameters in the AppHost's .NET user secrets (see the [local platform runbook](runbooks/local-platform.md) for all parameter names and generation commands). AppHost injects the database, authentication and server-only API settings. These development secrets stay outside the clone and must not be committed or placed in public frontend variables.

## Backend

| Configuration key                | Environment variable              | Required | Example                                                                                 | Purpose                                                                                            |
| -------------------------------- | --------------------------------- | -------- | --------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------- |
| `MongoDb:ConnectionString`       | `MongoDb__ConnectionString`       | Yes      | `mongodb://localhost:27017`                                                             | MongoDB connection string                                                                          |
| `MongoDb:DatabaseName`           | `MongoDb__DatabaseName`           | Yes      | `expense_tracker`                                                                       | Application database name                                                                          |
| `Authentication:Issuer`          | `Authentication__Issuer`          | Yes      | `https://identity.example.test/realms/expense-tracker`                                  | Exact trusted public token issuer                                                                  |
| `Authentication:MetadataAddress` | `Authentication__MetadataAddress` | Yes      | `https://identity.example.test/realms/expense-tracker/.well-known/openid-configuration` | Server-side discovery address                                                                      |
| `Authentication:Audience`        | `Authentication__Audience`        | Yes      | `expense-tracker-api`                                                                   | Exact API audience                                                                                 |
| `KeycloakAdmin:BaseUrl`          | `KeycloakAdmin__BaseUrl`          | Yes      | `https://identity.example.test`                                                         | Server-side Keycloak administration origin/base path                                               |
| `KeycloakAdmin:Realm`            | `KeycloakAdmin__Realm`            | Yes      | `expense-tracker`                                                                       | Realm matching the public issuer                                                                   |
| `KeycloakAdmin:ClientId`         | `KeycloakAdmin__ClientId`         | Yes      | `expense-tracker-session-admin`                                                         | Backend-only service account client                                                                |
| `KeycloakAdmin:ClientSecret`     | `KeycloakAdmin__ClientSecret`     | Yes      | Supply through the secret store                                                         | Backend-only administration credential                                                             |
| `ConnectionStrings:redis`        | `ConnectionStrings__redis`        | Yes      | `localhost:6379,defaultDatabase=0`                                                      | Private authenticated StackExchange.Redis connection to the web's Redis server; database zero only |

ASP.NET Core maps `__` to nested configuration sections. Environment variables and command-line arguments override values from `appsettings.Local.json`.

At startup, validation rejects missing or blank values with a configuration error that names the missing key. Connection strings must never be written to application logs.

Authentication and administration URLs require HTTPS outside Development. Aspire and Compose provide the API's private Redis connection alongside the backend administration credential. The API accepts an absent `defaultDatabase` or explicit `defaultDatabase=0` and rejects any nonzero database at startup without exposing the connection string. The revoker explicitly selects database zero, matching the web session store; both processes must connect to the same Redis server. Redis connections are opened only when global logout runs, so ordinary bearer-token validation does not query Redis.

`POST /api/account/sessions/revoke-all` requires a valid bearer token and takes no identity input. It revokes that authenticated user's Keycloak sessions before atomically deleting the Redis user index `auth:{realm}:user:{subject}:sessions` and the indexed records `auth:{realm}:session:{sessionId}`. Success returns `204`. Invalid authentication returns `401`; a sixth attempt within the per-user one-minute window returns `429`; a dependency failure returns a safe `503` with `Retry-After: 5`. Rate-limited responses also include `Retry-After`. Repeat requests safely complete partial cleanup. The limiter is maintained per API process; shared enforcement across multiple replicas is deferred. Already-issued access tokens can remain valid until their configured expiry (the realm targets 15 minutes).

## Frontend

| Variable                 | Required               | Example                                                                         | Purpose                                                                               |
| ------------------------ | ---------------------- | ------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------- |
| Browser API path         | Not configurable       | `/api`                                                                          | Same-origin path used by the generated client in browser code                         |
| `API_BASE_URL`           | Yes, at server startup | `http://localhost:5000`                                                         | Server-only upstream for Next.js API proxying                                         |
| `OIDC_ISSUER`            | Yes                    | `http://localhost:8080/realms/expense-tracker`                                  | Exact public Keycloak issuer, shared with API `Authentication:Issuer`                 |
| `OIDC_DISCOVERY_URL`     | Yes                    | `http://localhost:8080/realms/expense-tracker/.well-known/openid-configuration` | Private server backchannel discovery address reachable from this web process          |
| `OIDC_CLIENT_ID`         | Yes                    | `expense-tracker-web`                                                           | Confidential web client registered in this realm                                      |
| `OIDC_CLIENT_SECRET`     | Yes                    | `__SET_IN_IGNORED_DOT_ENV__`                                                    | Private matching `KEYCLOAK_WEB_CLIENT_SECRET`; replace sentinel from the secret store |
| `OIDC_REDIRECT_URI`      | Yes                    | `http://localhost:3000/auth/callback`                                           | Exact registered callback: `APP_ORIGIN` plus `/auth/callback`                         |
| `APP_ORIGIN`             | Yes                    | `http://localhost:3000`                                                         | Public web origin only; incoming Host must match this authority                       |
| `REDIS_URL`              | Yes                    | `__SET_IN_IGNORED_DOT_ENV__`                                                    | Private authenticated `redis(s)://` URL to the API's Redis server, database zero only |
| `SESSION_ENCRYPTION_KEY` | Yes                    | `__SET_IN_IGNORED_DOT_ENV__`                                                    | Private independently random 32-byte key encoded as exactly 64 hex characters         |

Browser code must always use the relative `/api` path. The Next.js server proxies that path to `API_BASE_URL`, which Aspire or Compose supplies at runtime, allowing the same built web image digest to move between environments. Startup validation rejects a missing, blank, invalid, or credential-bearing absolute URL without disclosing its value. Image builds do not require this setting. Never add a `NEXT_PUBLIC_` API origin: Next.js would freeze it into browser-visible build output. Server-only values must remain unprefixed and must not cross the client boundary.

### Authenticated workspace routes

The public `/` route remains the signed-out landing page. A signed-in user with a completed profile continues to `/dashboard`; an incomplete profile completes the existing onboarding flow first. The authenticated workspace uses these separately addressable routes:

- `/dashboard`
- `/transactions`
- `/imports`
- `/accounts`
- `/categories`
- `/rules`
- `/exports`
- `/settings/profile`

Desktop and mobile menus, active-page state, and breadcrumbs share one typed route registry. Direct visits and browser back/forward are supported. An anonymous visit to a workspace route begins sign-in with a validated same-origin `returnTo`, while a session-status dependency failure remains retryable instead of being treated as signed out.

The personal MVP has one workspace permission: `authenticated`. Every signed-in user can access every menu and route, and menu visibility is never treated as authorization. Feature-specific Keycloak roles, role assignment administration, organization membership, and per-feature API policies are deferred; the registry's explicit permission field is the extension boundary for that later work.

`API_BASE_URL` is an absolute HTTP(S) base URL without credentials, query or fragment and must not end in `/api`; the proxy appends that path. All eight authentication variables are required at web startup but are not required for image builds. `OIDC_ISSUER` must exactly equal the provider's public issuer; a private discovery address does not change issuer trust. The local host process uses `localhost:8080` discovery, while Compose uses `http://keycloak:8080/realms/expense-tracker/.well-known/openid-configuration`; container DNS such as `keycloak`, `redis` or `api` is only reachable inside that network. Public web/issuer URLs require HTTPS outside loopback development; discovery also requires HTTPS for deployed web origins. Register the exact HTTPS callback and origin in Keycloak, with no wildcard redirects.

Use the same private web-client secret imported into Keycloak and the same Redis password as the API. A host-local Redis URL is `redis://:<private password>@localhost:6379/0`; use URI-unreserved password characters or correctly encode credentials. Redis paths may be omitted, `/` or `/0`, with no query or fragment; other databases are rejected. Generate `SESSION_ENCRYPTION_KEY` with the runbook's cryptographic generator, reuse it across web replicas, and keep it distinct from every other secret. It must be exactly 64 hexadecimal characters, not base64. These template sentinels are intentionally unusable and must be replaced privately.

## Keycloak development realm

The version-controlled `deploy/keycloak/realms/expense-tracker-realm.json` defines the `expense-tracker` realm with the `user` role, self-registration, password recovery, and a 900-second access-token lifetime. Web and mobile access tokens include the `expense-tracker-api` audience. The export contains no human seed users or signing material. Its only user record is the non-human service account associated with `expense-tracker-session-admin`, which has no password or other user credentials. Keycloak represents service-account permission assignments as user records, so this record makes session revocation reproducible without manual permission provisioning. Password-recovery email delivery additionally requires environment-specific SMTP configuration; enabling the flow alone does not configure mail delivery.

| Variable                               | Required        | Example                      | Purpose                                                                                                  |
| -------------------------------------- | --------------- | ---------------------------- | -------------------------------------------------------------------------------------------------------- |
| `KEYCLOAK_WEB_CLIENT_SECRET`           | At realm import | `__SET_IN_IGNORED_DOT_ENV__` | Confidential `expense-tracker-web` credential, held only by Keycloak and the Next.js server              |
| `KEYCLOAK_SESSION_ADMIN_CLIENT_SECRET` | At realm import | `__SET_IN_IGNORED_DOT_ENV__` | Backend-only `expense-tracker-session-admin` service-account credential for user-wide session revocation |

Generate distinct unpredictable values in the ignored root `.env` or the platform secret store, and supply them to the Keycloak process. These examples are sentinels, not usable shared secrets. [Keycloak realm import](https://www.keycloak.org/server/importExport) substitutes `${KEYCLOAK_WEB_CLIENT_SECRET}` and `${KEYCLOAK_SESSION_ADMIN_CLIENT_SECRET}` from its environment. The same values must be supplied to the corresponding server-side consumers. Never place either credential in mobile configuration, `NEXT_PUBLIC_` variables, logs, rendered configuration shared with others, or committed files. Environment substitution occurs at import; startup import skips an existing realm, so changing an environment value alone does not rotate a persisted client's secret. Rotate through Keycloak's supported administration flow and update its server-side consumer together.

The web confidential client uses Authorization Code with S256 PKCE and allows only `http://localhost:3000/auth/callback`, with the exact web origin `http://localhost:3000` and post-logout destination `http://localhost:3000/`. The mobile public client has no secret and requires S256 PKCE, returning only to `expensetracker://auth/callback`. Both disable implicit and password grants. The administration client permits service-account authentication only and has no browser redirect or origin. These callbacks are local development configuration; deployment must register explicit HTTPS web callbacks and approved mobile application/universal links without wildcard production redirects. Local orchestration wiring is implemented separately from this realm contract.

The backend administration service account receives only `realm-management/manage-users`, the built-in permission required to terminate another user's Keycloak sessions. Its role scope is restricted to that permission (`fullScopeAllowed` is false), and its `roles` client scope emits the granted management role into access tokens. Keycloak intersects assigned service-account roles with allowed role scopes, so both mappings are required; see [service accounts and administration permissions](https://www.keycloak.org/docs/latest/server_admin/index.html). This role also permits user-management operations beyond logout; the backend must expose only the approved session endpoint, derive the target user from the authenticated identity, and never expose this credential to the browser or mobile client. Fine-grained administration policies can narrow this authority later.

## Local setup

From the repository root:

```powershell
Copy-Item backend/src/ExpenseTracker.Api/appsettings.Local.example.json backend/src/ExpenseTracker.Api/appsettings.Local.json
Copy-Item frontend/.env.example frontend/.env.local
```

On macOS or Linux:

```bash
cp backend/src/ExpenseTracker.Api/appsettings.Local.example.json backend/src/ExpenseTracker.Api/appsettings.Local.json
cp frontend/.env.example frontend/.env.local
```

Edit the copied files before starting either process. Both destinations are ignored by Git.

For standalone web development, replace only the three private sentinels in `frontend/.env.local`: `OIDC_CLIENT_SECRET` from the realm's private `KEYCLOAK_WEB_CLIENT_SECRET`, `REDIS_URL` with the reachable authenticated database-zero address using `REDIS_PASSWORD`, and `SESSION_ENCRYPTION_KEY` with the independently generated 64-hex value. Reuse matching privately generated values from the ignored root `.env` or secret store; never print or commit them. The public host-local defaults cover the other five mandatory authentication variables and `API_BASE_URL`. Start reachable Keycloak, Redis and API services before using login or readiness, then run `npm --prefix frontend run dev`. Configuration validation itself needs no live dependency contact. Compose does not publish Redis by default: use Aspire's exposed host endpoint or a separately started local Redis for this host process, and update the URL accordingly.

For a standalone Development API, fill `KeycloakAdmin:ClientSecret` with the same private value supplied to the realm administration client and update `ConnectionStrings:redis` with the local Redis host, port, and password. The example intentionally leaves the administration secret blank and cannot start without it. Aspire and Compose inject these values automatically. Ordinary Production startup also requires explicit HTTPS authentication and administration URLs from the table above.

For the Compose fallback, copy the root `.env.example` to an ignored `.env` and replace every sentinel: `MONGO_ROOT_USERNAME`, `MONGO_ROOT_PASSWORD`, `KEYCLOAK_WEB_CLIENT_SECRET`, `KEYCLOAK_SESSION_ADMIN_CLIENT_SECRET`, `KEYCLOAK_DB_PASSWORD`, `KEYCLOAK_ADMIN_PASSWORD`, `REDIS_PASSWORD` and `SESSION_ENCRYPTION_KEY`. Follow the runbook's private generation commands, including the exact 64-hex session key. Services refuse sentinel credentials. Compose injects the matching API/web settings; it does not load `frontend/.env.local`. Use URI-unreserved password characters until URL encoding is configured. Do not share `.env` or rendered Compose output, which can contain authenticated connection strings. Normal `docker compose down` preserves the named data volumes; `docker compose down --volumes` is destructive and erases their data. See the runbook for exact startup and stop commands.

## Deployment

Supply every required backend setting from the Backend table and `API_BASE_URL` plus all eight authentication variables from the Frontend table through the deployment environment. Keep the MongoDB connection, authenticated Redis connection/URL, backend administration secret, web-client secret and session key in the platform secret store. Use normal server configuration for public issuer/origin, exact callbacks, client IDs, audience, realm and private routing addresses. Backend and web must share the exact issuer and Redis database-zero store; register the web client to issue the `expense-tracker-api` audience expected by the API. The web server forwards the browser's same-origin `/api` traffic; promote the same built image without rebuilding per environment. Environment variables take precedence over local JSON; do not deploy `appsettings.Local.json` or frontend local environment files.

## Historical exchange-rate source

Historical rates in Development and test environments come from the committed `Fixtures/exchange-rates.v1.json`; there is no private rate credential, live network provider setting or Redis rate cache. Production and Staging use an unavailable provider. Exact fixture dates and pairs, provenance, recalculation, and operational limits are described in the [currency normalization runbook](runbooks/currency-normalization.md). Configure a transaction-capable MongoDB replica set for persisted cache entries, snapshots and demo markers.

## Optional local synthetic demo ledger

Demo seeding defaults to disabled in the API, Aspire, and Compose. It requires both the private API setting `DemoData:Enabled=true` (environment variable `DemoData__Enabled=true`) and exactly `Development`, `Test`, `Testing`, or `IntegrationTest`. Startup rejects an enabled flag in every other environment, including Production and Staging, and rejects malformed flag values. Browser variables such as `NEXT_PUBLIC_DEMO_DATA_ENABLED` have no effect; there is no public endpoint or UI switch.

Aspire remains the primary local model. To opt in for one PowerShell session, set `$env:DemoData__Enabled='true'` before starting AppHost with the usual local configuration. AppHost forwards this setting only to the API. To disable it, set the variable to `'false'` or remove it. For the Compose fallback, add `DEMO_DATA_ENABLED=true` to the ignored root `.env` (or set that private variable in the launching shell); Compose maps it to the API's `DemoData__Enabled` and defaults it to `false`. For a standalone API, add `"DemoData": { "Enabled": true }` to the ignored `appsettings.Local.json` or supply the private environment variable.

Sign in and complete the normal profile onboarding with your own display name and home currency. Bootstrap leaves incomplete profiles unchanged; a successful profile update or later profile bootstrap starts seeding only after both fields exist. No profile value is invented or overwritten. Choose THB to see all four fixture outcomes together: available USD conversion, same-currency home spending, a stale GBP fixture, and unavailable JPY/weekend fixtures. Other supported home currencies are preserved and display available/same-currency/unavailable results according to the committed fixture corpus; the seeder does not invent missing currency pairs.

The `synthetic-cross-border-v1` data set contains five clearly labelled `DEMO - Synthetic` wallets, one synthetic purchase category, and six small synthetic transactions dated October 16–17, 2026. Original values are written through the ordinary transaction service and normalization uses the committed deterministic historical provider and Mongo cache. No live exchange-rate service or Redis rate cache is used.

A durable marker is scoped to the exact authenticated issuer, subject, and data-set version. The initial wallet/category creation and marker commit atomically; retries then replay stored transaction operation UUIDs through the ordinary immutable receipts. Concurrent/restarted bootstrap converges without duplicate accounts, categories, transactions, or snapshots. Existing owned accounts, categories, or transactions—including archived/deleted history—cause a permanent skipped marker and no synthetic ledger writes. During an interrupted seed, detected real additions or edits/archives/deletes of seeded resources abandon the remaining rows and preserve all existing data. The eligibility checks observe database snapshots; an ordinary user write racing immediately after a check can coexist with a synthetic row, but is never changed or deleted by seeding.

Disabling the setting stops future seeding and preserves the ledger. A completed/skipped/abandoned marker is not reset automatically. Use a separate fresh local test account for another demo; no cleanup endpoint or automatic deletion of user data is provided.

## Statement import runtime

Imports reuse the API MongoDB replica-set connection and existing authentication/BFF configuration. No new environment variable, public upload URL, filesystem mount, Redis queue or external service is required. `ImportOptions` is intentionally not configuration-bound: production defaults are two worker loops, one-second polling, 20-second renewal and one-minute cleanup. Test composition alone can lower timings or disable workers/cleanup. Do not invent `Imports__*` overrides; they have no binding.

Input caps and retention are product constants, not deployment knobs: decoded CSV 2 MiB, upload JSON 3 MiB, 5,000 records, 32 columns, header 200 characters, cell 4,096 characters; corrections 50 rows/256 KiB; persisted draft/approved payload 8 MiB. The upload BFF deadline is 20 seconds; other proxy routes retain five seconds. Raw/unconfirmed payload expires after 24 hours; failed retryable frozen rows have a seven-day window from confirmation. Active confirmed jobs are protected from draft expiry. See the [runbook](runbooks/statement-import.md) for quotas, recovery and privacy.
