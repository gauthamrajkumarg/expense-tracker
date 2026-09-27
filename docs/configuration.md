# Environment configuration

The backend supports an ignored local JSON file for development and environment variables for deployment. The Next.js frontend uses an ignored `.env.local` file. Deployed values should come from the target platform's secret/configuration system.

For the primary Aspire workflow, store `Parameters:mongodb-username` and `Parameters:mongodb-password` in the AppHost's .NET user secrets (see the [local platform runbook](runbooks/local-platform.md)). AppHost injects the MongoDB connection and the web's server-only API URL. These development secrets stay outside the clone and must not be committed or placed in public frontend variables.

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
| Browser API path | Not configurable | `/api` | Same-origin path used by the generated client in browser code |
| `API_BASE_URL` | No | `http://localhost:5000` | Server-only upstream override for local Next.js proxying |

Browser code must always use the relative `/api` path. Aspire, Docker Compose, or the deployment Gateway maps that path to the API, allowing the same built web image digest to move between environments. When `API_BASE_URL` is supplied to server-side code, startup validation must reject a blank or invalid absolute URL. Never add a `NEXT_PUBLIC_` API origin: Next.js would freeze it into browser-visible build output. Server-only values must remain unprefixed and must not cross the client boundary.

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

For the Compose fallback, copy the root `.env.example` to an ignored `.env` and replace both `MONGO_ROOT_USERNAME` and `MONGO_ROOT_PASSWORD` sentinels. MongoDB refuses to start with the example values. Use URI-unreserved password characters until URL encoding is configured. Do not share `.env` or rendered Compose output, which can contain the authenticated connection string. Normal `docker compose down` preserves the named database volume; `docker compose down --volumes` is destructive and erases its data. See the runbook for the exact startup and stop commands.

## Deployment

Supply `MongoDb__ConnectionString` and `MongoDb__DatabaseName` through the deployment environment. Route the web application's `/api` path to the API through the platform Gateway; do not rebuild the web image per environment. Use the platform's secret store for the MongoDB connection string and normal configuration for non-secret values. Environment variables take precedence over local JSON; do not deploy `appsettings.Local.json` or frontend local environment files.
