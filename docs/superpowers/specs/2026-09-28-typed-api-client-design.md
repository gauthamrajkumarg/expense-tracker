# Sprint 0 Typed API Client Design

**Status:** Approved design for implementation planning  
**Date:** 2026-09-28  
**Issue:** #17 — Generate a typed TypeScript client from the authoritative ASP.NET OpenAPI contract

## Purpose

Establish the permanent HTTP contract workflow between the ASP.NET Core API and the Next.js application. ASP.NET Core remains the only authority for endpoint schemas. A deterministic repository command derives a committed TypeScript contract from that authority, and frontend features consume it through one lightweight `openapi-fetch` client rather than handwritten DTOs or raw endpoint calls.

This is the project implementation path for future API work, not disposable Sprint 0 scaffolding. Only the intermediate OpenAPI JSON and comparison files are temporary.

## Success Criteria

- The ASP.NET Core 10 API produces a deterministic OpenAPI 3.1 document from its actual endpoint metadata without requiring a manually running server.
- A fresh clone with the pinned .NET, Node.js, and npm toolchains can regenerate the same committed TypeScript definitions with one npm command.
- Frontend code consumes API operations through a shared `openapi-fetch` client configured for the existing same-origin `/api` boundary.
- No frontend feature needs a handwritten duplicate of an API request or response DTO.
- CI regenerates the contract and fails with actionable output when committed definitions are stale.
- Generation needs no live MongoDB, Docker topology, network service, or secret.

## Permanent Contract Flow

```text
ASP.NET endpoint and DTO metadata
          │
          ▼
Microsoft build-time OpenAPI generation
          │ temporary OpenAPI 3.1 JSON
          ▼
openapi-typescript
          │ committed TypeScript definitions
          ▼
shared openapi-fetch client with empty same-origin base
          │
          ▼
frontend feature code
```

The OpenAPI document is derived from the Kestrel API boundary and is never edited by hand. The generated TypeScript file is committed so API contract changes are visible in code review and consumers can build without first running code generation. The handwritten client wrapper contains transport configuration only; it must not duplicate schemas.

## Backend Contract Generation

Add the pinned .NET 10 `Microsoft.Extensions.ApiDescription.Server` package to `ExpenseTracker.Api` as a private build dependency. Build-time OpenAPI generation is opt-in through an explicit generation property so ordinary `dotnet build`, container builds, and application development do not rewrite repository files.

The explicit generation command starts its .NET child from `backend/`, where `backend/global.json` selects the repository-pinned SDK, and invokes the API project by its resolved path. It emits one OpenAPI 3.1 document into a temporary directory controlled by the generator. The generated document represents the same `v1` document exposed by the development-only `/openapi/v1.json` endpoint.

The generation process supplies clearly non-secret design-time values for required MongoDB settings. Startup validation may evaluate those values, but generation must not connect to MongoDB. Future startup services must preserve this separation: describing endpoints cannot require a live external dependency.

The API owns operation paths, methods, parameters, request bodies, response status codes, response schemas, and Problem Details schemas. Endpoint changes that affect those elements are contract changes and require regeneration.

## Frontend Generated Boundary

Add `openapi-typescript` as a pinned frontend development dependency and `openapi-fetch` as a pinned frontend runtime dependency.

Generated definitions live at:

```text
frontend/src/lib/api/generated/schema.d.ts
```

The file is generator-owned, committed, formatted deterministically, and marked as generated. Developers and agents must not edit it manually.

The shared transport wrapper lives at:

```text
frontend/src/lib/api/client.ts
```

It creates one `openapi-fetch` client parameterized by the generated `paths` type and configured with `baseUrl: ""`. Generated paths retain the authoritative `/api` prefix, so `GET /api/status` resolves to the same-origin browser path `/api/status` without duplication. The existing Next.js proxy preserves that path. A `/api` client base would incorrectly produce `/api/api/status`; the generated client never receives `API_BASE_URL` or another private upstream origin.

Frontend features import the shared client or focused feature adapters built on it. They must not call backend endpoints with raw `fetch`, construct private upstream URLs, or declare handwritten copies of generated request and response shapes. Presentation-only view models remain handwritten when they are genuinely different from transport DTOs.

## Commands and Developer Workflow

Provide two repository-standard frontend commands:

- `npm --prefix frontend run api:generate` builds the authoritative OpenAPI document into a temporary directory and atomically replaces the committed TypeScript definitions after successful generation.
- `npm --prefix frontend run api:check` performs the same generation into temporary output, compares it byte-for-byte with the committed definitions, and exits nonzero when the file is missing or stale.

The generator is a cross-platform Node.js script under `frontend/scripts`. It resolves paths from its own location rather than the caller's current directory, launches the pinned .NET project without a shell, captures bounded diagnostic output, and always removes its temporary directory. A failed command must leave the committed generated file untouched.

The permanent API-change workflow is:

1. Change an ASP.NET endpoint, transport DTO, or documented response.
2. Run `npm --prefix frontend run api:generate`.
3. Update TypeScript consumers if the generated types require it.
4. Commit backend changes and the regenerated definitions together.
5. Run the normal backend and frontend quality commands.
6. Let CI run `api:check` and reject stale output.

## Failure Behavior

Generation failures must distinguish these conditions with actionable messages:

- the pinned `dotnet` executable is unavailable;
- the API project cannot restore or build;
- API startup or OpenAPI document generation fails;
- the expected OpenAPI document is absent or ambiguous;
- `openapi-typescript` rejects the generated schema;
- the committed TypeScript definition is missing or stale;
- a temporary file cannot be promoted safely.

Messages name the failed stage and the command developers should run next. They must not print MongoDB connection strings, credentials, environment dumps, or private server configuration.

Generation writes all intermediate output outside committed source paths. `api:generate` replaces the target only after the new definitions are complete. `api:check` never modifies the committed target. Temporary output is removed on success and failure.

## Determinism and Compatibility

Versions of the .NET package, `openapi-typescript`, and `openapi-fetch` are pinned in the existing lock files and project file. Generation uses the repository's pinned .NET 10 SDK, Node.js 24, and npm 11 toolchains.

The command does not depend on timestamps, absolute paths, random values, a running service, or remote schema URLs. Repeated generation from an unchanged checkout must produce identical bytes on Windows and Linux. Output uses the repository's newline and formatting conventions.

OpenAPI 3.1 is retained because it is the ASP.NET Core 10 default and is supported by the selected TypeScript generator. Introducing a second schema source, client-authored OpenAPI document, or manual post-processing layer is prohibited without a new architecture decision.

## Verification Strategy

Implementation proceeds test-first at each boundary.

### Backend contract tests

- Verify explicit generation produces exactly one expected `v1` OpenAPI document.
- Verify the document includes `/api/status` with its GET success response.
- Verify generation succeeds with design-time configuration and no MongoDB process.
- Verify ordinary builds do not write into the committed frontend generated directory.

### Generator tests

- Verify path resolution is independent of the current working directory.
- Verify failed backend or TypeScript generation preserves the previous committed file.
- Verify `api:check` succeeds for identical output and fails with a useful message for missing or stale output.
- Verify temporary directories are cleaned on success and failure.
- Verify diagnostics do not disclose the design-time connection string.

### Frontend consumption tests

- Type-check a call to `client.GET("/api/status")` using the generated `paths` type.
- Verify the shared client uses an empty same-origin base with generated `/api` paths and does not expose or import `API_BASE_URL`.
- Verify no handwritten status-response DTO is needed.
- Continue to require frontend formatting, linting, type-checking, unit tests, and production build.

## CI Integration

Extend the relevant CI path so contract verification runs whenever backend endpoints, frontend contract tooling, generated definitions, or the workflow itself changes. The job installs the pinned .NET and npm toolchains, restores dependencies from lock files, and runs `npm --prefix frontend run api:check`.

A stale-contract failure prints the generated file path and the exact `api:generate` command. It should also expose a normal Git diff in the CI workspace for diagnosis. CI does not commit regenerated output and does not require MongoDB, Aspire, Compose, or network access beyond normal dependency restoration.

Existing backend and frontend gates remain authoritative. Contract verification complements rather than replaces formatting, analyzers, linting, type-checking, tests, builds, container checks, or smoke verification.

## Documentation and Ownership

Update architecture and development documentation to state:

- ASP.NET Core OpenAPI is the authoritative HTTP contract;
- generated TypeScript definitions are committed but never edited manually;
- the shared `openapi-fetch` client is the frontend transport boundary;
- backend contract changes and regenerated output belong in the same pull request;
- `api:generate` updates output and `api:check` verifies it;
- CI rejects stale generated output.

Scoped `AGENTS.md` guidance must direct backend agents to regenerate after contract changes and frontend agents to consume the shared client rather than duplicate DTOs or call endpoints directly.

## Non-Goals

- Product feature endpoints, authentication, authorization, transactions, or persistence behavior
- A frontend-authored or hand-maintained OpenAPI document
- Generated React hooks, React Query integration, mocks, UI forms, or state management
- NSwag, Kiota, Orval, Axios, a class-style SDK, or multiple client generators
- Nx, pnpm, Turborepo, or a root JavaScript workspace
- Publishing a reusable npm package
- Generating native mobile or other language clients
- OpenAPI visualization UI or additional API versioning
- Live MongoDB, Docker, Aspire, or Compose as a generation prerequisite

## Decisions

- This is the permanent repository contract path, not temporary scaffolding.
- ASP.NET Core 10 OpenAPI is authoritative.
- Build-time document generation is explicit and does not run on every ordinary build.
- The OpenAPI JSON is temporary; the generated TypeScript definitions are committed.
- `openapi-typescript` generates types and `openapi-fetch` provides the runtime client.
- The browser client uses an empty same-origin base; generated paths already contain `/api`, so the browser requests `/api/status` through the existing proxy.
- CI verifies determinism and staleness without modifying source control.

