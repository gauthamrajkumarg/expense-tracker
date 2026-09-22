# Repository guidance

## Code Review Rules

### User data boundaries

- Every read or write of user-owned data must be scoped by the authenticated user identifier; a resource ID alone must never authorize access.
- Flag credentials, tokens, connection strings, or personal financial data that could be committed, logged, returned in errors, or exposed through frontend `VITE_` variables.

### Architecture boundaries

- Keep Domain independent of ASP.NET Core, MongoDB, and Infrastructure.
- Application may depend on Domain; Infrastructure implements Application contracts; API is the composition root.
- Frontend components must not call backend endpoints directly; route requests through the shared client in `frontend/src/lib`.

### Behavioral verification

- New or changed API behavior needs focused automated coverage for success, validation, authorization, and user-isolation cases.
- Treat build, lint, formatting, and dependency-vulnerability checks as CI responsibilities; review comments should focus on consequential correctness, security, and architecture risks.
