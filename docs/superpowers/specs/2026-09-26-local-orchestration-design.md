# Sprint 0 Local Orchestration and OpenTelemetry Design

**Status:** Approved design for implementation planning  
**Date:** 2026-09-26  
**Issue:** #4 — Establish bounded MongoDB local orchestration and OpenTelemetry baseline

## Purpose

Deliver a reproducible local platform for the Expense Tracker web application, ASP.NET Core API, MongoDB, and development telemetry. Aspire is the authoritative developer experience; Docker Compose is a portable fallback with the same application-facing contracts. This story establishes connectivity, health, configuration, container, and telemetry foundations without introducing product persistence models or production deployment machinery.

## Success Criteria

- A fresh clone can start the complete local topology through Aspire or Docker Compose using documented commands.
- Both modes expose the web application on port 3000 and a direct API endpoint for OpenAPI, health inspection, and debugging.
- Browser application traffic uses the web application's same-origin `/api` boundary; browser code never receives an environment-specific API origin.
- The API accesses MongoDB only through Infrastructure implementations registered by the API composition root.
- MongoDB data survives a normal Compose shutdown in a named volume.
- Liveness, readiness, startup ordering, and dependency failures have explicit, testable behavior.
- The API and Next.js server export vendor-neutral OTLP telemetry to a default-on OpenTelemetry Collector.
- No secret, authenticated connection string, or private server configuration is committed or exposed to browser code.

## Architecture

### Authoritative Aspire model

Add `ExpenseTracker.AppHost` as the authoritative local application model. It declares MongoDB, the API, the Next.js web application, their references, health dependencies, and development telemetry. Aspire provides service discovery, resource lifecycle, dependency ordering, and the dashboard.

Add `ExpenseTracker.ServiceDefaults` as a narrowly scoped shared project. It contains only cloud-native defaults for OpenTelemetry, service discovery, HTTP resilience, and health endpoints. It must not contain business rules, transport models, database abstractions, or other shared application code.

The AppHost starts MongoDB first and waits for resource health. The API references MongoDB and waits for it. The web application references and waits for the API. AppHost configuration supplies the same environment-variable contract used by Compose rather than creating an Aspire-only configuration model.

### Portable Compose model

Add a reviewed root `compose.yaml` with four default services:

- `web`: the Next.js server, exposed on host port 3000;
- `api`: the ASP.NET Core API on Kestrel, exposed on a documented host debugging port;
- `mongodb`: MongoDB with authentication, a health check, and a named data volume;
- `otel-collector`: a lightweight OpenTelemetry Collector receiving OTLP and writing development telemetry through a debug exporter.

Compose uses explicit health checks and `depends_on` conditions. The API waits for healthy MongoDB. The web service waits for a ready API. The Collector starts by default but is not an availability dependency for either application. A Collector failure must not prevent the web or API from serving requests.

The Compose topology is maintained by hand rather than generated from Aspire. Automated parity checks cover service names, configuration keys, dependency relationships, health endpoints, ports, persistent storage, and OTLP wiring to prevent silent drift.

### Application request flow

The browser connects to the Next.js application on `http://localhost:3000`. Browser features call relative `/api` paths. A Next.js server rewrite forwards `/api/:path*` to the validated server-only `API_BASE_URL`, preserving the browser-visible origin.

In Aspire, `API_BASE_URL` resolves to the API resource endpoint supplied through orchestration. In Compose it resolves through service DNS, for example `http://api:8080`. Direct API host exposure exists only for local diagnostics and does not change the frontend integration contract.

The API is the composition root. Application and Domain remain independent of MongoDB. Infrastructure owns the MongoDB driver, client registration, connectivity checks, and future repository implementations. Issue #4 proves connectivity only; it adds no product collections, persistence models, or transaction behavior.

## Configuration and Secrets

The topology uses one semantic configuration contract across Aspire, Compose, and direct application startup:

- `MongoDb__ConnectionString`
- `MongoDb__DatabaseName`
- `API_BASE_URL`
- `OTEL_SERVICE_NAME`
- `OTEL_EXPORTER_OTLP_ENDPOINT`
- standard ASP.NET Core, Node.js, and OTLP protocol variables where required

Local MongoDB authentication is enabled. Aspire obtains credentials from a secret parameter. Compose reads local-only credentials from an ignored root `.env`, created from a committed `.env.example` containing clearly non-production placeholders and instructions. The authenticated MongoDB connection string is assembled or injected at runtime and is never committed as a usable secret.

Missing or blank required configuration fails at startup with a message naming the missing setting. Connection strings, credentials, and private configuration must not be written to logs, health responses, traces, or browser-visible environment values.

## Health and Lifecycle Behavior

### API endpoints

- `/alive` is liveness. It confirms the API process is responsive and does not depend on MongoDB or the Collector.
- `/health` is readiness. It includes a bounded MongoDB `ping` and returns HTTP 503 while MongoDB is unavailable.
- Health probes do not emit routine request traces that obscure application telemetry.

### Startup

Aspire resource health and `WaitFor` relationships enforce MongoDB → API → web startup. Compose mirrors this ordering with service health checks and `condition: service_healthy`. Startup checks use bounded retries and timeouts; smoke automation waits on observable health state rather than fixed sleeps.

### Failure behavior

