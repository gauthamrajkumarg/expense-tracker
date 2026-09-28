# Sprint 0 Local Orchestration and OpenTelemetry Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Deliver an Aspire-first, Docker Compose-compatible local platform where the Next.js web app reaches an ASP.NET Core API, the API proves authenticated MongoDB connectivity, and both server runtimes emit vendor-neutral OpenTelemetry.

**Architecture:** `ExpenseTracker.AppHost` is the authoritative development topology and the root `compose.yaml` is a hand-maintained portable equivalent. The API composes MongoDB through Infrastructure and exposes independent liveness/readiness endpoints; the web app preserves same-origin `/api` requests through a validated server-only rewrite. An OpenTelemetry Collector is default-on but fail-open, while automated contract and smoke tests prevent Aspire/Compose drift.

**Tech Stack:** .NET 10, ASP.NET Core/Kestrel, Aspire AppHost and Service Defaults, MongoDB.Driver, Next.js 16/React 19/TypeScript, OpenTelemetry JS SDK/OTLP exporters, Docker Compose, OpenTelemetry Collector, xUnit, Vitest, Python 3 standard library, GitHub Actions.

**Spec:** `docs/superpowers/specs/2026-09-26-local-orchestration-design.md`

## Global Constraints

- Aspire is authoritative; Compose must expose the same service names, dependency order, configuration keys, health paths, ports, persistence, and OTLP wiring.
- The configuration contract is exactly `MongoDb__ConnectionString`, `MongoDb__DatabaseName`, `API_BASE_URL`, `OTEL_SERVICE_NAME`, and `OTEL_EXPORTER_OTLP_ENDPOINT`, plus standard runtime/protocol variables.
- `/alive` is process-only liveness; `/health` is readiness and returns HTTP 503 when the bounded MongoDB ping fails.
- Browser code uses relative `/api` URLs and must never receive `API_BASE_URL`, a MongoDB connection string, credentials, or private configuration.
- The Collector is default-on but never an application availability dependency; exporter failure must be bounded and fail-open.
- MongoDB authentication is enabled, credentials remain in ignored local configuration, and normal `docker compose down` preserves the named volume.
- API and web images are multi-stage, non-root, runtime-configured, graceful-shutdown capable, and contain no local configuration or development data.
- No product collections, repositories, migrations, seed data, authentication, Kubernetes/Helm, heavy observability backend, browser telemetry, or production secret machinery belongs in this story.

## Review Focus

- A missing, blank, malformed, or credential-bearing required setting fails safely without echoing its value.
- MongoDB loss after startup keeps `/alive` healthy while `/health` changes to 503 within the probe timeout.
- An `API_BASE_URL` with a trailing slash produces exactly one `/api` segment and never becomes a `NEXT_PUBLIC_*` value.
- Collector absence or restart does not block API/web startup or change their health state.
- Smoke cleanup is bounded and project-scoped; it cannot remove a developer's normal Compose volume unless destructive cleanup is explicitly selected.

---

### Task 1: MongoDB Boundary and Independent API Health

**Files:**
- Create: `backend/src/ExpenseTracker.Application/Abstractions/IDataStoreReadiness.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Persistence/MongoDbReadiness.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/DependencyInjection.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/ExpenseTracker.Infrastructure.csproj`
- Modify: `backend/src/ExpenseTracker.Api/Program.cs`
- Modify: `backend/ExpenseTracker.sln`
- Create: `backend/tests/ExpenseTracker.IntegrationTests/ExpenseTracker.IntegrationTests.csproj`
- Create: `backend/tests/ExpenseTracker.IntegrationTests/ApiHealthTests.cs`
- Create: `backend/tests/ExpenseTracker.IntegrationTests/TestApiFactory.cs`

**Interfaces:**
- Consumes: existing `MongoDbOptions` bound from the `MongoDb` configuration section.
- Produces: `IDataStoreReadiness.CheckAsync(CancellationToken) -> Task<bool>`; `DependencyInjection.AddInfrastructure(IServiceCollection, IConfiguration) -> IServiceCollection`; GET `/alive`; GET `/health`; GET `/api/status` returning an application status payload used by the frontend smoke test.

