# Expense Tracker

A modern, user-friendly expense tracking application.

## Sprint 0 status

Sprint 0 is underway. Its goal is to produce a working full-stack skeleton where the frontend, backend, and MongoDB run locally and are ready for MVP feature development.

## Repository layout

```text
.
├── backend/    # ASP.NET Core Web API and supporting projects
├── frontend/   # React, TypeScript, and Tailwind CSS client
├── docs/       # Architecture and project documentation
└── .github/    # GitHub repository configuration
```

## Prerequisites

Install these tools before starting local development:

- .NET SDK (version will be pinned during backend setup)
- Node.js and npm (version will be pinned during frontend setup)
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
- `VITE_API_BASE_URL`: absolute backend URL used by the frontend

Local configuration files are ignored by Git. Only the `appsettings.Local.example.json` and `.env.example` templates should be committed. Deployment environment variables use `MongoDb__ConnectionString` and `MongoDb__DatabaseName` and override the local JSON file. See [docs/configuration.md](docs/configuration.md) for the configuration contract and validation rules.

## Tech stack

- Backend: .NET Core Web API
- Database: MongoDB
- Frontend: React + TypeScript
- Styling: Tailwind CSS
- Project management: GitHub Projects (Agile)

## MVP 1 goals

- User authentication
- Expense and category management
- Monthly dashboard with charts
- Budget tracking
- CSV export

## Agile process

- Solo Agile using GitHub Projects
- Sprint-based delivery
- Issues represent user stories or setup tasks
- Pull requests are linked to issues

## Branches

- `main`: stable releases
- `develop`: integration branch
- Feature and sprint branches merge into `develop` through pull requests
