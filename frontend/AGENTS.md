# Frontend guidance

- Root `AGENTS.md` is inherited; this file specializes and overrides it for files under `frontend/`.
- Build the responsive web application with Next.js, strict TypeScript, Tailwind, and feature-first organization. Use npm in Sprint 0; do not introduce Nx, pnpm, Turborepo, Expo, or speculative packages.
- Consume the API only through the generated typed client exposed by the shared API boundary. Do not issue ad hoc endpoint requests from components or duplicate backend business rules.
- Treat server-only configuration as private. Validate intentionally public variables at startup and never expose secrets through `NEXT_PUBLIC_` values.
- Provide semantic, keyboard-operable interfaces with visible focus, meaningful labels, WCAG 2.2 AA contrast, and non-color cues for financial meaning. Cover loading, empty, success, validation, and failure states.
- Work test-first. Run the repository npm format, lint, type-check, test, generated-contract, and production-build scripts that apply to the change.