- [ ] **Step 1: Add failing integration tests for health semantics**

  In `ApiHealthTests`, replace `IDataStoreReadiness` through `TestApiFactory` and assert: a successful probe yields 200 from both endpoints; a failed probe yields 503 from `/health` but 200 from `/alive`; a cancelled/slow probe completes within the configured five-second timeout; `/api/status` returns 200 without exposing configuration. Also retain tests for missing and blank `MongoDb` settings and assert exception messages name keys but not supplied values.

- [ ] **Step 2: Run the focused tests and verify failure**

  Run: `dotnet test backend/tests/ExpenseTracker.IntegrationTests/ExpenseTracker.IntegrationTests.csproj --filter "FullyQualifiedName~ApiHealthTests"`

  Expected: FAIL because the test project, readiness interface, Infrastructure registration, and endpoint behavior do not yet exist.

- [ ] **Step 3: Implement the minimal MongoDB connectivity boundary**

  Add MongoDB.Driver to Infrastructure only. Implement `MongoDbReadiness` with `IMongoDatabase.RunCommandAsync<BsonDocument>` using `{ ping: 1 }` and the caller's cancellation token. `AddInfrastructure` must validate the two required settings, create the client/database registrations, and register the readiness service without logging configuration values.

- [ ] **Step 4: Map liveness, readiness, and status in the API composition root**

  Register a readiness health check named `mongodb` that calls `IDataStoreReadiness` with a five-second bound and is not tagged `live`; register a constant `self` check tagged `live`. Map `/health` to all checks, `/alive` to only `live`, and `/api/status` to a small static response. Filter `/health` and `/alive` from routine tracing in the later Service Defaults task.

- [ ] **Step 5: Run backend verification**

  Run: `dotnet test backend/ExpenseTracker.sln`

  Expected: PASS, including existing configuration precedence/startup checks and all new health tests.

- [ ] **Step 6: Commit**

  Run: `git add backend && git commit -m "feat(api): add MongoDB readiness boundary"`

### Task 2: Service Defaults and Vendor-Neutral API Telemetry

**Files:**
- Create: `backend/src/ExpenseTracker.ServiceDefaults/ExpenseTracker.ServiceDefaults.csproj`
- Create: `backend/src/ExpenseTracker.ServiceDefaults/Extensions.cs`
- Modify: `backend/src/ExpenseTracker.Api/ExpenseTracker.Api.csproj`
- Modify: `backend/src/ExpenseTracker.Api/Program.cs`
- Modify: `backend/ExpenseTracker.sln`
- Create: `backend/tests/ExpenseTracker.IntegrationTests/ServiceDefaultsTests.cs`

**Interfaces:**
- Consumes: Task 1 health registrations and endpoint paths.
- Produces: `AddServiceDefaults<TBuilder>(this TBuilder) -> TBuilder`; `ConfigureOpenTelemetry<TBuilder>(this TBuilder) -> TBuilder`; `MapDefaultEndpoints(this WebApplication) -> WebApplication`, preserving `/health` and `/alive` in all local container environments.

- [ ] **Step 1: Add failing tests for Service Defaults policy**

  Assert that development and container-hosted API instances expose both health paths, OTLP configuration is optional/fail-open, service name defaults to `expense-tracker-api`, and health route activities are excluded from ASP.NET Core tracing. Assert no telemetry configuration serializes request headers, connection strings, or health response bodies.

- [ ] **Step 2: Run the focused tests and verify failure**

  Run: `dotnet test backend/tests/ExpenseTracker.IntegrationTests/ExpenseTracker.IntegrationTests.csproj --filter "FullyQualifiedName~ServiceDefaultsTests"`

  Expected: FAIL because Service Defaults is absent.

