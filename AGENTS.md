# Repository guidance

## Architecture and layout

- Keep the monorepo language-agnostic and the API and web applications separately deployable.
- `backend/` is ASP.NET Core 10/C# on Kestrel with Domain, Application, Infrastructure, and API boundaries. Do not rewrite the backend in TypeScript.
- `frontend/` is Next.js, TypeScript, and Tailwind. Use npm during Sprint 0; do not add Nx, pnpm, Turborepo, or Expo without an approved decision.
- MongoDB is the application store. ASP.NET OpenAPI is the authoritative HTTP contract; generate the shared typed TypeScript client and fail CI when committed output is stale.
- Commit backend contract changes and regenerated `frontend/src/lib/api/generated/schema.d.ts` in the same pull request. Run `npm --prefix frontend run api:generate` after endpoint, transport DTO, or response changes; CI owns stale-output enforcement through the non-mutating `api:check` gate.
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

## Pull request ownership and merge gates

- Only the repository owner may approve or merge a pull request. Agents must never submit an approval, enable auto-merge, or merge on the owner's behalf.
- Before presenting a pull request as ready for owner approval, inspect every review and inline comment. Fix relevant findings or document a technically supported rebuttal for irrelevant findings, reply in the original thread, and ensure no actionable conversation remains unresolved.
- Re-fetch the pull request immediately before handoff. The expected head SHA must be unchanged, required CI must be green, acceptance criteria must be met, and no Critical or Important finding may remain.
- Agents retain responsibility for the PR while any review, comment, check, acceptance criterion, or head-SHA verification remains pending. Do not assign the PR to the owner, request owner action, or describe it as ready during this phase.
- Only after every gate passes, assign the PR to the owner and post a concise handoff containing the final head SHA, CI results, review disposition, and confirmation that all actionable threads are resolved.
- Agents may prepare commits, request reviews, reply to comments, and report merge readiness; the final approval decision and merge action always belong to the owner.
- Done means the implementation, tests, generated artifacts, configuration, and durable documentation agree and a fresh clone has no undocumented setup step.
