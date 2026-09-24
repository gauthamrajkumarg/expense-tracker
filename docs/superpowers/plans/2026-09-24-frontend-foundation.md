# Sprint 0 Frontend Foundation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Deliver issue #3 as a reproducible, accessible Next.js shell with a selective shadcn/Radix component foundation, product-owned design tokens, and enforced frontend quality gates.

**Architecture:** The frontend remains a separately deployable Next.js App Router application under `frontend/`. Repository-owned shadcn components live in `src/components/ui`, product shell components live in `src/components/shell`, and browser API traffic is reserved for the same-origin `/api` boundary. Static demonstration data proves presentation behavior without implementing product features or transport models.

**Tech Stack:** Node.js 24.21.0 LTS, npm 11.20.0, Next.js 16 App Router, React 19, strict TypeScript, Tailwind CSS 4, shadcn/ui, Radix primitives, Lucide, Sonner, Vitest, Testing Library, jest-dom, axe-core, ESLint, Prettier.

**Spec:** `docs/superpowers/specs/2026-09-24-frontend-foundation-design.md`

## Global Constraints

- Use npm during Sprint 0; do not add Nx, pnpm, Turborepo, Expo, React Native, or a second frontend.
- Add shadcn components only when required by the shell; do not install the full catalogue.
- Prefer Server Components and add `"use client"` only for browser state or interactive primitives.
- Browser requests use relative `/api`; never add an environment-specific `NEXT_PUBLIC_` API origin.
- Keep fixture data presentation-only and do not duplicate future API transport models.
- Meet WCAG 2.2 AA contrast and never communicate financial meaning using color alone.
- Do not introduce Storybook, charting, form, schema, animation, PWA, or native dependencies in this story.
- No authentication, transaction management, dashboard logic, or live API integration belongs in issue #3.
- Every task uses test-first changes where behavior is introduced and ends with a focused commit.

## Review Focus

- At a 320px viewport, navigation and summary content must remain usable without horizontal overflow; Task 4 adds a narrow-viewport test.
- With JavaScript-driven navigation controls, keyboard focus must enter, leave, and return from the mobile sheet correctly; Task 4 adds keyboard interaction coverage.
- Income and expense values must remain distinguishable when color is unavailable; Task 3 asserts signed values and visible text labels.
- When the saved theme is absent or invalid, the document must use a stable system-theme fallback without hydration mismatch; Task 2 tests theme initialization.
- A fresh clone with only committed files must install from the lockfile and pass format, lint, type-check, test, and build; Task 5 executes the complete clean-install verification.

---

### Task 1: Scaffold the pinned Next.js quality baseline

**Files:**
- Create: `frontend/package.json`
- Create: `frontend/package-lock.json`
- Create: `frontend/.nvmrc`
- Create: `frontend/.npmrc`
- Create: `frontend/next.config.ts`
- Create: `frontend/tsconfig.json`
- Create: `frontend/eslint.config.mjs`
- Create: `frontend/postcss.config.mjs`
- Create: `frontend/prettier.config.mjs`
- Create: `frontend/vitest.config.ts`
- Create: `frontend/src/test/setup.ts`
- Create: `frontend/src/app/layout.tsx`
- Create: `frontend/src/app/page.tsx`
- Create: `frontend/src/app/globals.css`
- Create: `frontend/src/app/page.test.tsx`
- Modify: `frontend/.gitignore`

**Interfaces:**
- Consumes: repository `frontend/AGENTS.md` rules.
- Produces: npm scripts `dev`, `build`, `start`, `format`, `format:check`, `lint`, `typecheck`, and `test`; path alias `@/* -> ./src/*`; shared Vitest DOM setup.

- [ ] **Step 1: Pin the runtime**

Create `frontend/.nvmrc`:

```text
24.21.0
```

Create `frontend/.npmrc`:

```ini
engine-strict=true
fund=false
audit=true
```

Set these fields when the package manifest is generated:

```json
{
  "private": true,
  "packageManager": "npm@11.20.0",
  "engines": {
    "node": "24.21.x",
    "npm": "11.20.x"
  }
}
```

- [ ] **Step 2: Generate the framework baseline**

From the repository root, preserve the existing `frontend/AGENTS.md`, `frontend/README.md`, and `frontend/.env.example`, then run the current stable Create Next App non-interactively into a temporary sibling directory with TypeScript, ESLint, Tailwind, App Router, `src/`, npm, and alias `@/*`. Move only the generated application/configuration files into `frontend/`; do not overwrite the preserved repository guidance.