- [ ] **Step 3: Add the template-shaped Service Defaults project**

  Keep this project limited to OpenTelemetry, service discovery, HTTP resilience, default health registration, and endpoint mapping. Configure ASP.NET Core, HttpClient, runtime, and process instrumentation; add OTLP only when `OTEL_EXPORTER_OTLP_ENDPOINT` is present; exclude `/health` and `/alive` spans. Use bounded exporter queues and never make exporter connectivity a health check.

- [ ] **Step 4: Wire the API through `builder.AddServiceDefaults()` and `app.MapDefaultEndpoints()`**

  Remove duplicate endpoint mapping while preserving the MongoDB readiness registration from Task 1. Set the default service name without overriding an explicit `OTEL_SERVICE_NAME`.

- [ ] **Step 5: Run formatting, build, and tests**

  Run: `dotnet format backend/ExpenseTracker.sln --verify-no-changes && dotnet build backend/ExpenseTracker.sln --no-restore && dotnet test backend/ExpenseTracker.sln --no-build`

  Expected: all commands exit 0.

- [ ] **Step 6: Commit**

  Run: `git add backend && git commit -m "feat(api): add service defaults and OpenTelemetry"`

### Task 3: Next.js Same-Origin API Boundary and Server Telemetry

**Files:**
- Create: `frontend/src/config/server.ts`
- Create: `frontend/src/config/server.test.ts`
- Create: `frontend/src/instrumentation.ts`
- Create: `frontend/src/instrumentation.test.ts`
- Modify: `frontend/next.config.ts`
- Modify: `frontend/package.json`
- Modify: `frontend/package-lock.json`
- Modify: `frontend/.env.example`

**Interfaces:**
- Consumes: API path `/api/status`, `API_BASE_URL`, `OTEL_SERVICE_NAME`, and `OTEL_EXPORTER_OTLP_ENDPOINT`.
- Produces: `readServerConfig(env: NodeJS.ProcessEnv) -> { apiBaseUrl: URL }`; `createApiRewrite(apiBaseUrl: URL) -> { source: string; destination: string }`; Next rewrite `/api/:path*` to `<API_BASE_URL>/api/:path*`; `register() -> Promise<void>` for Node-only telemetry.

- [ ] **Step 1: Add failing server configuration and rewrite tests**

  Cover missing, blank, relative, non-HTTP(S), credential-bearing, query-bearing, and fragment-bearing `API_BASE_URL` values. Cover both trailing-slash forms and assert destination is exactly `http://api:8080/api/:path*`. Scan serialized Next config and client environment for absence of `API_BASE_URL` and any `NEXT_PUBLIC_API*` key.

- [ ] **Step 2: Run the focused frontend tests and verify failure**

  Run: `npm --prefix frontend test -- --run src/config/server.test.ts src/instrumentation.test.ts`

  Expected: FAIL because the server config and instrumentation modules do not exist.

- [ ] **Step 3: Implement server-only validation and the rewrite**

  Normalize only the origin plus optional base pathname, reject credentials/query/fragment, strip trailing slashes, and preserve `/api/:path*`. Set `output: "standalone"` for the later runtime image. Do not export the validated URL from any client-importable module.

- [ ] **Step 4: Add Node-runtime OpenTelemetry**

  Register the OpenTelemetry Node SDK only when `NEXT_RUNTIME === "nodejs"`. Configure OTLP trace, metric, and log exporters with bounded batch/periodic processors; use `expense-tracker-web` unless `OTEL_SERVICE_NAME` is explicit; bridge structured server records without request bodies, financial fields, headers, or environment values; and leave the browser runtime uninstrumented. Missing or unreachable Collector configuration must not fail server startup.

- [ ] **Step 5: Run frontend quality gates**

  Run: `npm --prefix frontend run format:check && npm --prefix frontend run lint && npm --prefix frontend run typecheck && npm --prefix frontend test -- --run && npm --prefix frontend run build`

  Expected: all commands exit 0.

