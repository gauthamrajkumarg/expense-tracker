# Routed Workspace Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Split the authenticated ledger into protected, separately addressable pages with shared navigation and accessible breadcrumbs.

**Architecture:** A typed route registry drives menu, breadcrumb, active-state, and permission behavior. A shared workspace layout owns session and bootstrap state while thin Next.js route pages render one feature at a time.

**Tech Stack:** Next.js 16 App Router, React 19, strict TypeScript, Tailwind CSS, Vitest/Testing Library, Playwright

**Spec:** `docs/superpowers/specs/2026-11-03-routed-workspace-design.md`

## Global Constraints

- The public `/` route remains the signed-out product landing page.
- Every workspace route requires the `authenticated` permission; full role-based access is deferred.
- Workspace paths and labels must come from one typed registry.
- Authentication return targets must be same-origin local paths.
- Desktop and mobile navigation must contain equivalent destinations and active state.
- Breadcrumbs must use semantic navigation markup and `aria-current="page"`.
- Do not add dependencies or change backend/OpenAPI contracts.

## Review Focus

- Direct anonymous visits to every workspace URL must initiate sign-in with only a safe local return target; covered in Task 2 route-guard tests.
- A failed session check must remain retryable and must not redirect as if signed out; covered in Task 2 layout tests.
- Deep links and browser history must select only the requested page and update navigation/breadcrumb state; covered in Tasks 1 and 4.
- Incomplete profiles reached through a workspace URL must finish onboarding before dashboard access; covered in Task 2 onboarding-transition tests.
- Mobile and desktop navigation must not diverge as routes change; covered in Task 1 registry-driven shell tests.

---

### Task 1: Route registry, menu, and breadcrumbs

**Files:**
- Create: `frontend/src/components/shell/workspace-routes.ts`
- Create: `frontend/src/components/shell/breadcrumbs.tsx`
- Create: `frontend/src/components/shell/breadcrumbs.test.tsx`
- Modify: `frontend/src/components/shell/product-shell.tsx`
- Modify: `frontend/src/components/shell/product-shell.test.tsx`

**Interfaces:**
- Produces: `WorkspacePermission = "authenticated"`, `WorkspaceRoute`, `workspaceRoutes`, `findWorkspaceRoute(pathname: string)`, and `Breadcrumbs({ pathname }: { pathname: string })`.
- Produces: `ProductShell` navigation derived from `workspaceRoutes` with active links determined by `usePathname()`.

- [ ] **Step 1: Write failing registry, navigation, and breadcrumb tests**

Assert the eight exact paths and labels from the spec, equivalent desktop/mobile links, `aria-current="page"` on active menu links, breadcrumb ordered-list semantics, linked `Home`, and an unlinked current page.

- [ ] **Step 2: Run the focused tests and verify failure**

Run: `npm --prefix frontend test -- src/components/shell/product-shell.test.tsx src/components/shell/breadcrumbs.test.tsx`

Expected: FAIL because the registry and breadcrumbs do not exist and navigation still uses fragments.

- [ ] **Step 3: Implement the typed registry and registry-driven shell**

Use `WorkspaceRoute` fields `path`, `label`, `breadcrumbs`, `permission`, and `Icon`; use `Link` for navigation and `usePathname()` only in the navigation client boundary.

- [ ] **Step 4: Implement `Breadcrumbs` from the matched registry entry**

Render `nav[aria-label="Breadcrumb"]`, an ordered list, `/dashboard` for Home, and `aria-current="page"` on the final text item.

- [ ] **Step 5: Run focused tests and commit**

Run: `npm --prefix frontend test -- src/components/shell/product-shell.test.tsx src/components/shell/breadcrumbs.test.tsx`

Expected: PASS.

Commit: `feat(frontend): add workspace navigation and breadcrumbs`

### Task 2: Authenticated shared workspace and onboarding gate

**Files:**
- Create: `frontend/src/features/workspace/workspace-context.tsx`
- Create: `frontend/src/features/workspace/workspace-layout.tsx`
- Create: `frontend/src/features/workspace/workspace-layout.test.tsx`
- Modify: `frontend/src/features/onboarding/onboarding-flow.tsx`
- Modify: `frontend/src/features/onboarding/ledger-entry.tsx`
- Create: `frontend/src/app/(workspace)/layout.tsx`
- Modify: `frontend/src/app/page.tsx`
- Modify: `frontend/src/app/page.test.tsx`

**Interfaces:**
- Consumes: `WorkspacePermission` and `findWorkspaceRoute` from Task 1.
- Produces: `WorkspaceState` containing `profile`, `accounts`, `categories`, `revision`, `incrementRevision`, `setProfile`, `setAccounts`, and `refreshCategories`.
- Produces: `useWorkspace(): WorkspaceState` and `WorkspaceLayout({ children }: { children: ReactNode })`.

- [ ] **Step 1: Write failing auth, failure, bootstrap, and onboarding-transition tests**

Assert authenticated children render inside the shell, anonymous access navigates to `/auth/login?returnTo=%2Ftransactions`, session failure exposes retry without redirect, bootstrap `401` offers sign-in, incomplete setup stays gated, and successful setup navigates to `/dashboard`.