Run:

```bash
npx create-next-app@latest frontend-scaffold --ts --eslint --tailwind --app --src-dir --use-npm --import-alias "@/*"
```

Expected: generated dependencies resolve to stable Next.js 16 and React 19 releases, not canary versions.

- [ ] **Step 3: Add test and formatting dependencies**

From `frontend/`, install exact dev dependencies using the versions resolved by npm on the implementation date and commit the resulting lockfile:

```bash
npm install --save-dev vitest jsdom @vitejs/plugin-react @testing-library/react @testing-library/jest-dom @testing-library/user-event axe-core prettier prettier-plugin-tailwindcss
```

Add scripts:

```json
{
  "scripts": {
    "dev": "next dev",
    "build": "next build",
    "start": "next start",
    "format": "prettier --write .",
    "format:check": "prettier --check .",
    "lint": "eslint . --max-warnings=0",
    "typecheck": "tsc --noEmit",
    "test": "vitest run",
    "test:watch": "vitest"
  }
}
```

- [ ] **Step 4: Write the failing smoke test**

Create `frontend/src/app/page.test.tsx`:

```tsx
import { render, screen } from "@testing-library/react";
import Home from "./page";

describe("Home", () => {
  it("identifies the product and its cross-border purpose", () => {
    render(<Home />);

    expect(
      screen.getByRole("heading", { name: /expense tracker/i }),
    ).toBeInTheDocument();
    expect(screen.getByText(/cross-border personal finance/i)).toBeInTheDocument();
  });
});
```

- [ ] **Step 5: Configure Vitest and verify the test fails**

Configure `vitest.config.ts` with the React plugin, `jsdom`, alias `@` to `./src`, and setup file `./src/test/setup.ts`. Import `@testing-library/jest-dom/vitest` from the setup file.

Run:

```bash
cd frontend
npm test -- src/app/page.test.tsx
```

Expected: FAIL because the generated page does not contain the required product heading and positioning.

- [ ] **Step 6: Add the minimal accessible page and root metadata**

Make `page.tsx` a Server Component that renders a `main`, an `h1` named “Expense Tracker,” and the text “Cross-border personal finance for independent lives.” Set root metadata title and description in `layout.tsx`; keep the generated font integration local to Next.js.

- [ ] **Step 7: Run the task gates**

Run:

```bash
npm run format
npm run lint
npm run typecheck
npm test
npm run build
```

Expected: every command exits zero and `next build` completes without a runtime configuration requirement.

- [ ] **Step 8: Commit**

```bash
git add frontend
git commit -m "feat(frontend): scaffold Next.js quality baseline"
```

### Task 2: Establish semantic tokens and reliable theme behavior

**Files:**
- Modify: `frontend/src/app/globals.css`
- Modify: `frontend/src/app/layout.tsx`
- Create: `frontend/src/components/theme/theme-provider.tsx`
- Create: `frontend/src/components/theme/theme-toggle.tsx`
- Create: `frontend/src/components/theme/theme-provider.test.tsx`
- Create: `frontend/src/lib/theme.ts`
- Create: `frontend/src/lib/theme.test.ts`

**Interfaces:**
- Consumes: Tailwind 4 global CSS and React layout from Task 1.
- Produces: `Theme = "light" | "dark" | "system"`, `resolveTheme(saved: string | null, prefersDark: boolean): "light" | "dark"`, `ThemeProvider`, and `ThemeToggle`.

- [ ] **Step 1: Write failing theme resolution tests**

Create tests covering valid light/dark choices, missing storage using the system preference, and an invalid stored value falling back to the system preference:

```ts
import { describe, expect, it } from "vitest";
import { resolveTheme } from "./theme";

describe("resolveTheme", () => {
  it.each([
    ["light", true, "light"],
    ["dark", false, "dark"],
    [null, true, "dark"],
    ["unknown", false, "light"],
  ])("resolves %s with prefersDark=%s", (saved, prefersDark, expected) => {
    expect(resolveTheme(saved, prefersDark)).toBe(expected);
  });
});
```

Run `npm test -- src/lib/theme.test.ts`.

Expected: FAIL because `resolveTheme` does not exist.

- [ ] **Step 2: Implement deterministic theme resolution**

Implement the exact public types and function:

```ts
export type Theme = "light" | "dark" | "system";
export type ResolvedTheme = Exclude<Theme, "system">;

export function resolveTheme(
  saved: string | null,
  prefersDark: boolean,
): ResolvedTheme {
  if (saved === "light" || saved === "dark") return saved;
  return prefersDark ? "dark" : "light";
}
```