- [ ] **Step 6: Commit**

  Run: `git add frontend && git commit -m "feat(web): add same-origin API proxy and telemetry"`

### Task 4: Aspire Authoritative Application Model

**Files:**
- Create: `backend/src/ExpenseTracker.AppHost/ExpenseTracker.AppHost.csproj`
- Create: `backend/src/ExpenseTracker.AppHost/AppHost.cs`
- Create: `backend/src/ExpenseTracker.AppHost/Properties/launchSettings.json`
- Modify: `backend/ExpenseTracker.sln`
- Create: `backend/tests/ExpenseTracker.AppHost.Tests/ExpenseTracker.AppHost.Tests.csproj`
- Create: `backend/tests/ExpenseTracker.AppHost.Tests/AppHostContractTests.cs`

**Interfaces:**
- Consumes: API project, frontend `npm run dev`, `MongoDb__ConnectionString`, `MongoDb__DatabaseName`, `API_BASE_URL`, and Task 1 health paths.
- Produces: Aspire resources named exactly `mongodb`, `api`, and `web`; MongoDB secret parameters and persistent data volume; ordering `mongodb -> api -> web`; Aspire dashboard development telemetry.

- [ ] **Step 1: Add failing AppHost contract tests**

  Using Aspire.Hosting.Testing, assert exact resource names, references, health checks, and `WaitFor` relationships. Assert MongoDB credentials are secret parameters, the database has persistent storage, API receives both Mongo keys, web receives `API_BASE_URL`, and neither app waits for a telemetry resource.

- [ ] **Step 2: Run the AppHost tests and verify failure**

  Run: `dotnet test backend/tests/ExpenseTracker.AppHost.Tests/ExpenseTracker.AppHost.Tests.csproj`

  Expected: FAIL because AppHost is absent.

- [ ] **Step 3: Implement the authoritative AppHost graph**

  Add MongoDB with authentication, a named data volume, and a database resource; add the API project with reference/wait and HTTP health checks; add the frontend as an npm resource from `../../../../frontend`, expose port 3000, inject the API HTTP endpoint, and wait for API readiness. Use AppHost/dashboard telemetry rather than adding a heavy backend.

- [ ] **Step 4: Verify AppHost tests and solution build**

  Run: `dotnet test backend/tests/ExpenseTracker.AppHost.Tests/ExpenseTracker.AppHost.Tests.csproj && dotnet build backend/ExpenseTracker.sln`

  Expected: PASS and build exits 0.

- [ ] **Step 5: Commit**

  Run: `git add backend && git commit -m "feat(dev): add Aspire application model"`

### Task 5: Hardened Application Images and Compose Fallback

**Files:**
- Create: `backend/Dockerfile`
- Create: `frontend/Dockerfile`
- Create: `.dockerignore`
- Create: `compose.yaml`
- Create: `.env.example`
- Create: `deploy/otel-collector.yaml`
- Create: `tests/platform/test_contract.py`

**Interfaces:**
- Consumes: `web`, `api`, and `mongodb` contracts from Tasks 1-4.
- Produces: default Compose services exactly `web`, `api`, `mongodb`, `otel-collector`; host ports 3000 and 5000; named volume `mongodb-data`; OTLP gRPC/HTTP receiver ports 4317/4318; `load_compose_contract(path: Path) -> ComposeContract` in the platform test module.

- [ ] **Step 1: Add failing static topology tests**

  Invoke `docker compose --env-file .env.example config --format json` and parse its output plus Collector YAML. Assert exact services, Mongo authentication and health check, `mongodb-data`, health-gated `mongodb -> api -> web`, API/web health commands, direct ports, server-only API URL, OTLP injection, Collector `memory_limiter` then `batch` processors and `debug` exporter, and no app dependency on Collector. Assert no literal credential or authenticated connection string is committed.

- [ ] **Step 2: Run the platform contract tests and verify failure**

  Run: `python -m unittest tests.platform.test_contract -v`

  Expected: FAIL because images and topology files do not exist.