- [ ] **Step 2: Run focused tests and verify failure**

Run: `npm --prefix frontend test -- src/features/workspace/workspace-layout.test.tsx src/app/page.test.tsx src/features/onboarding/onboarding-flow.test.tsx`

Expected: FAIL because no shared route guard/provider exists.

- [ ] **Step 3: Extract bootstrap ownership into `WorkspaceProvider`**

Load profile, active/archived accounts, and categories once; expose typed state and retry behavior; preserve existing conflict and mutation behavior from `OnboardingFlow`.

- [ ] **Step 4: Implement the authenticated layout and safe return redirect**

Use the current pathname only when `findWorkspaceRoute()` recognizes it. Render retry feedback on session-check failure and redirect only on a confirmed signed-out state.

- [ ] **Step 5: Convert onboarding to a gate and keep `/` public**

The landing page keeps account access and product copy. An authenticated ready user goes to `/dashboard`; an incomplete user sees setup and enters `/dashboard` after completion.

- [ ] **Step 6: Run focused tests and commit**

Run: `npm --prefix frontend test -- src/features/workspace/workspace-layout.test.tsx src/app/page.test.tsx src/features/onboarding/onboarding-flow.test.tsx`

Expected: PASS with existing onboarding conflict tests unchanged.

Commit: `feat(frontend): protect shared workspace routes`

### Task 3: Split feature content into route pages

**Files:**
- Create: `frontend/src/features/workspace/workspace-pages.tsx`
- Create: `frontend/src/features/workspace/workspace-pages.test.tsx`
- Create: `frontend/src/app/(workspace)/dashboard/page.tsx`
- Create: `frontend/src/app/(workspace)/transactions/page.tsx`
- Create: `frontend/src/app/(workspace)/imports/page.tsx`
- Create: `frontend/src/app/(workspace)/accounts/page.tsx`
- Create: `frontend/src/app/(workspace)/categories/page.tsx`
- Create: `frontend/src/app/(workspace)/rules/page.tsx`
- Create: `frontend/src/app/(workspace)/exports/page.tsx`
- Create: `frontend/src/app/(workspace)/settings/profile/page.tsx`
- Modify: `frontend/src/features/onboarding/onboarding-flow.tsx`

**Interfaces:**
- Consumes: `useWorkspace()` from Task 2.
- Produces: `DashboardPage`, `TransactionsPage`, `ImportsPage`, `AccountsPage`, `CategoriesPage`, `RulesPage`, `ExportsPage`, and `ProfilePage` client components.

- [ ] **Step 1: Write failing isolated-page composition tests**

For each component, assert one exact level-one heading and its expected feature content, and assert unrelated feature headings are absent.

- [ ] **Step 2: Run the focused tests and verify failure**

Run: `npm --prefix frontend test -- src/features/workspace/workspace-pages.test.tsx`

Expected: FAIL because the route page components do not exist.

- [ ] **Step 3: Extract each ready-state section from `OnboardingFlow`**

Wire existing feature components to `WorkspaceState`; retain mutation callbacks, revision updates, account/category refresh, original currency copy, and existing accessibility labels.

- [ ] **Step 4: Add the eight thin App Router page files**

Each page exports exactly one corresponding workspace component; the shared route-group layout supplies shell, authentication, bootstrap state, and breadcrumb.

- [ ] **Step 5: Run feature and page tests and commit**

Run: `npm --prefix frontend test -- src/features/workspace/workspace-pages.test.tsx src/features/transactions src/features/imports src/features/accounts src/features/categories src/features/organization src/features/insights src/features/exports`

Expected: PASS.

Commit: `feat(frontend): split ledger into routed pages`

### Task 4: Deep-link and full frontend verification

**Files:**
- Modify: `frontend/e2e/ledger.spec.ts`
- Modify: `frontend/e2e/imports.spec.ts`
- Modify: `docs/configuration.md`

**Interfaces:**
- Consumes: all route paths and UI behavior from Tasks 1-3.
- Produces: executable browser evidence and user-facing route documentation.

- [ ] **Step 1: Write failing Playwright routing scenarios**

Cover direct `/transactions` access, menu navigation to `/accounts`, active navigation and breadcrumb updates, browser back/forward, direct `/imports`, and anonymous `/rules` redirect with safe `returnTo`.

- [ ] **Step 2: Run routing scenarios and verify failure before final fixes**

Run: `npm --prefix frontend run test:e2e -- --grep "workspace routing"`

Expected: FAIL until all route behavior and fixtures use the new URLs.

- [ ] **Step 3: Update browser fixtures and durable configuration documentation**

Document the route list, authenticated MVP permission model, onboarding redirect, and the deferred full-RBAC boundary.

- [ ] **Step 4: Run the complete frontend quality gate**

Run: `npm --prefix frontend run format:check`

Run: `npm --prefix frontend run lint`

Run: `npm --prefix frontend run typecheck`

Run: `npm --prefix frontend test`

Run: `npm --prefix frontend run api:check`

Run: `npm --prefix frontend run build`

Run: `npm --prefix frontend run test:e2e`

Expected: all commands exit 0.

- [ ] **Step 5: Commit verified routing documentation and tests**

Commit: `test(frontend): verify routed workspace navigation`