Run the focused test and expect PASS.

- [ ] **Step 3: Define semantic CSS tokens**

Replace generic starter colors with semantic light and dark tokens for background, surface, muted surface, border, foreground, muted foreground, primary, accent, positive, negative, warning, destructive, and focus ring. Use OKLCH values and map them into Tailwind with `@theme inline`. Add `font-variant-numeric: tabular-nums` to a reusable `.financial-number` utility.

Do not name application classes after literal colors.

- [ ] **Step 4: Write failing provider behavior tests**

Test that the provider:

1. applies the resolved class to `document.documentElement`;
2. stores a user-selected theme;
3. treats an invalid stored value as system;
4. renders without throwing when `matchMedia` is unavailable during test/server execution.

Run `npm test -- src/components/theme/theme-provider.test.tsx`.

Expected: FAIL because the provider is absent.

- [ ] **Step 5: Implement the provider and toggle**

Implement `ThemeProvider` as the smallest Client Component that owns storage and media-query interaction. Keep `layout.tsx` server-rendered, add `suppressHydrationWarning` to `html`, and wrap children in the provider. The toggle must have an accessible name that communicates the next action.

- [ ] **Step 6: Verify accessibility and quality**

Run:

```bash
npm test -- src/lib/theme.test.ts src/components/theme/theme-provider.test.tsx
npm run lint
npm run typecheck
npm run build
```

Expected: all pass with no hydration or client-boundary warning.

- [ ] **Step 7: Commit**

```bash
git add frontend/src
git commit -m "feat(frontend): add semantic theme foundation"
```

### Task 3: Add only the required accessible UI primitives

**Files:**
- Create: `frontend/components.json`
- Create: `frontend/src/lib/utils.ts`
- Create: `frontend/src/components/ui/button.tsx`
- Create: `frontend/src/components/ui/card.tsx`
- Create: `frontend/src/components/ui/badge.tsx`
- Create: `frontend/src/components/ui/alert.tsx`
- Create: `frontend/src/components/ui/skeleton.tsx`
- Create: `frontend/src/components/ui/sheet.tsx`
- Create: `frontend/src/components/ui/tooltip.tsx`
- Create: `frontend/src/components/ui/sonner.tsx`
- Create: `frontend/src/components/ui/financial-amount.tsx`
- Create: `frontend/src/components/ui/financial-amount.test.tsx`

**Interfaces:**
- Consumes: semantic CSS variables from Task 2.
- Produces: repository-owned shadcn primitives and `FinancialAmount({ amount: string, currency: string, direction: "income" | "expense" | "neutral" })`.

- [ ] **Step 1: Initialize shadcn without installing a catalogue**

Run from `frontend/`:

```bash
npx shadcn@latest init
```

Select the existing Tailwind CSS file, CSS variables, `@/components`, `@/components/ui`, and `@/lib/utils`. Preserve the product token values rather than accepting a replacement generic palette.

- [ ] **Step 2: Add the exact shell primitives**

Run:

```bash
npx shadcn@latest add button card badge alert skeleton sheet tooltip sonner
```

Inspect generated dependencies and files. Reject unrelated registry items or example blocks.

- [ ] **Step 3: Write the failing financial semantics test**

```tsx
import { render, screen } from "@testing-library/react";
import { FinancialAmount } from "./financial-amount";

describe("FinancialAmount", () => {
  it("expresses direction with text and sign rather than color alone", () => {
    render(
      <>
        <FinancialAmount amount="2,400.00" currency="USD" direction="income" />
        <FinancialAmount amount="850.00" currency="EUR" direction="expense" />
      </>,
    );

    expect(screen.getByText("+ USD 2,400.00")).toHaveAccessibleName(
      "Income: USD 2,400.00",
    );
    expect(screen.getByText("− EUR 850.00")).toHaveAccessibleName(
      "Expense: EUR 850.00",
    );
  });
});
```

Run `npm test -- src/components/ui/financial-amount.test.tsx`.

Expected: FAIL because the component does not exist.

- [ ] **Step 4: Implement the financial amount component**

Render a semantic text element with `financial-number`, a visible plus/minus sign, direction-specific token class, and explicit accessible label. Do not parse or calculate money in this presentation component.

- [ ] **Step 5: Check generated primitive boundaries**

Confirm only `sheet.tsx`, `tooltip.tsx`, `sonner.tsx`, and theme controls use `"use client"`. Button, card, badge, alert, skeleton, and financial amount remain server-compatible unless their generated implementation genuinely requires a client primitive.

