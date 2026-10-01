# Frontend

Next.js 16, React 19, strict TypeScript, and Tailwind CSS 4 power the mobile-first web application.

## Toolchain

- Node.js 24.21.0 (see `.nvmrc`)
- npm 11.20.0

Install with `npm ci --prefix frontend`. Run `dev`, `format:check`, `lint`, `typecheck`, `test`, and `build` through `npm --prefix frontend run <script>`.

The root route contains presentation-only demo data. ASP.NET Core OpenAPI is the authoritative HTTP contract. Browser API calls use the shared client at `frontend/src/lib/api/client.ts`, whose empty base combines with generated `/api` paths into same-origin requests. The committed generator-owned definitions are at `frontend/src/lib/api/generated/schema.d.ts`; do not edit them by hand. Required runtime `API_BASE_URL` is server-only. Copy `.env.example` to the ignored `.env.local` before starting the server directly; Aspire and Compose supply this setting automatically. Builds do not require it.

After a backend endpoint or transport DTO change, run `npm --prefix frontend run api:generate` and `npm --prefix frontend run api:check` from the repository root. From `frontend/`, use `npm run api:generate` and `npm run api:check`. Commit the backend change and regenerated definitions in the same pull request. The [development guide](../docs/development.md#generated-api-contract) explains tool setup and failed generation stages. Feature code must use the shared client or an adapter over it, not handwritten transport DTOs or raw endpoint requests.

UI primitives are repository-owned under `src/components/ui`. Add a shadcn component only when a product flow requires it with `npx shadcn@latest add <component>`, then adapt it to the semantic tokens and accessibility rules. Storybook and charting remain deferred until real product requirements justify them.
