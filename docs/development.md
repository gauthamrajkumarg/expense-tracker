# Development workflow

Start the full application through the Aspire AppHost. The [local platform runbook](runbooks/local-platform.md) gives the fresh-clone setup, dashboard and service URLs, Compose fallback, and safe shutdown commands.

## Install the pre-commit hook

The repository uses [pre-commit](https://pre-commit.com/) to run formatting, analyzer, test, and configuration checks before a commit is created.

Install Python 3.11 or newer, then install `pre-commit` and initialize the repository hook:

```bash
python -m pip install pre-commit
cd backend
dotnet restore ExpenseTracker.sln
cd ..
pre-commit install
```

The installation is per clone. The committed configuration is `.pre-commit-config.yaml`. Python 3.11+ is required because the agent-configuration validator uses the standard-library `tomllib` module; Python also runs the cross-platform backend configuration check.

## Checks

Every commit runs:

1. `python scripts/validate_agent_configuration.py` to verify agent roles, repository guidance, permissions, and the concurrency cap.
2. `dotnet format ... whitespace --verify-no-changes` for deterministic formatting.
3. `dotnet format ... analyzers --verify-no-changes` for .NET analyzer diagnostics that have fixes.
4. `dotnet test` in Release configuration.
5. `python backend/tests/verify_local_config.py` to verify missing and blank configuration failures, valid local JSON startup, and environment/command-line precedence.

The configuration check preserves and restores any existing ignored `appsettings.Local.json` byte-for-byte.

Run the complete suite manually at any time:

```bash
pre-commit run --all-files
```

To apply automatic .NET formatting before retrying:

```bash
cd backend
dotnet format ExpenseTracker.sln
cd ..
```

Do not bypass the hook as a normal workflow. The same checks run in GitHub Actions, so skipped local checks will still block a pull request when they fail.

## Frontend

Use Node.js 24.21.0 and npm 11.20.0. Install with `npm --prefix frontend ci`, copy `frontend/.env.example` to the ignored `frontend/.env.local` for direct development, and fill its three private authentication placeholders as described in [configuration](configuration.md#local-setup). Use reachable host-local Keycloak, Redis and API services, start with `npm --prefix frontend run dev`, and run `format:check`, `lint`, `typecheck`, `test`, and `build` before opening a PR. Pre-commit runs the first four verification commands for frontend changes; CI also runs the production build.

The component foundation uses selective repository-owned shadcn/Radix primitives and semantic Tailwind tokens. Storybook and charts are deferred until product requirements justify them.

## Ledger and browser verification

The live product workspace is backed by the authenticated ledger, with manual transaction forms and review-required deterministic Quick Entry. See [architecture](architecture.md#financial-ledger-and-its-write-boundary) for owner boundaries and the single write path, and [Quick Entry](quick-entry.md) for supported grammar, unsupported behavior and privacy. Use a transaction-capable MongoDB replica set for API development; the documented Aspire/Compose setup initializes `rs0`. For an independently managed instance, initialize a replica set before writing ledger records. Live Mongo contract tests require `LEDGER_LIVE_TESTS=1` and a private `LEDGER_MONGO_CONNECTION_STRING` pointing to that replica set.

Run browser verification from a clean checkout with real lockfile-installed dependencies:

```bash
npm --prefix frontend ci
npm --prefix frontend run test:e2e:install
npm --prefix frontend run build
npm --prefix frontend run test:e2e
```

Linux CI uses `npm --prefix frontend run test:e2e:install -- --with-deps` to install Chromium and its OS dependencies. `@playwright/test` is exact-pinned in the package/lockfile; its install command selects the matching Chromium revision. Vitest remains the unit/component suite. The production build packages scripts/styles/public assets, and Playwright owns a loopback standalone server on port 3100, waiting for dependency-independent liveness and stopping it on completion. No dev server, running Keycloak, MongoDB, Redis, private `.env` or public network is needed for the tests. Server settings are ephemeral test-only values; all browser auth/generated-client requests use deterministic synthetic fixtures. Unexpected feature requests and external browser requests fail the suite.

The browser matrix covers widths 320, 390, 768, 1024, 1440 and 1920, cards/table and full/side sheets, long unbroken reference/merchant names, large decimal money, validation, filtering, navigation, add/edit/delete, editable Quick Entry confirmation and unsupported/manual fallback. It also covers original/normalized values and provenance, unavailable and changed-basis states, confirmation and resumable recalculation. Keyboard reflow uses 320×256 and 640×512 CSS viewports (1280×1024 at 400% and 200% equivalents), plus 200% root text scaling; these equivalents do not claim a physical-device or OS browser-zoom run. Tab/Shift+Tab, focus traps/return, Escape, reduced motion, visible targets and light/dark automated WCAG checks complement manual acceptance.

Fixtures contain only synthetic identities/financial data and no credentials or bearer cookies. Never run this tracing configuration against real user sessions. Screenshots and traces are retained only for failed tests, videos/retries are disabled, one worker and a 30-second per-test deadline limit capture, and execution stops after 12 failures. CI uploads only the failed browser step's `frontend/test-results/` with three-day retention. Local generated results/reports are ignored. Successful tests leave no traces/screenshots. Playwright does not establish full WCAG conformance; screen-reader and physical-device checks remain manual acceptance.

Production dependency audits run in frontend CI (`npm --prefix frontend audit --omit=dev --audit-level=high`). Run both full and omit-dev audits locally. Next.js and its matching ESLint configuration are pinned at 16.4.3, beyond the 16.4.1 patches for [GHSA-2464-fhr4-w9xw](https://github.com/advisories/GHSA-2464-fhr4-w9xw), [GHSA-p3m5-59mp-jv5r](https://github.com/advisories/GHSA-p3m5-59mp-jv5r), and [GHSA-673q-mjm6-r5xr](https://github.com/advisories/GHSA-673q-mjm6-r5xr); the lockfile resolves patched sharp 0.35.5 and source-map-js 1.2.2. Earlier full-audit advisories included braces through the Next ESLint fast-glob/micromatch chain ([advisory](https://github.com/advisories/GHSA-vfj7-8cjw-p6xm)) and sprintf-js through the Redis-script test interpreter fengari ([advisory](https://github.com/advisories/GHSA-hp3w-g68c-fv3c)). Do not force a downgrade, suppress the findings or supply untrusted glob/format strings to those test tools. Recheck compatible upstream patches.

On phone/tablet layouts no taller than 30rem, bottom navigation follows the content in normal flow so enlarged text cannot cover focused controls. Taller viewports retain fixed bottom navigation and reserve scroll padding so keyboard-focused controls are not obscured by it. Reduced motion disables button transitions as well as smooth scrolling.

## Generated API contract

For historical normalization, use the [currency normalization runbook](runbooks/currency-normalization.md) for the deterministic fixture limits, private demo switch, exact-date behavior, snapshot provenance, and safe page retry. Local and CI live Mongo verification opts into `LEDGER_LIVE_TESTS=1` with a private replica-set connection string. Platform CI's Compose job runs the ledger, rate-cache, normalization and demo Mongo contracts after Mongo health; the ordinary backend solution suite runs without that opt-in. The browser suite uses synthetic interception and does not establish a real market-provider integration.

ASP.NET Core OpenAPI is the authoritative HTTP contract. The API project describes the endpoints and responses; the generator creates temporary OpenAPI JSON and commits only `frontend/src/lib/api/generated/schema.d.ts`. This TypeScript file is generator-owned: review its diff, but never hand-edit it. An ordinary `dotnet build` does not run contract generation or write into the frontend source tree.

Use the pinned .NET 10 SDK from `backend/global.json`, Node.js 24.21.0, and npm 11.20.0. From a fresh clone, restore the API project and install frontend dependencies. Contract generation needs no running API, MongoDB, Docker, Aspire, private credential, or local `.env` file:

```bash
cd backend
dotnet restore src/ExpenseTracker.Api/ExpenseTracker.Api.csproj
cd ..
npm --prefix frontend ci
npm --prefix frontend run api:generate
npm --prefix frontend run api:check
```

The generator resolves repository paths independently of where npm is launched, then starts its .NET child in `backend/` so the SDK selected by `backend/global.json` is used. The temporary OpenAPI output and committed TypeScript path are absolute, so this working-directory choice does not relocate them.

When already inside `frontend/`, the equivalent contract commands are `npm run api:generate` and `npm run api:check`. `api:generate` builds the API's OpenAPI document in an OS temporary directory, derives TypeScript definitions with `openapi-typescript`, formats them, and atomically replaces the committed file only after all stages succeed. `api:check` independently regenerates in temporary space, compares bytes, and fails on missing or stale definitions without modifying the committed file.

The shared transport is `frontend/src/lib/api/client.ts`. Its `openapi-fetch` client uses `baseUrl: ""` because the generated route names already include `/api`. For example, `apiClient.GET("/api/status")` requests the same-origin browser path `/api/status`. The Next.js proxy forwards that path to the server-only `API_BASE_URL`; no private upstream origin belongs in the schema, client bundle, or `NEXT_PUBLIC_` settings. Frontend features use the shared client or adapters over it, without handwritten duplicate transport DTOs or raw feature fetches.

For an API contract change:

1. Change the backend endpoint, transport DTO, or documented response and its backend tests.
2. Run `npm --prefix frontend run api:generate`, inspect the generated diff, and update typed consumers and their tests.
3. Run `npm --prefix frontend run api:check` plus the relevant backend and frontend quality gates.
4. Commit the backend contract change and regenerated definitions in the same pull request. CI runs `api:check` and rejects stale output; it never fixes or commits generated files for you.

If generation fails, use the reported stage to narrow the cause:

| Stage or message                                  | Check                                                                                                                                                                                                        |
| ------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `dotnet build` or missing `dotnet`                | Install the SDK selected by `backend/global.json`, restore the API project, then inspect API compile/startup errors. Generation supplies safe design-time settings and must not need a live MongoDB service. |
| Expected OpenAPI document missing or ambiguous    | Confirm the API emits exactly one `ExpenseTracker.Api.json` for `v1`; inspect endpoint metadata and build-time OpenAPI configuration. The intermediate OpenAPI JSON is temporary.                            |
| `openapi-typescript`                              | Run `npm --prefix frontend ci`, then inspect the reported schema/type generation error. Do not patch generated definitions manually.                                                                         |
| Generated-client formatting or atomic replacement | Check the pinned npm dependencies and filesystem permissions. A failed generate leaves the prior committed file intact.                                                                                      |
| Missing or stale output from `api:check`          | Run `npm --prefix frontend run api:generate`, review and commit the diff, then rerun `api:check`. Check mode never changes the file.                                                                         |

The frontend CI job restores the pinned .NET and npm dependencies and performs `api:check` before linting, typechecking, tests, and the production build. The scoped pre-commit `api-contract` hook also checks without rewriting output.

## Platform and CI checks

CI provides the named backend, frontend, `platform-contract`, `container-build`, and `compose-smoke` jobs for relevant source and platform changes. Backend and frontend path filters include both application trees and orchestration inputs, so a platform edit also runs both application suites. The platform contract job renders Compose and runs the Python source/smoke-runner tests. The container job builds both images and checks their runtime UIDs; the smoke job uses a disposable `expense-tracker-ci` Compose project, uploads bounded status/log diagnostics on failure, and removes only that project's volumes.

From the repository root, run the full local matrix when the tools are installed:

```bash
cd backend
dotnet format ExpenseTracker.sln --verify-no-changes
dotnet build ExpenseTracker.sln
dotnet test ExpenseTracker.sln --no-build
cd ..
npm --prefix frontend run api:check
npm --prefix frontend run format:check
npm --prefix frontend run lint
npm --prefix frontend run typecheck
npm --prefix frontend test -- --run
npm --prefix frontend run build
npm --prefix frontend run test:e2e:install
npm --prefix frontend run test:e2e
python -m unittest discover tests/platform -v
docker compose --env-file .env.example config --quiet
```

The Compose render uses sentinel values only to validate configuration; it does not start services. For the end-to-end smoke, create a private ignored `.env` as shown in the runbook and run `python scripts/smoke_local_platform.py --project-name expense-tracker-local-smoke --timeout-seconds 600 --remove-volumes`. The smoke's project name must be dedicated because volume removal is destructive for that project. Stop any normal Compose instance first to free ports 3000, 5000 and 8080.

## Authentication and mobile gates

See the [authentication operating guide](runbooks/authentication.md) for the complete 600-second Compose authentication smoke, automatic cached-image backend provider test, explicit `AUTH_LIVE_TESTS=1` mode, safe private settings and physical-device acceptance. A shorter 180-second budget can be used with `--platform-only`; only the complete mode demonstrates real provider flows. Default backend runs never pull images, report one explicit prerequisite skip when unavailable, and auto-run against cached Docker prerequisites. Explicit live mode fails if startup or deterministic cleanup cannot complete. Source/protocol tests and exports do not establish a physical system-browser or OS SecureStore run.

Also run `npm --prefix mobile ci`, `format:check`, `lint`, `typecheck`, `test`, Expo compatibility validation and both Android/iOS exports from the monorepo. Run full and omit-dev audits for frontend and mobile; retain the documented accepted upstream host-tool advisories without suppression or incompatible downgrades. The generated API schema remains a type-only mobile import. Follow the operating guide's Android manual-close/late-return/retry and optional iOS shared-prompt ownership checks before device acceptance.

## Statement import verification

Use synthetic CSV only. The live Compose Mongo CI union preserves ledger, exchange-rate, normalization and demo coverage and adds `ImportPreparationMongoTests`, `ImportCommitMongoTests` and `ImportJobsMongoTests`. `LEDGER_LIVE_TESTS=1` makes missing live prerequisites a failure. Local execution against a dedicated transaction-capable replica set uses the same union and private `LEDGER_MONGO_CONNECTION_STRING`; do not paste that value into reports. Platform contracts verify the union remains enforced. Full backend/frontend, generated-client, production dependency audit, container, authentication and browser gates remain required at final integration.

For genuine process termination/restart verification, build and run the isolated synthetic [restart probe](runbooks/statement-import.md#restart-verification). In-process lease tests complement this probe. Reuse already green unchanged suites for documentation-only edits; final exact-head CI remains the integration gate.

Import browser evidence covers six CSS widths, keyboard/focus, root text at 200%, reflow and axe checks with synthetic captures. This does not establish manual screen-reader or physical-device acceptance. Durable jobs reopen inside the workspace using only a private owned resource pointer; View ledger targets the existing `#transactions` section rather than a dedicated transaction detail route.