- [ ] **Step 3: Add multi-stage non-root Dockerfiles**

  Build the API from the pinned .NET 10 SDK into the ASP.NET 10 runtime and the web app from the pinned Node/npm lockfile into Next standalone output. Add only the minimal health probe dependency, switch to a non-root runtime user, set graceful stop behavior, and ensure runtime writes use temporary/cache locations rather than application directories.

- [ ] **Step 4: Add Compose, local environment template, and Collector configuration**

  Use runtime interpolation from ignored `.env`; never commit a usable credential. Mongo health must authenticate. API health must call `/health`, web health must call its root, dependencies must use `condition: service_healthy`, and Collector must be default-on/fail-open. Pin every image to a reviewed release tag and document that dependency updates are deliberate.

- [ ] **Step 5: Verify static contracts and image runtime identity**

  Run: `docker compose --env-file .env.example config --quiet && python -m unittest tests.platform.test_contract -v && docker compose --env-file .env.example build && docker run --rm --entrypoint id expense-tracker-api && docker run --rm --entrypoint id expense-tracker-web`

  Expected: config/tests/build pass; both `id` outputs show a non-zero UID.

- [ ] **Step 6: Commit**

  Run: `git add .dockerignore .env.example compose.yaml deploy backend/Dockerfile frontend/Dockerfile tests/platform && git commit -m "feat(platform): add portable local Compose topology"`

### Task 6: Bounded End-to-End Smoke Automation

**Files:**
- Create: `scripts/smoke_local_platform.py`
- Create: `tests/platform/test_smoke_runner.py`
- Modify: `compose.yaml`

**Interfaces:**
- Consumes: Compose project, web port 3000, API port 5000, `/alive`, `/health`, `/api/status`, and Collector service logs.
- Produces: `LocalPlatformSmoke(project_name: str, remove_volumes: bool = False)`; CLI flags `--project-name`, `--timeout-seconds`, and explicit `--remove-volumes`; exit 0 only after all six spec smoke checks pass.

- [ ] **Step 1: Add failing unit tests for the smoke runner**

  Mock subprocess and HTTP boundaries. Assert exponential bounded polling rather than fixed sleeps, project-scoped Compose commands, diagnostics on timeout, Collector acceptance evidence, cleanup in `finally`, default cleanup without `--volumes`, and `--volumes` only when explicitly selected.

- [ ] **Step 2: Run the smoke-runner tests and verify failure**

  Run: `python -m unittest tests.platform.test_smoke_runner -v`

  Expected: FAIL because the runner does not exist.

- [ ] **Step 3: Implement the cross-platform smoke CLI**

  Start with `docker compose --project-name <name> up --build --detach --wait`; poll with a total timeout; verify web root, direct API liveness/readiness, web `/api/status`, and Collector debug-export log evidence. On any failure capture `docker compose ps` plus bounded service logs, then always run project-scoped `down --remove-orphans`, preserving volumes by default.

- [ ] **Step 4: Run unit and real smoke verification**

  Run: `python -m unittest discover tests/platform -v && python scripts/smoke_local_platform.py --project-name expense-tracker-ci --timeout-seconds 180 --remove-volumes`

  Expected: the five live topology checks report PASS, diagnostic/cleanup behavior is exercised, and exit code is 0.

- [ ] **Step 5: Commit**

  Run: `git add scripts tests/platform compose.yaml && git commit -m "test(platform): add bounded local topology smoke test"`

### Task 7: CI Gates and Fresh-Clone Documentation

**Files:**
- Create: `.github/workflows/platform-ci.yml`
- Modify: `.github/workflows/backend-ci.yml`
- Modify: `.github/workflows/frontend-ci.yml`
- Modify: `README.md`
- Modify: `docs/development.md`
- Modify: `docs/configuration.md`
- Modify: `backend/README.md`
- Create: `docs/runbooks/local-platform.md`

