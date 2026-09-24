# Expense Tracker

A privacy-first cross-border personal-finance application for freelancers and remote workers.

## Sprint 0 status

Sprint 0 is underway. Its goal is to produce a working full-stack skeleton where the frontend, backend, and MongoDB run locally and are ready for MVP feature development.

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

- .NET SDK (version will be pinned during backend setup)
- Node.js 24.21.0 and npm 11.20.0 (enforced by the frontend workspace)
- Docker Desktop with Docker Compose

## Local configuration

Create local configuration files from the committed examples:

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
- `API_BASE_URL` (optional): server-only local upstream override for a Next.js proxy; never expose it with a `NEXT_PUBLIC_` prefix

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
