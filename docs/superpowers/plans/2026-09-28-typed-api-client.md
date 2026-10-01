# Typed API Client Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Generate and verify a committed TypeScript API contract from the authoritative ASP.NET Core OpenAPI document and consume it through one same-origin `openapi-fetch` client.

**Architecture:** The API opts into Microsoft build-time OpenAPI generation only when the contract command requests it. A cross-platform Node.js orchestrator builds the document into an isolated temporary directory, invokes `openapi-typescript`, and either atomically updates or byte-checks the committed schema. Frontend code imports a single `openapi-fetch` client with an empty same-origin base because generated paths already contain `/api`.

**Tech Stack:** ASP.NET Core 10.0.12, `Microsoft.Extensions.ApiDescription.Server` 10.0.12, Node.js 24.21.0, npm 11.20.0, TypeScript 5, `openapi-typescript` 7.13.0, `openapi-fetch` 0.17.0, Vitest 5, GitHub Actions

**Spec:** `docs/superpowers/specs/2026-09-28-typed-api-client-design.md`

## Global Constraints

- ASP.NET Core OpenAPI is the only authoritative HTTP schema; do not add a frontend-authored schema.
- `OpenApiGenerateDocumentsOnBuild` is false for ordinary builds and true only for the explicit contract command.
- The intermediate OpenAPI 3.1 JSON is temporary; `frontend/src/lib/api/generated/schema.d.ts` is committed and generator-owned.
- Browser requests use the relative `/api` boundary; generated or handwritten frontend code must never receive `API_BASE_URL`.
- Generation must not require MongoDB, Docker, Aspire, Compose, a running HTTP server, a secret, or a remote schema URL.
- Pin `Microsoft.Extensions.ApiDescription.Server` to 10.0.12, `openapi-typescript` to 7.13.0, and `openapi-fetch` to 0.17.0.
- Keep npm, the existing separate API/web workspaces, and the current CI system; do not add Nx, pnpm, Turborepo, Orval, NSwag, Kiota, Axios, or a root JavaScript workspace.
- Only the repository owner may approve or merge the pull request.

## Review Focus

- Generation launched from the repository root or `frontend/` must resolve the same API project and output paths; Task 2 tests both working directories.
- Backend or generator failure must preserve the previous committed schema and remove temporary files; Task 2 injects both failures and asserts preservation/cleanup.
- A missing or stale committed schema must make `api:check` fail without modifying it; Task 2 covers both states and the actionable command text.
- Design-time configuration must pass startup validation without connecting to MongoDB or leaking its value; Tasks 1 and 2 assert generation succeeds without MongoDB and redact diagnostics.
- Windows and Linux must produce identical committed bytes; Task 2 normalizes only the generated file's final newline and tests byte-stable repeat generation.

---

### Task 1: Make the API Contract Explicit and Build-Generatable

**Files:**
- Create: `backend/src/ExpenseTracker.Api/Contracts/ApiStatusResponse.cs`
- Modify: `backend/src/ExpenseTracker.Api/Program.cs`
- Modify: `backend/src/ExpenseTracker.Api/ExpenseTracker.Api.csproj`
- Create: `backend/tests/ExpenseTracker.IntegrationTests/OpenApiContractTests.cs`

**Interfaces:**
- Produces: public transport record `ApiStatusResponse(string Service, string Status)`.
- Produces: named `GET /api/status` operation with a documented `200 application/json` response of `ApiStatusResponse`.
- Produces: opt-in MSBuild properties `OpenApiGenerateDocumentsOnBuild` and `OpenApiDocumentsDirectory` consumed by Task 2.

- [ ] **Step 1: Write the failing API contract tests**

Add `OpenApiContractTests` using the existing `TestApiFactory`. Assert that `GET /openapi/v1.json` succeeds in Development, contains `paths["/api/status"].get`, declares a `200` JSON response, and references a schema whose `service` and `status` properties are strings. Add a test that no MongoDB connection is attempted merely to request the OpenAPI document.

- [ ] **Step 2: Run the focused test and verify it fails**

Run from `backend/`: `dotnet test tests/ExpenseTracker.IntegrationTests/ExpenseTracker.IntegrationTests.csproj --filter FullyQualifiedName~OpenApiContractTests`