- Missing configuration: the affected application fails fast before accepting traffic.
- MongoDB unavailable at startup: API readiness remains unhealthy and the web dependency does not report the topology ready.
- MongoDB lost after startup: API liveness remains healthy, readiness becomes unhealthy, and failure is visible in telemetry without disclosing credentials.
- Collector unavailable: applications remain available; exporters retry or drop within bounded SDK queues.
- API unavailable: the Next.js shell may remain process-alive, but proxied API calls fail explicitly and the topology is not considered ready.
- Shutdown: application processes receive graceful termination before their dependencies are removed.

Normal `docker compose down` preserves MongoDB data. Documentation must label `docker compose down --volumes` as destructive because it removes the named development volume.

## Observability

The permanent instrumentation contract is OpenTelemetry, not a storage vendor. The ASP.NET Core API and the Next.js server runtime export traces, metrics, and structured logs through OTLP to the Collector. Service names distinguish `expense-tracker-api` and `expense-tracker-web`.

The default Collector configuration accepts OTLP over gRPC and HTTP, uses batching and memory limiting appropriate to local development, and exports through its debug exporter. It does not require Elasticsearch, Grafana, Loki, Tempo, Prometheus, or a commercial backend.

Aspire's dashboard remains the preferred interactive development view. The Collector configuration demonstrates the production-shaped vendor-neutral boundary used by Compose and future deployments. Browser-side telemetry is deferred because it requires separate privacy, sampling, public-ingestion, and consent decisions.

Telemetry must exclude secrets and financial content. Routine liveness/readiness traffic is filtered from tracing. Collector diagnostics and application logs must be sufficient to distinguish application failure, database unavailability, and exporter failure.

## Container Design

Add separate multi-stage Dockerfiles for the API and web applications. Each image:

- builds from pinned project inputs;
- contains only its runtime output and required runtime dependencies;
- runs as a non-root user;
- accepts configuration exclusively at runtime;
- supports graceful termination;
- exposes an internal health-checkable endpoint;
- includes no local configuration file, credential, or development data.

Add `.dockerignore` coverage to prevent source-control metadata, build output, local environment files, secrets, caches, and development dependencies from entering build contexts.

This story does not require production read-only filesystems, image signing, vulnerability policy enforcement, Kubernetes security contexts, or digest-based rollout. The images remain compatible with those later controls and do not rely on writing to the application directory.

## Verification Strategy

Implementation proceeds test-first at each boundary.

### Application verification

- Backend tests cover required configuration, MongoDB registration through Infrastructure, successful readiness, database-unavailable readiness, and liveness independence.
- Frontend tests cover `API_BASE_URL` validation and construction of the `/api/:path*` rewrite without exposing the upstream origin to client code.
- Existing backend and frontend formatting, linting, type checking, unit tests, and production builds remain required.

### Topology verification

- Static tests parse Compose and Collector configuration to verify service names, health gates, named volume, non-secret injection, Collector receivers/processors/exporters, and expected ports.
- Parity tests compare critical Aspire and Compose contracts: resource/service names, dependency order, configuration keys, health paths, and OTLP endpoint injection.
- Aspire hosting tests verify resource references and `WaitFor` relationships without requiring product data.
- Docker builds validate both application images and their non-root runtime configuration.

### Smoke verification

A bounded smoke workflow starts Compose, waits for health, and verifies:

1. the web route responds;
2. direct API liveness responds;
3. API readiness confirms MongoDB connectivity;
4. a request through the web `/api` boundary reaches the API;
5. telemetry is accepted by the Collector;
6. failure diagnostics capture service status and relevant logs before cleanup.

The smoke workflow always cleans up containers and networks while preserving or explicitly selecting the development-volume behavior appropriate to the test environment. CI uses an isolated disposable project name and volume.

## Documentation and Developer Experience

Update repository setup documentation with two supported paths:

- primary: start and inspect the system through Aspire and its dashboard;
- fallback: create the local `.env`, build/start with Compose, inspect health, view Collector output, and stop safely.

Document prerequisites, URLs, health meanings, configuration precedence, persistence behavior, safe reset steps, troubleshooting commands, and how to prove API-to-MongoDB connectivity. Commands must work from a fresh clone without undocumented manual edits.

## CI Scope

Fast application and static topology tests run whenever their relevant files change. Container builds and Compose smoke verification run for platform, Dockerfile, application startup, health, or dependency changes. CI uses bounded timeouts and publishes diagnostic logs when orchestration fails.

The Collector is default-on in local modes. A full observability storage profile is not added in this story.

## Non-Goals

- Product collections, repositories, migrations, transactions, or seed data
- Authentication or authorization features
- Production MongoDB provisioning, clustering, backup, or restore automation
- Kubernetes, Helm, public ingress, TLS, or live-cluster operations
- Grafana, Loki, Tempo, Prometheus, Elasticsearch, or ELK
- Browser telemetry
- Production secret management
- Image signing, production scanning policy, or digest rollout
- Microservice decomposition

## Decisions

- Aspire is authoritative; Compose is an explicit portable contract.
- The Collector runs by default without a heavy telemetry backend.
- The API has a direct local diagnostic port; product browser traffic still uses `/api` through Next.js.
- Local MongoDB authentication is enabled with ignored local credentials.
- MongoDB readiness blocks topology readiness; Collector health does not.
- Browser telemetry and production deployment concerns remain deferred.

