# Local platform runbook

Run these commands from a fresh clone at the repository root. The Aspire AppHost is the authoritative local application model. Docker Compose is the portable fallback; keep its service topology aligned with AppHost. The Aspire dashboard is the preferred local view of service health, logs, and traces.

## Prerequisites and private settings

Install the .NET 10 SDK pinned by `backend/global.json`, Node.js 24.21.0, npm 11.20.0, and Docker with a running Docker engine. Aspire starts MongoDB, PostgreSQL, Redis, and Keycloak in containers. Keep ports 3000, 5000, and 8080 available. The AppHost restores its .NET packages and runs `npm ci` for the web resource; the first start needs package access.

Set development-only credentials in the AppHost's .NET user-secrets store. Generate distinct, nonempty values. Use URI-unreserved characters (`A-Z`, `a-z`, `0-9`, `-`, `.`, `_`, `~`) for MongoDB and Redis passwords because their connection strings are URIs. Generate the session encryption key as 32 random bytes encoded as 64 hexadecimal characters. These settings stay outside the repository:

```bash
dotnet user-secrets set "Parameters:mongodb-username" "local_user" --project backend/src/ExpenseTracker.AppHost
dotnet user-secrets set "Parameters:mongodb-password" "choose-a-private-password" --project backend/src/ExpenseTracker.AppHost
dotnet user-secrets set "Parameters:keycloak-db-password" "choose-a-private-db-password" --project backend/src/ExpenseTracker.AppHost
dotnet user-secrets set "Parameters:keycloak-admin-password" "choose-a-private-admin-password" --project backend/src/ExpenseTracker.AppHost
dotnet user-secrets set "Parameters:keycloak-web-client-secret" "choose-a-private-web-secret" --project backend/src/ExpenseTracker.AppHost
dotnet user-secrets set "Parameters:keycloak-session-admin-client-secret" "choose-a-private-service-secret" --project backend/src/ExpenseTracker.AppHost
dotnet user-secrets set "Parameters:redis-password" "choose-a-private-redis-password" --project backend/src/ExpenseTracker.AppHost
dotnet user-secrets set "Parameters:session-encryption-key" "replace-with-64-random-hexadecimal-characters" --project backend/src/ExpenseTracker.AppHost
```

Replace every example secret before running the commands. The dedicated PostgreSQL user defaults to `keycloak` and the bootstrap Keycloak admin username is `admin`. Never commit credentials, put them in `NEXT_PUBLIC_` variables, or paste connection strings into issues or CI logs. For direct standalone API/web development, copy the templates described in [configuration](../configuration.md); AppHost supplies their service connections when it owns the process.

AppHost uses the first-party PostgreSQL and Redis hosting packages at 13.5.4. The first-party Keycloak hosting integration is preview-only for this release and is pinned to `13.5.4-preview.1.26464.4`; its use is localized in AppHost. Both orchestration models pin Keycloak 26.6.3, PostgreSQL 17.11 (Bookworm), and Redis 8.2.7 (Alpine).

## Aspire: normal development

Start the whole application with one command:

```bash
dotnet run --project backend/src/ExpenseTracker.AppHost --launch-profile http
```

Open the Aspire dashboard URL printed by the AppHost. It may include a local access token, so do not share the URL. Wait until PostgreSQL, Redis, Keycloak, MongoDB, API, and web are running. The fixed local service URLs are:

| Service         | URL                                                                           | Meaning                                                              |
| --------------- | ----------------------------------------------------------------------------- | -------------------------------------------------------------------- |
| Web             | http://localhost:3000/                                                        | Next.js is serving the UI                                            |
| Keycloak        | http://localhost:8080/                                                        | Development identity server and admin console                        |
| Realm discovery | http://localhost:8080/realms/expense-tracker/.well-known/openid-configuration | Browser-reachable issuer and provider metadata                       |
| API liveness    | http://localhost:5000/alive                                                   | Process responds independently of external services                  |
| API readiness   | http://localhost:5000/health                                                  | API can authenticate to a writable, transaction-capable MongoDB replica set |
| API status      | http://localhost:5000/api/status                                              | API route responds; it does not by itself prove MongoDB connectivity |
| API OpenAPI     | http://localhost:5000/openapi/v1.json                                         | Authoritative development HTTP contract                              |
| Web liveness    | http://localhost:3000/health/live                                             | Web process responds independently of external services              |
| Web readiness   | http://localhost:3000/health/ready                                            | Redis and exact-issuer OIDC metadata/JWKS work                       |
| Web API proxy   | http://localhost:3000/api/status                                              | Requires an authenticated server session; signed out returns 401     |

