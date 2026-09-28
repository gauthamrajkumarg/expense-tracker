# Development workflow

Start the full application through the Aspire AppHost. The [local platform runbook](runbooks/local-platform.md) gives the fresh-clone setup, dashboard and service URLs, Compose fallback, and safe shutdown commands.

## Install the pre-commit hook

The repository uses [pre-commit](https://pre-commit.com/) to run formatting, analyzer, test, and configuration checks before a commit is created.

Install Python 3.11 or newer, then install `pre-commit` and initialize the repository hook:

```bash
python -m pip install pre-commit
dotnet restore backend/ExpenseTracker.sln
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
dotnet format backend/ExpenseTracker.sln
```

Do not bypass the hook as a normal workflow. The same checks run in GitHub Actions, so skipped local checks will still block a pull request when they fail.

## Frontend

Use Node.js 24.21.0 and npm 11.20.0. Install with `npm --prefix frontend ci`, copy `frontend/.env.example` to the ignored `frontend/.env.local` for direct development, start with `npm --prefix frontend run dev`, and run `format:check`, `lint`, `typecheck`, `test`, and `build` before opening a PR. Pre-commit runs the first four verification commands for frontend changes; CI also runs the production build.

The component foundation uses selective repository-owned shadcn/Radix primitives and semantic Tailwind tokens. Storybook and charts are deferred until product requirements justify them.

## Platform and CI checks

CI provides the named backend, frontend, `platform-contract`, `container-build`, and `compose-smoke` jobs for relevant source and platform changes. Backend and frontend path filters include both application trees and orchestration inputs, so a platform edit also runs both application suites. The platform contract job renders Compose and runs the Python source/smoke-runner tests. The container job builds both images and checks their runtime UIDs; the smoke job uses a disposable `expense-tracker-ci` Compose project, uploads bounded status/log diagnostics on failure, and removes only that project's volumes.

From the repository root, run the full local matrix when the tools are installed:

```bash
dotnet format backend/ExpenseTracker.sln --verify-no-changes
dotnet build backend/ExpenseTracker.sln
dotnet test backend/ExpenseTracker.sln --no-build
npm --prefix frontend run format:check
npm --prefix frontend run lint
npm --prefix frontend run typecheck
npm --prefix frontend test -- --run
npm --prefix frontend run build
python -m unittest discover tests/platform -v
docker compose --env-file .env.example config --quiet
```

The Compose render uses sentinel values only to validate configuration; it does not start services. For the end-to-end smoke, create a private ignored `.env` as shown in the runbook and run `python scripts/smoke_local_platform.py --project-name expense-tracker-local-smoke --timeout-seconds 180 --remove-volumes`. The smoke's project name must be dedicated because volume removal is destructive for that project. Stop any normal Compose instance first to free ports 3000 and 5000.
