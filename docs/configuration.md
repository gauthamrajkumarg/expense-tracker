# Environment configuration

Configuration is supplied through environment variables. Local values belong in ignored environment files; deployed values should be provided by the target platform's secret/configuration system.

## Backend

| Variable | Required | Example | Purpose |
| --- | --- | --- | --- |
| `MongoDb__ConnectionString` | Yes | `mongodb://localhost:27017` | MongoDB connection string |
| `MongoDb__DatabaseName` | Yes | `expense_tracker` | Application database name |

ASP.NET Core maps `__` to nested configuration sections, so these variables become `MongoDb:ConnectionString` and `MongoDb:DatabaseName`.

During backend bootstrap, startup validation must reject missing or blank values with a configuration error that names the missing key. Connection strings must never be written to application logs.

## Frontend

| Variable | Required | Example | Purpose |
| --- | --- | --- | --- |
| `VITE_API_BASE_URL` | Yes | `http://localhost:5000` | Base URL for backend API requests |

During frontend bootstrap, the configuration module must reject a missing value and an invalid/non-absolute URL before the application renders. Do not put secrets in `VITE_` variables: Vite exposes them to browser code.

## Local setup

From the repository root:

```powershell
Copy-Item backend/.env.example backend/.env
Copy-Item frontend/.env.example frontend/.env.local
```

Then edit the copied files if your local ports or database settings differ. Both destinations are ignored by Git.

## Deployment

Supply the same keys through the deployment environment. Use the platform's secret store for the MongoDB connection string and normal configuration for non-secret values. Do not deploy committed local environment files.
