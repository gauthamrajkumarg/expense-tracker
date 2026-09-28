# Frontend

Next.js 16, React 19, strict TypeScript, and Tailwind CSS 4 power the mobile-first web application.

## Toolchain

- Node.js 24.21.0 (see `.nvmrc`)
- npm 11.20.0

Install with `npm ci --prefix frontend`. Run `dev`, `format:check`, `lint`, `typecheck`, `test`, and `build` through `npm --prefix frontend run <script>`.

The root route contains presentation-only demo data. Browser API calls will use the generated client and same-origin `/api`; required runtime `API_BASE_URL` is server-only. Copy `.env.example` to the ignored `.env.local` before starting the server directly; Aspire and Compose supply this setting automatically. Builds do not require it.

UI primitives are repository-owned under `src/components/ui`. Add a shadcn component only when a product flow requires it with `npx shadcn@latest add <component>`, then adapt it to the semantic tokens and accessibility rules. Storybook and charting remain deferred until real product requirements justify them.