Request API `/health` and web `/health/ready` and expect HTTP 200, then sign in before checking the protected proxied `/api/status`. Failed readiness with healthy liveness points to MongoDB, provider metadata/JWKS or web Redis dependencies. Probes use bounded fresh checks and fixed safe responses. Use the dashboard to inspect service state and traces; telemetry export availability does not gate the application. See the [authentication operating guide](authentication.md) for exact login/logout, provider smoke and native-device acceptance.

Press Ctrl+C in the AppHost terminal to stop its resources gracefully. The `mongodb-data`, `keycloak-postgres-data`, and `redis-data` named volumes persist across normal stops. PostgreSQL owns Keycloak identities; Redis uses append-only persistence with an every-second fsync and may lose the latest second of writes on an abrupt host failure. Remove volumes only when you deliberately want to discard their local data.

## Docker Compose: portable fallback

Copy the committed template to the ignored `.env` file, then replace every sentinel with private credentials and the encryption key. On macOS/Linux use `cp .env.example .env`; in PowerShell use `Copy-Item .env.example .env`. Use URI-unreserved characters for MongoDB and Redis passwords. Missing or empty secrets fail Compose interpolation; template sentinel values deliberately refuse to start MongoDB, PostgreSQL, Redis, and Keycloak. The two Task 1 client-secret variable names are passed unchanged to Keycloak's realm import and their owning application.

Start and build the seven services:

```bash
docker compose up --build --detach --wait
docker compose ps
```

Compose publishes these ports:

| Compose service     | Host port      | Purpose                                                 |
| ------------------- | -------------- | ------------------------------------------------------- |
| `web`               | 3000           | Next.js UI and same-origin `/api` proxy                 |
| `api`               | 5000           | API HTTP routes and health probes                       |
| `mongodb`           | None           | Internal database connection only                       |
| `keycloak-postgres` | None           | Internal identity database only                         |
| `redis`             | None           | Internal authenticated web-session store only           |
| `keycloak`          | 127.0.0.1:8080 | Browser login, discovery, and development admin console |
| `otel-collector`    | 127.0.0.1:4317 | Local OTLP gRPC receiver                                |
| `otel-collector`    | 127.0.0.1:4318 | Local OTLP HTTP receiver                                |

The three named data volumes preserve application data, identity data, and web sessions. Keycloak waits for PostgreSQL readiness; API waits for MongoDB and Keycloak; web waits for API, Redis, and Keycloak. Keycloak readiness checks the private management endpoint at port 9000 using Bash TCP support because its image has no curl. That port is not published in Compose. Redis readiness requires an authenticated `PING`. The `otel-collector` is independent and non-blocking for app startup.

Both models mount `deploy/keycloak/realms` read-only and import the realm on initial startup. Keycloak skips importing a realm that already exists in PostgreSQL, so changing the import file or secret environment variables does not rotate existing client credentials. Update those clients explicitly in the local administration console, or intentionally reset the identity database after backing up needed data. Bootstrap admin credentials also only create the initial admin. Never use this development topology or its HTTP endpoints in production.

The issuer remains `http://localhost:8080/realms/expense-tracker`, matching browser login and the web callback `http://localhost:3000/auth/callback`. Compose processes reach discovery and administration at `http://keycloak:8080`; Keycloak's dynamic backchannel setting supplies internal token/JWKS endpoints while preserving the public issuer and browser authorization endpoint. Aspire resolves those server endpoints from the resource model. Always open the web UI at `localhost`, rather than another host alias, so the callback/origin contract agrees.

