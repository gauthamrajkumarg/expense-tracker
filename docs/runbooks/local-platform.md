# Local platform runbook

Run these commands from a fresh clone at the repository root. The Aspire AppHost is the authoritative local application model. Docker Compose is the portable fallback; keep its service topology aligned with AppHost. The Aspire dashboard is the preferred local view of service health, logs, and traces.

## Prerequisites and private settings

Install the .NET 10 SDK pinned by `backend/global.json`, Node.js 24.21.0, npm 11.20.0, and Docker with a running Docker engine. Aspire starts MongoDB in a container. Keep ports 3000 and 5000 available. The AppHost restores its .NET packages and runs `npm ci` for the web resource; the first start needs package access.

Set development-only Mongo credentials in the AppHost's .NET user-secrets store. Choose nonempty values and use URI-unreserved characters in the password because the connection string is a URI. These settings stay outside the repository:

```bash
dotnet user-secrets set "Parameters:mongodb-username" "local_user" --project backend/src/ExpenseTracker.AppHost
dotnet user-secrets set "Parameters:mongodb-password" "choose-a-private-password" --project backend/src/ExpenseTracker.AppHost
```

Replace the example password before running the commands. Never commit credentials, put them in `NEXT_PUBLIC_` variables, or paste connection strings into issues or CI logs. For direct standalone API/web development, copy the templates described in [configuration](../configuration.md); AppHost supplies their service connections when it owns the process.

## Aspire: normal development

Start the whole application with one command:

```bash
dotnet run --project backend/src/ExpenseTracker.AppHost --launch-profile http
```

Open the Aspire dashboard URL printed by the AppHost. It may include a local access token, so do not share the URL. Wait until MongoDB, API, and web are running. The fixed local service URLs are:

| Service | URL | Meaning |
| --- | --- | --- |
| Web | http://localhost:3000/ | Next.js is serving the UI |
| API liveness | http://localhost:5000/alive | API process responds, even if MongoDB is unavailable |
| API readiness | http://localhost:5000/health | API can authenticate and ping MongoDB |
| API status | http://localhost:5000/api/status | API route responds; it does not by itself prove MongoDB connectivity |
| API OpenAPI | http://localhost:5000/openapi/v1.json | Authoritative development HTTP contract |
| Web API proxy | http://localhost:3000/api/status | Same-origin web routing reaches the API |

To prove the API-to-Mongo path, request `/health` and expect HTTP 200, then compare the direct and proxied `/api/status` responses. A failed `/health` with a healthy `/alive` points to MongoDB connectivity or authentication. Use the dashboard to inspect service state and traces; the application continues running if telemetry export is unavailable.

Press Ctrl+C in the AppHost terminal to stop its resources gracefully. Its MongoDB data volume persists across normal stops. Remove that volume only when you deliberately want to discard local data.

## Docker Compose: portable fallback

Copy the committed template to the ignored `.env` file, then replace both sentinel values with private credentials. On macOS/Linux use `cp .env.example .env`; in PowerShell use `Copy-Item .env.example .env`. Use URI-unreserved characters for the password. The template values deliberately refuse to start MongoDB.

Start and build the four services:

```bash
docker compose up --build --detach --wait
docker compose ps
```

Compose publishes these ports:

| Compose service | Host port | Purpose |
| --- | --- | --- |
| `web` | 3000 | Next.js UI and same-origin `/api` proxy |
| `api` | 5000 | API HTTP routes and health probes |
| `mongodb` | None | Internal database connection only |
| `otel-collector` | 127.0.0.1:4317 | Local OTLP gRPC receiver |
| `otel-collector` | 127.0.0.1:4318 | Local OTLP HTTP receiver |

The `mongodb-data` named volume persists database contents. MongoDB must pass its authenticated health check before API starts; API readiness must pass before web starts. The `otel-collector` is independent and non-blocking for app startup.

Compose explicitly runs the API in `Development` so the direct `/openapi/v1.json` endpoint is available, matching Aspire. The reusable API image still defaults to `Production`; use this Compose file only for local development.

Check health and routing with `curl -fsS http://localhost:5000/alive`, `curl -fsS http://localhost:5000/health`, `curl -fsS http://localhost:5000/api/status`, and `curl -fsS http://localhost:3000/api/status`. Inspect bounded logs with:

```bash
docker compose logs --tail 80 mongodb api web otel-collector
```

The Collector debug exporter writes accepted telemetry to its logs; look for trace export records after requesting the application. Collector failure affects observability, not API or web readiness. A failed MongoDB health check usually means bad credentials or database startup; an API `/alive` success with `/health` failure means the API is up but MongoDB is not ready; a healthy API with failing web or `/api/status` proxy points to the web server or its `API_BASE_URL`; healthy services with no Collector trace export point to telemetry configuration or the exporter. Check `docker compose ps` before reading the relevant service's logs. Logs can contain sensitive operational data, so review them before sharing.

Stop normally with `docker compose down`. This removes the containers and network while preserving `mongodb-data`:

```bash
docker compose down
```

**Destructive:** `docker compose down --volumes` deletes this project's named MongoDB volume and all local database data. Use it only when you intend to reset the database and have any data you need backed up. The automated smoke runner uses an isolated project name and removes only its disposable CI volume.

## Local verification

Run static platform contracts with `python -m unittest discover tests/platform -v`. With Docker available, also run `docker compose --env-file .env.example config --quiet` and the isolated end-to-end smoke:

```bash
python scripts/smoke_local_platform.py --project-name expense-tracker-local-smoke --timeout-seconds 180 --remove-volumes
```

The smoke uses the ignored `.env`, checks the web, API readiness, proxy, and Collector trace export, then removes only its project resources. Stop the normal Compose project first because both publish ports 3000 and 5000. `--remove-volumes` is safe here only because the project name is dedicated to the disposable smoke run.
