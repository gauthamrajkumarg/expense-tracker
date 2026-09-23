# Environment configuration

The backend supports an ignored local JSON file for development and environment variables for deployment. The Next.js frontend uses an ignored `.env.local` file. Deployed values should come from the target platform's secret/configuration system.

## Backend

| Configuration key | Environment variable | Required | Example | Purpose |
| --- | --- | --- | --- | --- |
| `MongoDb:ConnectionString` | `MongoDb__ConnectionString` | Yes | `mongodb://localhost:27017` | MongoDB connection string |
| `MongoDb:DatabaseName` | `MongoDb__DatabaseName` | Yes | `expense_tracker` | Application database name |

ASP.NET Core maps `__` to nested configuration sections. Environment variables and command-line arguments override values from `appsettings.Local.json`.

At startup, validation rejects missing or blank values with a configuration error that names the missing key. Connection strings must never be written to application logs.

## Frontend

| Variable | Required | Example | Purpose |
| --- | --- | --- | --- |
| `NEXT_PUBLIC_API_BASE_URL` | Yes | `http://localhost:5000` | Base URL for backend API requests |

During frontend bootstrap, the configuration module must reject a missing value and an invalid/non-absolute URL before the application renders. Do not put secrets in `NEXT_PUBLIC_` variables: Next.js bundles them into browser-visible code. Server-only values must remain unprefixed and must not cross the client boundary.

## Local setup

From the repository root:

```powershell
Copy-Item backend/src/ExpenseTracker.Api/appsettings.Local.example.json backend/src/ExpenseTracker.Api/appsettings.Local.json
Copy-Item frontend/.env.example frontend/.env.local
```

On macOS or Linux:

```bash
cp backend/src/ExpenseTracker.Api/appsettings.Local.example.json backend/src/ExpenseTracker.Api/appsettings.Local.json
cp frontend/.env.example frontend/.env.local
```

Edit the copied files if your local ports or database settings differ. Both destinations are ignored by Git.

## Deployment

Supply `MongoDb__ConnectionString` and `MongoDb__DatabaseName` through the deployment environment. Use the platform's secret store for the MongoDB connection string and normal configuration for non-secret values. Environment variables take precedence over local JSON; do not deploy `appsettings.Local.json` or frontend local environment files.