**Interfaces:**
- Consumes: all build/test/smoke commands from Tasks 1-6.
- Produces: required CI jobs `backend`, `frontend`, `platform-contract`, `container-build`, and `compose-smoke`; documented Aspire-first and Compose-fallback workflows.

- [ ] **Step 1: Add CI path filters and bounded platform jobs**

  Run fast backend/frontend/static contracts for relevant changes. Run both Docker builds and the isolated Compose smoke for Dockerfiles, orchestration, startup, health, telemetry, or dependency changes. Set timeouts, upload Compose status/logs on failure, and always perform project-scoped cleanup with disposable CI volumes.

- [ ] **Step 2: Document the primary Aspire workflow**

  Include prerequisites, one start command, dashboard and service URLs, configuration/secret setup, health meanings, API-to-Mongo proof, graceful stop, and troubleshooting. State that Aspire is authoritative and its dashboard is the preferred local telemetry view.

- [ ] **Step 3: Document the Compose fallback and safety behavior**

  Include `.env.example` copying, start/build, port table, health inspection, Collector debug output, named-volume persistence, safe stop, and an explicit destructive warning for `docker compose down --volumes`. Explain that Collector failure is non-blocking and how to distinguish database, API, web, and exporter failures.

- [ ] **Step 4: Run the complete repository verification matrix**

  Run: `dotnet format backend/ExpenseTracker.sln --verify-no-changes && dotnet build backend/ExpenseTracker.sln && dotnet test backend/ExpenseTracker.sln --no-build && npm --prefix frontend run format:check && npm --prefix frontend run lint && npm --prefix frontend run typecheck && npm --prefix frontend test -- --run && npm --prefix frontend run build && python -m unittest discover tests/platform -v && docker compose --env-file .env.example config --quiet`

  Expected: all commands exit 0.

- [ ] **Step 5: Run a final clean Compose smoke**

  Run: `python scripts/smoke_local_platform.py --project-name expense-tracker-final --timeout-seconds 180 --remove-volumes`

  Expected: web, direct API, Mongo-backed readiness, same-origin proxy, and Collector acceptance all pass; containers, network, and isolated volume are removed.

- [ ] **Step 6: Commit**

  Run: `git add .github README.md docs backend/README.md && git commit -m "docs(platform): add CI and local orchestration runbook"`

### Task 8: Final Contract Audit and PR Readiness

**Files:**
- Modify only files required by failures found in this audit.

**Interfaces:**
- Consumes: every interface and verification command above.
- Produces: one reviewable branch satisfying issue #4 with no deferred code TODOs and no scope expansion.

- [ ] **Step 1: Audit Aspire/Compose parity against the approved spec**

  Check exact resource names, configuration keys, dependency gates, health paths, ports, named volume, secret handling, and OTLP behavior. Record no exception unless the spec is amended and approved.

- [ ] **Step 2: Audit boundaries and non-goals**

  Confirm Domain/Application have no MongoDB.Driver reference; Service Defaults contains no business/database model; client bundles contain no private origin; no product persistence, Kubernetes/Helm, heavy observability backend, or browser telemetry was introduced.

- [ ] **Step 3: Re-run all application, platform, image, and smoke gates from a clean checkout state**

  Expected: every Task 7 command and the final smoke exit 0 with fresh output captured for the PR.

- [ ] **Step 4: Request code review and address only relevant MVP-blocking findings**

  Use `superpowers:requesting-code-review`. Fix correctness, security, portability, and acceptance-criteria issues; reply to and explicitly dismiss irrelevant or low-priority scope-expanding suggestions, consistent with the repository's PR policy.

- [ ] **Step 5: Commit any audit fixes**

  Run: `git add <only-audited-files> && git commit -m "fix(platform): address orchestration review findings"`

- [ ] **Step 6: Prepare the PR for user-only approval**

  Push the branch and open a PR to `develop` linked to issue #4. Ensure CI is green, all review comments are fixed or replied to as irrelevant, and assign the PR to `gauthamrajkumarg`; do not approve or merge it.

