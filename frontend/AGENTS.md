<!-- BEGIN:nextjs-agent-rules -->

# This is NOT the Next.js you know

This version has breaking changes — APIs, conventions, and file structure may all differ from your training data. Read the relevant guide in `node_modules/next/dist/docs/` (resolved from this file's directory; in monorepos the `next` package may not be visible from the repo root) before writing any code. Heed deprecation notices.

This block is written and re-added by `next dev` — verify at `node_modules/next/dist/server/lib/generate-agent-files.js`. Removing it from a diff only re-creates the uncommitted change; committing it with your work keeps the tree clean.

<!-- END:nextjs-agent-rules -->

# Frontend guidance

- Root `AGENTS.md` is inherited; this file specializes and overrides it for files under `frontend/`.
- Build the responsive web application with Next.js, strict TypeScript, Tailwind, and feature-first organization. Use npm in Sprint 0; do not introduce Nx, pnpm, Turborepo, Expo, or speculative packages.
- Consume the API through `frontend/src/lib/api/client.ts` or feature adapters built on it. Generated paths already include `/api`; keep the shared client's base empty so browser requests remain same-origin. Do not create handwritten transport DTOs, issue raw fetch calls to feature endpoints, construct private upstream URLs, or duplicate backend business rules. Presentation view models may differ from transport types.
- Treat server-only configuration as private. Validate intentionally public variables at startup and never expose secrets through `NEXT_PUBLIC_` values.
- Provide semantic, keyboard-operable interfaces with visible focus, meaningful labels, WCAG 2.2 AA contrast, and non-color cues for financial meaning. Cover loading, empty, success, validation, and failure states.
- Work test-first. Run the repository npm format, lint, type-check, test, generated-contract, and production-build scripts that apply to the change.