- [ ] **Step 6: Run the gates**

Run:

```bash
npm run format
npm run lint
npm run typecheck
npm test
npm run build
```

Expected: all pass.

- [ ] **Step 7: Commit**

```bash
git add frontend
git commit -m "feat(frontend): add accessible UI primitives"
```

### Task 4: Build the responsive demonstration shell

**Files:**
- Create: `frontend/src/components/shell/app-header.tsx`
- Create: `frontend/src/components/shell/mobile-navigation.tsx`
- Create: `frontend/src/components/shell/summary-card.tsx`
- Create: `frontend/src/components/shell/state-preview.tsx`
- Create: `frontend/src/components/shell/app-shell.tsx`
- Create: `frontend/src/components/shell/app-shell.test.tsx`
- Create: `frontend/src/components/shell/mobile-navigation.test.tsx`
- Create: `frontend/src/features/overview/demo-overview.ts`
- Modify: `frontend/src/app/page.tsx`

**Interfaces:**
- Consumes: Task 2 theme controls and Task 3 UI primitives.
- Produces: `AppShell`, `MobileNavigation`, and immutable `demoOverview` presentation fixture.

- [ ] **Step 1: Define presentation-only fixture data**

Create an `as const` fixture containing:

- home currency USD;
- current balance USD 12,450;
- monthly income USD 6,200;
- monthly expenses USD 3,480;
- a EUR 850 expense;
- runway of 3.6 months.

Export it as `demoOverview`. Add a file comment stating that it is presentation-only and must not become an API contract.

- [ ] **Step 2: Write failing shell behavior tests**

Test the following user-visible behavior:

- one `main` landmark and one level-one heading;
- a skip link targeting the main content;
- visible “Income” and “Expenses” labels paired with signed financial amounts;
- visible USD and EUR context;
- loading, empty, and error preview headings;
- no element carries financial meaning through a color-only accessible name;
- axe-core reports no violations for the rendered static shell.

Run `npm test -- src/components/shell/app-shell.test.tsx`.

Expected: FAIL because the shell components do not exist.

- [ ] **Step 3: Write failing mobile navigation tests**

Use Testing Library and user-event to verify:

- the menu button is named “Open navigation”;
- Enter opens the sheet;
- the dialog is named “Navigation”;
- Escape closes the sheet;
- focus returns to the menu button;
- navigation text remains available at narrow width without relying on hover.

Run `npm test -- src/components/shell/mobile-navigation.test.tsx`.

Expected: FAIL because mobile navigation does not exist.

- [ ] **Step 4: Implement the shell composition**

Build a mobile-first shell with:

- skip link;
- header containing product name, desktop navigation, theme toggle, and mobile sheet trigger;
- concise hero positioning;
- responsive summary-card grid;
- explicit multi-currency context;
- separate loading, empty, and error preview cards;
- static “Demo data” marker.

Keep `page.tsx` a Server Component that composes `AppShell`. Keep only the mobile sheet and theme toggle as client islands.

- [ ] **Step 5: Add narrow viewport protection**

Use container-safe widths, `min-width: 0`, wrapping text, and responsive grids. In the shell test, set `window.innerWidth = 320`, dispatch resize, render the shell, and assert that every summary card remains present and the mobile navigation trigger is available.

Do not assert pixel-perfect layout in jsdom; use semantic presence plus CSS class review for overflow prevention.

- [ ] **Step 6: Run accessibility and production gates**

Run:

```bash
npm run format
npm run lint
npm run typecheck
npm test
npm run build
```

Expected: all commands pass and the root route is statically renderable.

- [ ] **Step 7: Commit**

```bash
git add frontend/src
git commit -m "feat(frontend): build responsive finance shell"
```

### Task 5: Integrate repository gates and fresh-clone documentation

**Files:**
- Modify: `.pre-commit-config.yaml`
- Create: `.github/workflows/frontend-ci.yml`
- Modify: `README.md`
- Modify: `frontend/README.md`
- Modify: `docs/development.md`
- Modify: `docs/configuration.md`
- Modify: `frontend/.env.example`

**Interfaces:**
- Consumes: all npm scripts and application output from Tasks 1–4.
- Produces: repository-enforced frontend verification and reproducible setup instructions for issue #3.

- [ ] **Step 1: Add frontend pre-commit checks**

Add local hooks scoped to `^frontend/` that run from the repository root:

