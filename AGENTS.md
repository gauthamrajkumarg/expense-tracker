# Repository guidance

## Architecture and layout

- Keep the monorepo language-agnostic and the API and web applications separately deployable.
- `backend/` is ASP.NET Core 10/C# on Kestrel with Domain, Application, Infrastructure, and API boundaries. Do not rewrite the backend in TypeScript.
- `frontend/` is Next.js, TypeScript, and Tailwind. Use npm during Sprint 0; do not add Nx, pnpm, Turborepo, or Expo without an approved decision.
- MongoDB is the application store. ASP.NET OpenAPI is the authoritative HTTP contract; generate the shared typed TypeScript client and fail CI when committed output is stale.
- OpenTelemetry is the vendor-neutral telemetry contract. Aspire is the primary local application model; Docker Compose is the portable fallback. `deploy/` owns future hardened images and Helm/Kubernetes assets.
- For orchestration or deployment assets outside `deploy/`, also follow `deploy/AGENTS.md`.
- `develop` is the integration branch; keep `main` stable and release-ready.

## Change workflow

- Start from acceptance criteria, write a focused failing test, implement the smallest change, then run the relevant full verification suite.
- Use isolated worktrees for parallel writers and assign non-overlapping file ownership. One orchestrator integrates shared contracts and files.
- Run controlled waves: independent implementation first; testing and review after implementation; documentation and backlog reconciliation after decisions are accepted. Do not run overlapping implementers on shared files.
- Developers implement and test within their area. Test engineering independently verifies behavior. Documentation owns durable docs. Platform owns Aspire, Compose, images, Helm, Kubernetes, and observability. Reviewers report findings and git/CI recommendations without editing.
- Keep changes scoped. Record evidence, commands, and remaining concerns in the handoff.

## Code review rules

### User data boundaries

- Every read or write of user-owned data must be scoped by the authenticated user identifier; a resource ID alone must never authorize access.
- Flag credentials, tokens, connection strings, or personal financial data that could be committed, logged, returned in errors, or exposed through public frontend variables.

### Architecture boundaries

- Keep Domain independent of ASP.NET Core, MongoDB, and Infrastructure.
- Application may depend on Domain; Infrastructure implements Application contracts; API is the composition root.
- Frontend features must access backend endpoints only through the generated shared client.

### Behavioral verification

- New or changed behavior needs focused automated coverage for success, validation, authorization, failure, and user-isolation cases where applicable.
- Verify formatting, linting, types, tests, builds, generated contracts, and security checks relevant to the change.
- Review for consequential correctness, security, privacy, architecture, and missing-test risks; avoid style-only churn.

## Merge and completion gates

- Merge only when the expected head SHA is unchanged, required CI is green, acceptance criteria are met, and no Critical or Important review finding remains.
- Done means the implementation, tests, generated artifacts, configuration, and durable documentation agree and a fresh clone has no undocumented setup step.
