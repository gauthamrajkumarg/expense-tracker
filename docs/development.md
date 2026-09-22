# Development workflow

## Install the pre-commit hook

The repository uses [pre-commit](https://pre-commit.com/) to run formatting, analyzer, test, and configuration checks before a commit is created.

Install `pre-commit` using your preferred Python tool, then initialize the repository hook:

```bash
python -m pip install pre-commit
dotnet restore backend/ExpenseTracker.sln
pre-commit install
```

The installation is per clone. The committed configuration is `.pre-commit-config.yaml`. Python is also used by the cross-platform backend configuration check.

## Checks

Every commit runs:

1. `dotnet format ... whitespace --verify-no-changes` for deterministic formatting.
2. `dotnet format ... analyzers --verify-no-changes` for .NET analyzer diagnostics that have fixes.
3. `dotnet test` in Release configuration.
4. `python backend/tests/verify_local_config.py` to verify missing and blank configuration failures, valid local JSON startup, and environment/command-line precedence.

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

Frontend lint, format, and test commands will be added to the same hook after the React workspace and package scripts are introduced in Sprint 0 issue #3.