```yaml
- id: frontend-format
  name: frontend format check
  entry: npm --prefix frontend run format:check
  language: system
  pass_filenames: false
- id: frontend-lint
  name: frontend lint
  entry: npm --prefix frontend run lint
  language: system
  pass_filenames: false
- id: frontend-typecheck
  name: frontend typecheck
  entry: npm --prefix frontend run typecheck
  language: system
  pass_filenames: false
- id: frontend-test
  name: frontend tests
  entry: npm --prefix frontend test
  language: system
  pass_filenames: false
```

Do not add the production build to every local commit; CI owns that slower gate.

- [ ] **Step 2: Add frontend CI**

Create a pull-request workflow triggered by `frontend/**`, the frontend workflow, pre-commit configuration, and relevant frontend documentation. Use Node.js 24.21.0 with npm caching and run:

```bash
npm ci --prefix frontend
npm --prefix frontend run format:check
npm --prefix frontend run lint
npm --prefix frontend run typecheck
npm --prefix frontend test
npm --prefix frontend run build
```

Set least-privilege `contents: read` permissions and concurrency cancellation keyed by workflow and PR/ref.

- [ ] **Step 3: Update setup documentation**

Document:

- Node.js 24.21.0 and npm 11.20.0;
- `npm ci --prefix frontend`;
- development, format, lint, type-check, test, and build commands;
- selective `npx shadcn@latest add <component>` convention;
- semantic token ownership;
- same-origin `/api` routing and optional server-only `API_BASE_URL`;
- Storybook and charts as deferred;
- the demo shell contains fixture data, not live financial information.

Remove any instruction that implies an environment-specific public browser API URL.

- [ ] **Step 4: Run a clean-install verification**

From a disposable copy or isolated worktree at the final branch head, remove only `frontend/node_modules` in that disposable location, then run:

```bash
node --version
npm --version
npm ci --prefix frontend
npm --prefix frontend run format:check
npm --prefix frontend run lint
npm --prefix frontend run typecheck
npm --prefix frontend test
npm --prefix frontend run build
python scripts/validate_agent_configuration.py
```

Expected versions: Node.js `v24.21.0` and npm `11.20.0`. Expected result: all verification commands exit zero.

- [ ] **Step 5: Verify issue #3 acceptance criteria**

Record evidence in the future pull request:

- deterministic install from lockfile;
- successful development and production commands;
- strict TypeScript;
- responsive accessible shell;
- format, lint, type-check, tests, and build passing;
- documented toolchain and environment contract;
- no product feature or ad hoc API implementation.

- [ ] **Step 6: Commit**

```bash
git add .pre-commit-config.yaml .github/workflows/frontend-ci.yml README.md frontend docs
git commit -m "ci(frontend): enforce Sprint 0 quality gates"
```

### Task 6: Final branch verification and owner-gated PR handoff

**Files:**
- Verify: all files changed by Tasks 1–5
- Update only if evidence is inaccurate: PR description for issue #3

**Interfaces:**
- Consumes: completed branch and all verification output.
- Produces: a reviewed PR to `develop` that remains agent-owned until all gates pass.

- [ ] **Step 1: Run the complete repository-relevant suite**

Run:

```bash
pre-commit run --all-files
npm --prefix frontend run build
python scripts/validate_agent_configuration.py
```

Expected: all pass.

- [ ] **Step 2: Inspect the dependency and scope diff**

Confirm:

- no Nx, pnpm, Turborepo, Expo, React Native, Storybook, chart, form, schema, or animation package was added;
- no `NEXT_PUBLIC_API_BASE_URL` exists;
- no live API call or duplicated transport DTO exists;
- every `"use client"` boundary is justified;
- only required shadcn components are present.

- [ ] **Step 3: Open the PR**

Open from `sprint-0/frontend-foundation` to `develop`, link `Closes #3`, summarize the design-system decision, and include command-level verification evidence.

Keep the PR unassigned while checks or reviews are pending.

- [ ] **Step 4: Request independent review**

Request one frontend/accessibility review and one test/CI review. Treat correctness, security, accessibility blockers, broken acceptance criteria, and CI failures as merge blockers. Reply to and resolve relevant threads. Document and defer low-priority polish or speculative hardening that does not affect the MVP.

- [ ] **Step 5: Hand off to the owner**

Re-fetch the exact head SHA. When CI is green, issue #3 acceptance criteria are met, actionable blocker threads are resolved, and no Critical or Important finding remains, assign the PR to the repository owner with a concise SHA/CI/review handoff.

Agents must not approve, enable auto-merge, or merge the PR.
