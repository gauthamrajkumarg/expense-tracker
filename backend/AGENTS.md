# Backend guidance

- Root `AGENTS.md` is inherited; this file specializes and overrides it for files under `backend/`.
- Preserve Clean Architecture dependencies: Domain has no framework or data-store dependencies; Application depends on Domain; Infrastructure implements Application contracts; API is the Kestrel composition and HTTP boundary.
- Keep authoritative business rules in Domain/Application and expose the ASP.NET Core OpenAPI contract from API. Contract changes must regenerate the typed frontend client and pass stale-output detection.
- Model money with decimal-safe values and explicit ISO 4217 currency codes. Preserve original and normalized amounts plus rate source and effective time.
- Derive user identity from the authenticated principal. Scope every user-owned query and mutation by that identity and cover cross-user denial in tests.
- Keep MongoDB, identity, exchange-rate, telemetry, and other external integrations behind Application interfaces. Validate options at startup; never commit secrets or log financial content.
- Work test-first. Run `dotnet format --verify-no-changes`, `dotnet build backend/ExpenseTracker.sln`, and `dotnet test backend/ExpenseTracker.sln` when the solution supports them; report any narrower command and why.
