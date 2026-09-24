# Development workflow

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

Use Node.js 24.21.0 and npm 11.20.0. Install with `npm ci --prefix frontend`, start with `npm --prefix frontend run dev`, and run `format:check`, `lint`, `typecheck`, `test`, and `build` before opening a PR. Pre-commit runs the first four verification commands for frontend changes; CI also runs the production build.

The component foundation uses selective repository-owned shadcn/Radix primitives and semantic Tailwind tokens. Storybook and charts are deferred until product requirements justify them.

