# Backend guidance

- Root `AGENTS.md` is inherited; this file specializes and overrides it for files under `backend/`.
- Preserve Clean Architecture dependencies: Domain has no framework or data-store dependencies; Application depends on Domain; Infrastructure implements Application contracts; API is the Kestrel composition and HTTP boundary.
- Keep authoritative business rules in Domain/Application and expose the ASP.NET Core OpenAPI contract from API. After any endpoint, transport DTO, or documented response change, run `npm --prefix frontend run api:generate` from the repository root and include the regenerated `frontend/src/lib/api/generated/schema.d.ts` with the backend change. Run `npm --prefix frontend run api:check` before handoff; CI rejects stale output.
- Model money with decimal-safe values and explicit ISO 4217 currency codes. Preserve original and normalized amounts plus rate source and effective time.
- Derive user identity from the authenticated principal. Scope every user-owned query and mutation by that identity and cover cross-user denial in tests.
- Keep MongoDB, identity, exchange-rate, telemetry, and other external integrations behind Application interfaces. Validate options at startup; never commit secrets or log financial content.
- Work test-first. From `backend/`, run `dotnet format ExpenseTracker.sln --verify-no-changes`, `dotnet build ExpenseTracker.sln`, and `dotnet test ExpenseTracker.sln` when the solution supports them; report any narrower command and why. Running .NET commands there selects `backend/global.json`.
