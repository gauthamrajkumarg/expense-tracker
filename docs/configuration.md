# Environment configuration

The backend supports an ignored local JSON file for development and environment variables for deployment. The Next.js frontend uses an ignored `.env.local` file. Deployed values should come from the target platform's secret/configuration system.

For the primary Aspire workflow, store `Parameters:mongodb-username` and `Parameters:mongodb-password` in the AppHost's .NET user secrets (see the [local platform runbook](runbooks/local-platform.md)). AppHost injects the MongoDB connection and the web's server-only API URL. These development secrets stay outside the clone and must not be committed or placed in public frontend variables.

## Backend

| Configuration key | Environment variable | Required | Example | Purpose |
| --- | --- | --- | --- | --- |
| `MongoDb:ConnectionString` | `MongoDb__ConnectionString` | Yes | `mongodb://localhost:27017` | MongoDB connection string |
| `MongoDb:DatabaseName` | `MongoDb__DatabaseName` | Yes | `expense_tracker` | Application database name |
| `Authentication:Issuer` | `Authentication__Issuer` | Yes | `https://identity.example.test/realms/expense-tracker` | Exact trusted public token issuer |
| `Authentication:MetadataAddress` | `Authentication__MetadataAddress` | Yes | `https://identity.example.test/realms/expense-tracker/.well-known/openid-configuration` | Server-side discovery address |
| `Authentication:Audience` | `Authentication__Audience` | Yes | `expense-tracker-api` | Exact API audience |
| `KeycloakAdmin:BaseUrl` | `KeycloakAdmin__BaseUrl` | Yes | `https://identity.example.test` | Server-side Keycloak administration origin/base path |
| `KeycloakAdmin:Realm` | `KeycloakAdmin__Realm` | Yes | `expense-tracker` | Realm matching the public issuer |
| `KeycloakAdmin:ClientId` | `KeycloakAdmin__ClientId` | Yes | `expense-tracker-session-admin` | Backend-only service account client |
| `KeycloakAdmin:ClientSecret` | `KeycloakAdmin__ClientSecret` | Yes | Supply through the secret store | Backend-only administration credential |
| `ConnectionStrings:redis` | `ConnectionStrings__redis` | Yes | `localhost:6379` | StackExchange.Redis connection string for web-session revocation; production/local orchestration supplies authentication |

ASP.NET Core maps `__` to nested configuration sections. Environment variables and command-line arguments override values from `appsettings.Local.json`.

At startup, validation rejects missing or blank values with a configuration error that names the missing key. Connection strings must never be written to application logs.

Authentication and administration URLs require HTTPS outside Development. Aspire and Compose provide the API's private Redis connection alongside the backend administration credential. Redis connections are opened only when global logout runs, so ordinary bearer-token validation does not query Redis.

`POST /api/account/sessions/revoke-all` requires a valid bearer token and takes no identity input. It revokes that authenticated user's Keycloak sessions before atomically deleting the Redis user index `auth:{realm}:user:{subject}:sessions` and the indexed records `auth:{realm}:session:{sessionId}`. Success returns `204`. Invalid authentication returns `401`; a sixth attempt within the per-user one-minute window returns `429`; a dependency failure returns a safe `503` with `Retry-After: 5`. Rate-limited responses also include `Retry-After`. Repeat requests safely complete partial cleanup. The limiter is maintained per API process; shared enforcement across multiple replicas is deferred. Already-issued access tokens can remain valid until their configured expiry (the realm targets 15 minutes).

## Frontend

| Variable | Required | Example | Purpose |
| --- | --- | --- | --- |
| Browser API path | Not configurable | `/api` | Same-origin path used by the generated client in browser code |
| `API_BASE_URL` | Yes, at server startup | `http://localhost:5000` | Server-only upstream for Next.js API proxying |

Browser code must always use the relative `/api` path. The Next.js server proxies that path to `API_BASE_URL`, which Aspire or Compose supplies at runtime, allowing the same built web image digest to move between environments. Startup validation rejects a missing, blank, invalid, or credential-bearing absolute URL without disclosing its value. Image builds do not require this setting. Never add a `NEXT_PUBLIC_` API origin: Next.js would freeze it into browser-visible build output. Server-only values must remain unprefixed and must not cross the client boundary.

## Keycloak development realm

The version-controlled `deploy/keycloak/realms/expense-tracker-realm.json` defines the `expense-tracker` realm with the `user` role, self-registration, password recovery, and a 900-second access-token lifetime. Web and mobile access tokens include the `expense-tracker-api` audience. The export contains no human seed users or signing material. Its only user record is the non-human service account associated with `expense-tracker-session-admin`, which has no password or other user credentials. Keycloak represents service-account permission assignments as user records, so this record makes session revocation reproducible without manual permission provisioning. Password-recovery email delivery additionally requires environment-specific SMTP configuration; enabling the flow alone does not configure mail delivery.

| Variable | Required | Example | Purpose |
| --- | --- | --- | --- |
| `KEYCLOAK_WEB_CLIENT_SECRET` | At realm import | `__SET_IN_IGNORED_DOT_ENV__` | Confidential `expense-tracker-web` credential, held only by Keycloak and the Next.js server |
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

Edit the copied files if your local ports or database settings differ. Both destinations are ignored by Git.

For a standalone Development API, fill `KeycloakAdmin:ClientSecret` with the same private value supplied to the realm administration client and update `ConnectionStrings:redis` with the local Redis host, port, and password. The example intentionally leaves the administration secret blank and cannot start without it. Aspire and Compose inject these values automatically. Ordinary Production startup also requires explicit HTTPS authentication and administration URLs from the table above.

For the Compose fallback, copy the root `.env.example` to an ignored `.env` and replace both `MONGO_ROOT_USERNAME` and `MONGO_ROOT_PASSWORD` sentinels. MongoDB refuses to start with the example values. Use URI-unreserved password characters until URL encoding is configured. Do not share `.env` or rendered Compose output, which can contain the authenticated connection string. Normal `docker compose down` preserves the named database volume; `docker compose down --volumes` is destructive and erases its data. See the runbook for the exact startup and stop commands.

## Deployment

Supply `MongoDb__ConnectionString` and `MongoDb__DatabaseName` to the API and `API_BASE_URL` to the web server through the deployment environment. The web server forwards the browser's same-origin `/api` traffic; do not rebuild the web image per environment. Use the platform's secret store for the MongoDB connection string and normal configuration for non-secret values. Environment variables take precedence over local JSON; do not deploy `appsettings.Local.json` or frontend local environment files.