API receives `Authentication__Issuer`, `Authentication__MetadataAddress`, `Authentication__Audience`, `KeycloakAdmin__BaseUrl/Realm/ClientId/ClientSecret` and the private Redis connection for global logout. Web receives `OIDC_ISSUER`, `OIDC_DISCOVERY_URL`, `OIDC_CLIENT_ID`, `OIDC_CLIENT_SECRET`, `OIDC_REDIRECT_URI`, `APP_ORIGIN`, `REDIS_URL`, and `SESSION_ENCRYPTION_KEY`. The session-administration credential belongs only to API; web's OIDC secret belongs only to web. API's ordinary bearer validation/readiness does not query Redis. Both applications implement dependency-aware readiness while preserving independent liveness.

Compose explicitly runs the API in `Development` so the direct `/openapi/v1.json` endpoint is available, matching Aspire. The reusable API image still defaults to `Production`; use this Compose file only for local development.

Check health and routing with `curl -fsS http://localhost:5000/alive`, `curl -fsS http://localhost:5000/health`, `curl -fsS http://localhost:5000/api/status`, and `curl -fsS http://localhost:3000/health/ready`. The web `/api/status` requires a real signed-in cookie and normally returns 401 to a signed-out client. Inspect bounded logs privately with:

```bash
docker compose logs --tail 80 mongodb keycloak-postgres redis keycloak api web otel-collector
```

The Collector debug exporter writes accepted telemetry to its logs; look for trace export records after requesting the application. Collector failure affects observability, not API or web readiness. An API `/alive` success with `/health` failure means MongoDB or exact-issuer provider metadata/JWKS is unavailable; a healthy API with failing web readiness points to Redis or the web provider settings. A signed-in proxy failure can also indicate `API_BASE_URL`. Healthy services with no Collector trace export point to telemetry configuration or the exporter. Check `docker compose ps` before reading the relevant service's logs. Never share raw provider bodies, cookies, bearer values, subjects or callback queries; automated diagnostics emit only fixed categories.

If identity startup fails, check PostgreSQL readiness and private credentials, then Keycloak logs and realm discovery. A Redis health failure points to its password or persistence storage. Keycloak must be healthy before API/web can start. Avoid printing a fully rendered Compose configuration using real `.env` secrets, since it contains expanded credentials.

Stop normally with `docker compose down`. This removes the containers and network while preserving all three named data volumes:

```bash
docker compose down
```

**Destructive:** `docker compose down --volumes` deletes this project's MongoDB, PostgreSQL, and Redis volumes, including identities and sessions. Use it only when you intend to reset all local data and have any data you need backed up. The automated smoke runner uses an isolated project name and removes only its disposable CI volumes.

## Local verification

Run platform contracts with `python -m unittest discover tests/platform -v` and AppHost contracts with `dotnet test backend/tests/ExpenseTracker.AppHost.Tests/ExpenseTracker.AppHost.Tests.csproj`. The Python Compose rendering gate explicitly skips locally if Docker is absent and requires Docker in CI; source contracts do not prove container startup. With Docker available, also run `docker compose --env-file .env.example config --quiet` and the isolated end-to-end smoke:

```bash
python scripts/smoke_local_platform.py --project-name expense-tracker-local-smoke --timeout-seconds 600 --remove-volumes
```

The complete smoke uses disposable ignored `.env` settings and checks live/ready routes, authenticated web login/proxy/refresh/current logout/global logout, Redis cleanup and cross-user preservation, native provider callback, refresh/disable invalidation, identity persistence, dependency outage/recovery and sanitized telemetry. It removes only its project resources. Stop the normal Compose project first because both publish ports 3000, 5000, and 8080. `--remove-volumes` is safe here only because the project name is dedicated to the disposable smoke run. Raw service logs are inspected privately and never printed as failure artifacts. The [authentication operating guide](authentication.md) distinguishes cached-image automatic tests, forced live mode, unavailable prerequisites and remaining physical-device acceptance.
