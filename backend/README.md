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

## Build

From the repository root:

```bash
dotnet restore backend/ExpenseTracker.sln
dotnet build backend/ExpenseTracker.sln --configuration Release --no-restore
```

## Run

Development defaults point to MongoDB at `mongodb://localhost:27017` and database `expense_tracker`.

```bash
dotnet run --project backend/src/ExpenseTracker.Api
```

Endpoints:

- `GET http://localhost:5000/`: service status
- `GET http://localhost:5000/health`: health check
- `GET http://localhost:5000/openapi/v1.json`: development OpenAPI document

Override configuration using standard ASP.NET Core environment variables:

```powershell
$env:MongoDb__ConnectionString = "mongodb://localhost:27017"
$env:MongoDb__DatabaseName = "expense_tracker"
dotnet run --project backend/src/ExpenseTracker.Api
```

The application validates MongoDB settings at startup and reports the missing key when a required value is blank.
