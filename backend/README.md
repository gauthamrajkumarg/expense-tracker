# Backend

ASP.NET Core API for Expense Tracker.

## Structure

- `src/ExpenseTracker.Api`: HTTP endpoints, middleware, configuration, and dependency composition
- `src/ExpenseTracker.Application`: use cases and service/repository contracts
- `src/ExpenseTracker.Domain`: entities, value objects, and business rules
- `src/ExpenseTracker.Infrastructure`: MongoDB and other external-system implementations
- `tests/ExpenseTracker.UnitTests`: isolated domain/application tests
- `tests/ExpenseTracker.IntegrationTests`: API and persistence integration tests

See [the architecture specification](../docs/architecture.md) for dependency rules.

## Requirements

- .NET SDK 10.0; `global.json` permits later 10.0 feature bands
- Docker engine for the Aspire-managed MongoDB container

## Build

From the repository root:

```bash
dotnet restore backend/ExpenseTracker.sln
dotnet build backend/ExpenseTracker.sln --configuration Release --no-restore
```

## Run

The primary full-stack workflow starts the API with Aspire. Set AppHost MongoDB credentials in .NET user secrets and run it from the repository root:

```bash
dotnet user-secrets set "Parameters:mongodb-username" "local_user" --project backend/src/ExpenseTracker.AppHost
dotnet user-secrets set "Parameters:mongodb-password" "choose-a-private-password" --project backend/src/ExpenseTracker.AppHost
dotnet run --project backend/src/ExpenseTracker.AppHost --launch-profile http
```

Replace the example password. Aspire manages the authenticated MongoDB connection and dashboard. See the [local platform runbook](../docs/runbooks/local-platform.md) for the fresh-clone workflow and Compose fallback.

To run only the API against an already running MongoDB instance, set its private connection string through local configuration or environment variables, then:

```bash
dotnet run --project backend/src/ExpenseTracker.Api
```

Endpoints:

- `GET http://localhost:5000/`: service status
- `GET http://localhost:5000/alive`: process liveness
- `GET http://localhost:5000/health`: readiness, including an authenticated MongoDB ping
- `GET http://localhost:5000/api/status`: status route used by the web proxy
- `GET http://localhost:5000/openapi/v1.json`: development OpenAPI document

Override configuration using standard ASP.NET Core environment variables:

```powershell
$env:MongoDb__ConnectionString = "mongodb://localhost:27017"
$env:MongoDb__DatabaseName = "expense_tracker"
dotnet run --project backend/src/ExpenseTracker.Api
```

The application validates MongoDB settings at startup and reports the missing key when a required value is blank. A successful `/alive` with failing `/health` means the process is running but the database is unavailable or authentication failed. Keep connection strings and other secrets out of logs and issue reports.