Expected: FAIL because the current anonymous status response does not expose the explicit named schema required by the assertions.

- [ ] **Step 3: Add the explicit response contract and endpoint metadata**

Create `ApiStatusResponse` and change `/api/status` to return `TypedResults.Ok(new ApiStatusResponse("ExpenseTracker.Api", "running"))`. Name the operation `GetApiStatus`, declare the produced response, and do not change runtime behavior or the root status route.

- [ ] **Step 4: Add opt-in build-time OpenAPI support**

Add `Microsoft.Extensions.ApiDescription.Server` 10.0.12 with `PrivateAssets=all` and the documented private `IncludeAssets`. Set `OpenApiGenerateDocumentsOnBuild` to false by default and accept `OpenApiDocumentsDirectory` from the explicit command. Do not point any ordinary build at the frontend source tree.

- [ ] **Step 5: Run backend verification**

Run from `backend/` so `global.json` selects the pinned SDK:

```text
dotnet format ExpenseTracker.sln whitespace --verify-no-changes
dotnet format ExpenseTracker.sln analyzers --verify-no-changes
dotnet build ExpenseTracker.sln --configuration Release
dotnet test ExpenseTracker.sln --configuration Release --no-build
```

Expected: all commands PASS and an ordinary build creates no file under `frontend/src/lib/api/generated`.

- [ ] **Step 6: Commit**

Commit: `feat(api): expose deterministic OpenAPI status contract`

---

### Task 2: Add the Atomic Generate-and-Check Orchestrator

**Files:**
- Create: `frontend/scripts/generate-api-client.mjs`
- Create: `frontend/scripts/generate-api-client.test.mjs`
- Modify: `frontend/package.json`
- Modify: `frontend/package-lock.json`

**Interfaces:**
- Consumes: Task 1's opt-in build-time OpenAPI properties and `v1` document.
- Produces: CLI modes `generate` and `check`.
- Produces: npm scripts `api:generate` and `api:check`.
- Produces: exported test seams `resolveContractPaths(scriptUrl)`, `runContractGeneration(options)`, and `main(argv, dependencies)`.

- [ ] **Step 1: Write failing orchestrator tests**

Using Vitest, cover:

- path resolution from the repository root and `frontend/`;
- exact `dotnet build` arguments and `backend/` child working directory (which selects `backend/global.json`), including the API project, Release configuration, `OpenApiGenerateDocumentsOnBuild=true`, and a temporary `OpenApiDocumentsDirectory`;
- safe design-time `MongoDb__ConnectionString` and `MongoDb__DatabaseName` passed only to the child process;
- exactly one expected JSON document selected;
- generator failure preserving an existing target;
- atomic replacement only after complete output;
- `check` success for identical bytes;
- `check` failure for missing and stale targets without mutation;
- cleanup after success and both failure stages;
- diagnostics naming `npm --prefix frontend run api:generate` while excluding the design-time connection string;
- one normalized final LF and stable bytes across repeated runs.

- [ ] **Step 2: Run the focused test and verify it fails**

Run: `npm --prefix frontend test -- scripts/generate-api-client.test.mjs`

Expected: FAIL because the orchestrator module and scripts do not exist.

- [ ] **Step 3: Install pinned generator/runtime dependencies**

Run:

```text
npm --prefix frontend install --save-exact openapi-fetch@0.17.0
npm --prefix frontend install --save-dev --save-exact openapi-typescript@7.13.0
```

Verify `package.json` and `package-lock.json` contain exact versions without caret or tilde ranges.

- [ ] **Step 4: Implement the orchestrator test seams**

Implement `resolveContractPaths(scriptUrl)` with URL/path APIs so it is independent of `process.cwd()`. Implement `runContractGeneration(options)` with `spawn`/`execFile` argument arrays and no shell. Build into `fs.mkdtemp` output, require exactly one expected `ExpenseTracker.Api.json`, invoke the local `openapi-typescript` CLI, normalize only a final LF, and always remove the temporary directory.

Implement `main(argv, dependencies)` so `generate` uses an atomic sibling temporary file plus rename and `check` performs an in-memory byte comparison. Reject unknown modes with usage text. Bound captured child output and redact the design-time connection URI before reporting failures.

- [ ] **Step 5: Add npm commands and run tests**

Add:

```text
"api:generate": "node scripts/generate-api-client.mjs generate"
"api:check": "node scripts/generate-api-client.mjs check"
```

Run: `npm --prefix frontend test -- scripts/generate-api-client.test.mjs`

Expected: all orchestrator tests PASS.

- [ ] **Step 6: Run the real generator from both supported locations**

Run `npm --prefix frontend run api:generate` from the repository root, save the output hash, remove the generated file, then run `npm run api:generate` from `frontend/`. Expected: both outputs have the same hash and no MongoDB process or server is started.

- [ ] **Step 7: Commit**

Commit: `feat(frontend): add deterministic API client generator`

---

### Task 3: Commit and Consume the Shared Typed Fetch Client

**Files:**
- Create: `frontend/src/lib/api/generated/schema.d.ts`
- Create: `frontend/src/lib/api/client.ts`
- Create: `frontend/src/lib/api/client.test.ts`
- Create: `frontend/src/lib/api/contract-consumption.typecheck.ts`
- Modify: `frontend/tsconfig.json` only if the existing includes do not cover `.d.ts` and type-test files

**Interfaces:**
- Consumes: generated `paths` from Task 2.
- Produces: `apiClient`, an `openapi-fetch` client with `baseUrl: ""`; generated paths retain `/api` so the browser requests `/api/status`.
- Produces: typed `apiClient.GET("/api/status")` whose success body derives from `ApiStatusResponse`.

- [ ] **Step 1: Generate the committed schema**

Run: `npm --prefix frontend run api:generate`

Assert the header identifies generator ownership, the file exports `paths`, `/api/status` exists, and the response shape includes `service` and `status`. Do not hand-edit the result.

- [ ] **Step 2: Write failing client and compile-time consumption tests**

Add a runtime test with an injected fetch implementation asserting a request to `/api/status` remains same-origin and never contains `API_BASE_URL`. Add a compile-time test that calls `apiClient.GET("/api/status")`, narrows the successful `data`, and assigns `data.service` and `data.status` to strings without declaring a response DTO. Include a deliberate `@ts-expect-error` for a nonexistent generated route.

- [ ] **Step 3: Run tests/type-check and verify failure**

Run:

```text
npm --prefix frontend test -- src/lib/api/client.test.ts
npm --prefix frontend run typecheck
```

Expected: FAIL because `apiClient` does not exist.

- [ ] **Step 4: Implement the shared client**

Create `client.ts`, import `createClient` from `openapi-fetch` and `paths` as a type from the generated schema, and export the client configured only with `baseUrl: ""`. Generated `/api/status` must resolve to the same-origin browser `/api/status`, which the Next.js proxy preserves; a `/api` base would duplicate the prefix. Keep auth/session middleware out of this story.

- [ ] **Step 5: Run frontend verification**

Run:

```text
npm --prefix frontend run api:check
npm --prefix frontend run format:check
npm --prefix frontend run lint
npm --prefix frontend run typecheck
npm --prefix frontend test
npm --prefix frontend run build
```

Expected: all commands PASS.

- [ ] **Step 6: Commit**

Commit: `feat(frontend): consume generated OpenAPI client`

---

### Task 4: Enforce Contract Freshness in CI and Repository Gates

**Files:**
- Modify: `.github/workflows/frontend-ci.yml`
- Modify: `.pre-commit-config.yaml`
- Modify: `tests/platform/test_ci_docs.py`

**Interfaces:**
- Consumes: Task 2's `npm --prefix frontend run api:check`.
- Produces: CI and pre-commit stale-contract gates with pinned .NET and npm setup.

- [ ] **Step 1: Extend failing platform contract tests**

Assert the frontend workflow installs the SDK using `backend/global.json`, restores backend and frontend dependencies, runs `api:check` before TypeScript consumers, and watches backend/frontend contract paths. Assert pre-commit exposes an `api-contract` hook that uses the same command and includes backend API plus generated-client inputs.

- [ ] **Step 2: Run platform tests and verify failure**

Run: `python -m unittest tests.platform.test_ci_docs -v`

Expected: FAIL because neither gate invokes `api:check`.

- [ ] **Step 3: Add CI contract verification**

