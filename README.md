# Expense Tracker

A privacy-first cross-border personal-finance application for freelancers and remote workers.

## Sprint 0 status

Sprint 0 provides a local full-stack skeleton: Next.js web, ASP.NET Core API, authenticated MongoDB, and OpenTelemetry. The Aspire AppHost is the primary development entry point; Docker Compose is a portable fallback.

## Repository layout

```text
.
├── backend/    # ASP.NET Core Web API and supporting projects
├── frontend/   # Next.js, TypeScript, and Tailwind CSS web application
├── docs/       # Architecture and project documentation
└── .github/    # GitHub repository configuration
```

## Prerequisites

Install these tools before starting local development:

- .NET 10 SDK pinned by `backend/global.json`
- Node.js 24.21.0 and npm 11.20.0 (enforced by the frontend workspace)
- Docker Desktop with Docker Compose

## Start locally

From a fresh clone, set the AppHost MongoDB credentials in .NET user secrets, then run:

```bash
dotnet user-secrets set "Parameters:mongodb-username" "local_user" --project backend/src/ExpenseTracker.AppHost
dotnet user-secrets set "Parameters:mongodb-password" "choose-a-private-password" --project backend/src/ExpenseTracker.AppHost
dotnet run --project backend/src/ExpenseTracker.AppHost --launch-profile http
```

Replace the example password with a private value. Open the Aspire dashboard URL printed in the terminal, then the web app at http://localhost:3000/. API readiness at http://localhost:5000/health proves MongoDB connectivity. Stop with Ctrl+C. See the [local platform runbook](docs/runbooks/local-platform.md) for health checks, troubleshooting, telemetry, and the Compose fallback.

## API contract workflow

ASP.NET Core OpenAPI is the authoritative HTTP contract. The committed, generator-owned TypeScript definitions are at `frontend/src/lib/api/generated/schema.d.ts`; do not edit them by hand. From the repository root, run `npm --prefix frontend run api:generate` after an endpoint or transport response change and `npm --prefix frontend run api:check` to verify the committed output. Include backend contract changes and generated output in the same pull request. The [development guide](docs/development.md#generated-api-contract) covers prerequisites, frontend-directory commands, and troubleshooting.

## Local configuration

For separately run API/web processes, create local configuration files from the committed examples. The Aspire AppHost supplies these connections for its managed processes:

```powershell
Copy-Item backend/src/ExpenseTracker.Api/appsettings.Local.example.json backend/src/ExpenseTracker.Api/appsettings.Local.json
Copy-Item frontend/.env.example frontend/.env.local
```

On macOS or Linux:

```bash
cp backend/src/ExpenseTracker.Api/appsettings.Local.example.json backend/src/ExpenseTracker.Api/appsettings.Local.json
cp frontend/.env.example frontend/.env.local
```

The required settings are:

- `MongoDb:ConnectionString`: MongoDB connection string used by the backend
- `MongoDb:DatabaseName`: MongoDB database used by the backend
- Browser API path: the frontend always calls the same-origin relative `/api` path; Aspire, Compose, or the deployment gateway supplies environment-specific routing
- `API_BASE_URL` (required at server startup): server-only upstream for the Next.js proxy; never expose it with a `NEXT_PUBLIC_` prefix. Builds do not require it.

Local configuration files are ignored by Git. Only the `appsettings.Local.example.json` and `.env.example` templates should be committed. Browser builds contain no environment-specific API origin, so one web image can be promoted unchanged between environments. Deployment environment variables use `MongoDb__ConnectionString` and `MongoDb__DatabaseName` and override the local JSON file. See [docs/configuration.md](docs/configuration.md) for the configuration contract and validation rules.

## Tech stack

- Backend: .NET Core Web API
- Database: MongoDB
- Frontend: Next.js + TypeScript
- Styling: Tailwind CSS
- Project management: GitHub Projects (Agile)

## MVP goals

- OIDC authentication with strict cross-user isolation
- Account-linked income and expense tracking
- Historical exchange-rate normalization with conversion provenance
- Safe statement import, explainable organization, and recurring-cost review
- Cash-flow, budget, and runway insights
- Privacy controls and a production-ready portfolio release

## Agile process

- Solo Agile using GitHub Projects
- Sprint-based delivery
- Issues represent user stories or setup tasks
- Pull requests are linked to issues

## Branches

- `main`: stable releases
- `develop`: integration branch
- Feature and sprint branches merge into `develop` through pull requests