In Frontend CI, add `actions/setup-dotnet@v4` using `backend/global.json`, restore the API project, then run `npm --prefix frontend run api:check` after `npm ci` and before lint/type-check/build. Preserve bounded timeouts and existing gates. Ensure backend API/project changes trigger this workflow.

- [ ] **Step 4: Add the pre-commit contract hook**

Add a non-mutating hook named `api-contract` that runs `npm --prefix frontend run api:check`. Scope it to relevant backend API files, generator/config/lock files, and the committed schema. Do not make pre-commit silently regenerate tracked files.

- [ ] **Step 5: Verify gates**

Run:

```text
python -m unittest tests.platform.test_ci_docs -v
npm --prefix frontend run api:check
pre-commit run --all-files
```

Expected: all checks PASS. Temporarily alter a copy of the generated schema and verify `api:check` exits nonzero with the regeneration command, then restore the copy without altering the committed file.

- [ ] **Step 6: Commit**

Commit: `ci: reject stale generated API contracts`

---

### Task 5: Document Permanent Contract Ownership and Complete Verification

**Files:**
- Modify: `AGENTS.md`
- Modify: `backend/AGENTS.md`
- Modify: `frontend/AGENTS.md`
- Modify: `README.md`
- Modify: `docs/architecture.md`
- Modify: `docs/development.md`
- Modify: `frontend/README.md`
- Modify: `tests/platform/test_ci_docs.py`
- Modify: `docs/superpowers/specs/2026-09-28-typed-api-client-design.md`
- Modify: `docs/superpowers/plans/2026-09-28-typed-api-client.md`

**Interfaces:**
- Consumes: all commands and paths from Tasks 1–4.
- Produces: one durable developer workflow and agent ownership rule for future contract changes.

- [ ] **Step 1: Add failing documentation contract assertions**

Assert durable docs identify ASP.NET OpenAPI as authoritative, name `api:generate` and `api:check`, identify the committed generator-owned path and empty same-origin client base with generated `/api` paths, require backend contract changes and generated output in the same PR, and prohibit handwritten duplicate transport DTOs/raw feature fetches.

- [ ] **Step 2: Run the focused test and verify failure**

Run: `python -m unittest tests.platform.test_ci_docs -v`

Expected: FAIL because the complete permanent workflow is not documented.

- [ ] **Step 3: Update developer and architecture documentation**

Document prerequisites, commands from the repository root and `frontend/`, generated-file ownership, ordinary-build behavior, same-origin transport, troubleshooting for each generator stage, and the API-change review flow. State that intermediate OpenAPI JSON is temporary while TypeScript definitions are committed.

- [ ] **Step 4: Tighten scoped agent instructions**

Backend guidance requires regeneration after endpoint/DTO/response changes. Frontend guidance requires the shared client and forbids handwritten transport DTOs or direct feature endpoint calls. Root guidance states CI owns stale-output enforcement.

Correct the approved design and this plan to specify `baseUrl: ""`: generated paths already include `/api`, so the browser call remains `/api/status` through the existing proxy.

- [ ] **Step 5: Run complete verification**

Run the .NET commands from `backend/` to select its `global.json`, then return to the repository root for npm and Python:

```text
cd backend
dotnet format ExpenseTracker.sln whitespace --verify-no-changes
dotnet format ExpenseTracker.sln analyzers --verify-no-changes
dotnet build ExpenseTracker.sln --configuration Release
dotnet test ExpenseTracker.sln --configuration Release --no-build
cd ..
npm --prefix frontend run api:check
npm --prefix frontend run format:check
npm --prefix frontend run lint
npm --prefix frontend run typecheck
npm --prefix frontend test
npm --prefix frontend run build
python -m unittest discover tests/platform -v
python scripts/validate_agent_configuration.py
pre-commit run --all-files
```

Expected: every available command PASS. If local .NET is unavailable, record the exact missing-tool evidence and require fresh GitHub Backend and Frontend CI at the exact remote head before review can pass.

- [ ] **Step 6: Perform independent acceptance review**

Review issue #17 criterion by criterion. Confirm the generator is deterministic on the CI host, no secret/private origin appears in the schema or client bundle, no handwritten duplicate response type exists, and all relevant PR comments are addressed. Treat any stale-client bypass or destructive check mode as Important.

- [ ] **Step 7: Commit**

Commit: `docs: establish generated API contract workflow`
