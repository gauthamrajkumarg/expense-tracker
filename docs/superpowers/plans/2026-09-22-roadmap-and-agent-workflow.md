# Portfolio Roadmap and Agent Workflow Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Refresh the repository instructions, GitHub backlog, branch state, and delivery roadmap so development follows the approved cross-border personal-finance architecture and safe multi-agent workflow.

**Architecture:** The repository remains a monorepo containing a C# ASP.NET Core 10 API and a separately deployable Next.js TypeScript web application. Aspire models the local topology, Docker Compose is the portable fallback, OpenTelemetry is the telemetry contract, and Helm/Kubernetes is the future production deployment boundary. One primary orchestrator coordinates specialized agents in bounded waves.

**Tech Stack:** ASP.NET Core 10, Kestrel, Next.js, TypeScript, Tailwind CSS, MongoDB, Aspire, Docker Compose, OpenTelemetry, Grafana/Loki/Tempo/Prometheus, Helm, Kubernetes, GitHub Actions, Codex subagents.

**Spec:** `docs/superpowers/specs/2026-09-22-cross-border-personal-finance-design.md`

> **Reconciliation status (2026-09-23):** This document is the original execution proposal. During backlog refinement, story boundaries and estimates were consolidated while preserving the approved sprint capacities. The live GitHub issues and milestones are authoritative: Sprint 0–7 total 10/9/9/8/8/8/9/10 points; #16 is an unestimated, unmilestoned post-MVP MCP spike. The final committed mapping is recorded in issue #14 and the milestone backlog.

## Global Constraints

- Two-week sprints have 8–10 story points of solo capacity.
- Retain C# and ASP.NET Core 10 for the API; do not rewrite the backend in TypeScript.
- Use Next.js, TypeScript, and Tailwind for the web application.
- Use npm in Sprint 0; do not add Nx, pnpm, Turborepo, or Expo without a later approved decision.
- Keep the ASP.NET Core OpenAPI document authoritative and generate frontend contracts from it.
- Derive user identity from authentication and scope every user-owned query by that identity.
- Use OpenTelemetry as the vendor-neutral telemetry contract.
- Do not give agents direct production database access or initial write access to live Kubernetes.
- Parallel writers require isolated worktrees or non-overlapping file ownership.
- Agents may hand a pull request to the repository owner only when the expected head SHA is unchanged, required CI is green, acceptance criteria are met, every actionable review thread is resolved, and no Critical or Important finding remains. Only the owner approves and merges.
- Keep `main` as the stable-release branch and `develop` as the integration branch.

## Review Focus

- A story assigned to a sprint must not make that sprint exceed 10 planned points.
- Existing issues must not retain assumptions about hand-rolled passwords, generic React/Vite, single-currency-only data, or direct component HTTP calls.
- GitHub automation must not merge stale heads or bypass failed CI/review gates.
- Nested agent guidance must not contradict the root architecture or allow overlapping writers.
- Deleting the old foundation branch must target only `sprint-0/foundation` after confirming its work is present in `develop`.

---

### Task 1: Commit the approved product and operating model

**Files:**
- Verify: `docs/superpowers/specs/2026-09-22-cross-border-personal-finance-design.md`
- Create: `docs/decisions/0001-product-and-platform-direction.md`

**Interfaces:**
- Consumes: approved product design and branch audit.
- Produces: the durable decision referenced by backlog stories and agent instructions.

- [ ] **Step 1: Verify the design has no placeholders or contradictory stack choices**

Run a text scan for incomplete placeholder markers, React Native in MVP scope, TypeScript backend migration, and ELK as the default stack.

Expected: no placeholders; React Native is post-MVP; backend remains C#; OpenTelemetry plus Grafana is the default.

- [ ] **Step 2: Write the ADR**

Record:

- context: generic expense tracker was insufficient for the portfolio goal
- decision: cross-border personal finance for freelancers/remote workers
- platform: ASP.NET Core 10 API, Next.js web, MongoDB, Aspire/Compose, OpenTelemetry, Helm/Kubernetes
- alternatives: all-TypeScript backend, React Native-first, Nx-first, ELK-first, and separate repositories
- consequences: broader operational surface, stronger portfolio coverage, staged adoption to manage complexity

- [ ] **Step 3: Verify the ADR against the spec**

Confirm every selected technology and deferred choice matches the spec exactly.

- [ ] **Step 4: Commit**

Commit message: `docs: record product and platform direction`.

### Task 2: Establish durable multi-agent repository guidance

**Files:**
- Modify: `AGENTS.md`
- Create: `backend/AGENTS.md`
- Create: `frontend/AGENTS.md`
- Create: `deploy/AGENTS.md`
- Create: `.codex/config.toml`
- Create: `.codex/agents/backend-developer.toml`
- Create: `.codex/agents/frontend-developer.toml`
- Create: `.codex/agents/test-engineer.toml`
- Create: `.codex/agents/documentation-writer.toml`
- Create: `.codex/agents/backlog-maintainer.toml`
- Create: `.codex/agents/pull-request-reviewer.toml`
- Create: `.codex/agents/platform-engineer.toml`

**Interfaces:**
- Consumes: multi-agent operating model from the spec.
- Produces: automatically loaded repository rules and selectable task-scoped agent roles.

- [ ] **Step 1: Write validation checks before role files**

Create a lightweight repository validation script or test that asserts:

- every declared agent file exists
- each agent has a unique name and description
- reviewer and backlog roles are read-only by default
- concurrency is capped at three spawned threads
- root, backend, frontend, and deploy instruction files are present

Run it and verify it fails because the files do not exist.

- [ ] **Step 2: Expand root guidance**

Add concise rules for repository layout, stack decisions, API-contract ownership, TDD, verification, worktrees, non-overlapping writes, security, PR review, merge gates, and definition of done. Preserve the existing user-data and architecture review rules.

- [ ] **Step 3: Add nested guidance**

Define:

- backend: Clean Architecture dependencies, decimal/currency rules, authorization, configuration, and .NET verification commands
- frontend: feature-first Next.js organization, generated-client-only API access, accessibility, configuration, and npm verification commands
- deploy: Aspire/Compose alignment, image hardening, OpenTelemetry, Helm/Kubernetes safety, and no live destructive operations

- [ ] **Step 4: Add Codex configuration and role definitions**

Set `agents.max_concurrent_threads_per_session = 3`. Give implementation agents workspace-write scope, and reviewer/documentation research roles the minimum scope they need. Each role must return concise evidence and never perform actions outside its ownership.

- [ ] **Step 5: Run the validation check**

Expected: all role and instruction invariants pass.

- [ ] **Step 6: Commit**

Commit message: `chore: configure safe multi-agent development`.

### Task 3: Refresh Sprint 0 backlog

**Files:**
- Update GitHub issues: #3, #4, #5, #13
- Create GitHub issues: typed API contract, multi-agent workflow
- Update repository documentation links where issue titles are referenced

**Interfaces:**
- Consumes: Sprint 0 section of the spec.
- Produces: a 10-point maximum Sprint 0 backlog with current architecture.

- [ ] **Step 1: Update issue #3 to 3 points**

Title: `Setup Next.js, TypeScript, and Tailwind web shell`.

Acceptance criteria must cover App Router, strict TypeScript, Tailwind, responsive fintech shell, representative multi-currency/irregular-income demo states, WCAG baseline, configuration validation, lint, format, unit/component tests, production build, and startup documentation.

- [ ] **Step 2: Update issue #4 to 3 points**

Title: `Orchestrate MongoDB and the full local stack`.

Acceptance criteria must cover a named MongoDB volume, backend connectivity, Aspire AppHost, API/web/Mongo health and dependency ordering, portable Compose fallback, stop/restart persistence, and documented one-command startup.

- [ ] **Step 3: Update issue #5 to 1 point**

Make the remaining scope explicit: same-origin `/api` browser routing, an optional server-only `API_BASE_URL` for local proxying, fail-fast validation of server-only overrides, examples, Git ignore rules, and alignment with Aspire/Compose routing. Preserve completed backend configuration work.

- [ ] **Step 4: Create a 2-point typed API contract story**

Acceptance criteria: generate a TypeScript client from ASP.NET OpenAPI, expose it through the frontend shared API boundary, reject ad hoc endpoint calls, and fail CI when generated output is stale.

- [ ] **Step 5: Create a 1-point multi-agent workflow story**

Acceptance criteria: root/nested `AGENTS.md`, custom role definitions, concurrency cap, worktree/file-ownership rules, reviewer read-only behavior, and documented invocation examples.

- [ ] **Step 6: Update epic #13**

Replace generic React wording with Next.js and add Aspire, Compose, generated contracts, frontend quality gates, and multi-agent development configuration. Child issues must include the two new Sprint 0 stories.

- [ ] **Step 7: Verify Sprint 0 capacity**

Expected: issue #3 = 3, #4 = 3, #5 = 1, API contract = 2, agent workflow = 1; total = 10 points.

### Task 4: Refine Sprints 1–3

**Files:**
- Update GitHub issues: #6, #7, #8, #14
- Create GitHub issues and epics for identity boundaries, financial accounts, transaction queries, and multi-currency behavior

**Interfaces:**
- Consumes: Sprints 1–3 from the spec.
- Produces: fully refined stories with measurable acceptance criteria and 8–10 points per sprint.

- [ ] **Step 1: Refine Sprint 1 to 9 points**

- Update #6 to OIDC sign-in/session integration, protected web/API routes, and logout: 5 points.
- Create user-profile bootstrap and strict cross-user isolation story: 3 points.
- Create identity threat model and security test story: 1 point.
- Remove requirements to implement password hashing or token issuance inside the application.

- [ ] **Step 2: Refine Sprint 2 to 9 points**

- Create financial accounts story: 2 points.
- Keep #7 category management at 3 points with user isolation.
- Split #8 into transaction create/update/delete with income and expense support: 3 points.
- Create transaction list/filter/pagination story: 1 point.
- Update #8 so it no longer contains the split query scope.

- [ ] **Step 3: Refine Sprint 3 to 8 points**

Create:

- home currency and decimal-safe Money value objects: 3 points
- exchange-rate provider abstraction, historical lookup, caching, and failure behavior: 3 points
- original/normalized amounts, conversion provenance, precision, and boundary tests: 2 points

- [ ] **Step 4: Update epic #14**

Reframe it as the cross-border personal-finance MVP, link the refined identity, ledger, currency, import, organization, reporting, and release epics, and retain #16 as post-MVP.

- [ ] **Step 5: Verify acceptance criteria**

Every user-owned story must explicitly require authenticated-user scoping and automated cross-user tests.

### Task 5: Create outcome-level Sprints 4–7 and post-MVP backlog

**Files:**
- Update GitHub issues: #9, #10, #11, #12, #16
- Create GitHub epics and stories for imports, organization, reporting, and release

**Interfaces:**
- Consumes: roadmap outcomes from the spec.
- Produces: visible future backlog without premature implementation tasks.

- [ ] **Step 1: Create Sprint 4 import stories totaling 8 points**

- upload validation and reusable CSV mapping profiles: 3
- background parsing, preview, and correction: 3
- duplicate detection, idempotency, and audit summary: 2

- [ ] **Step 2: Create Sprint 5 organization stories totaling 8 points**

- explainable categorization rules with ordering and preview: 3
- recurring-spend and subscription detection: 3
- tax-deductible/reimbursable tags and correction history: 2

- [ ] **Step 3: Refine Sprint 6 to 9 points**

- update #9 for monthly income/expense cash-flow summaries and multi-currency breakdowns: 3
- update #11 for irregular-income-aware budgets: 3
- update #10 for accessible dashboard, recurring costs, and runway assumptions: 3

- [ ] **Step 4: Refine Sprint 7 to 10 points**

- keep #12 privacy-safe CSV export: 2
- create OpenTelemetry Collector and Grafana observability story: 2
- create hardened GHCR images, SBOM, scanning, signing, and provenance story: 2
- create Helm/Gateway/probes/scaling/rollback story: 2
- create backup/restore, privacy deletion, accessibility/performance audit, and portfolio release story: 2

- [ ] **Step 5: Create post-MVP spikes when an explicit trigger is approved**

#16 remains the sole recorded post-MVP MCP spike and is intentionally excluded from MVP capacity. PWA/offline, Expo/native, assisted categorization, and financial-institution aggregation remain candidate ideas rather than committed issues; create each only after its trigger, guardrails, deliverables, and exit criteria are approved.

### Task 6: Normalize GitHub planning metadata

**Files:**
- GitHub labels
- GitHub milestones
- Issue assignments to milestones

**Interfaces:**
- Consumes: refreshed stories.
- Produces: a navigable GitHub backlog.

- [ ] **Step 1: Create or normalize labels**

Required labels:

- `type:epic`, `type:story`, `type:spike`, `type:task`, `type:bug`
- `area:backend`, `area:frontend`, `area:platform`, `area:security`, `area:docs`
- `priority:critical`, `priority:high`, `priority:normal`
- `status:ready`, `status:needs-refinement`, `status:blocked`
- `points:1`, `points:2`, `points:3`, `points:5`, `points:8`

Do not create duplicate semantic labels with different spelling.

- [ ] **Step 2: Create milestones**

Create `Sprint 0` through `Sprint 7`, each representing a two-week iteration, plus `Post-MVP`. Use sequential dates only after the Sprint 0 start date is known; otherwise omit due dates rather than inventing them.

- [ ] **Step 3: Assign issues**

Every story must have exactly one sprint or Post-MVP milestone, one type label, one area label, one status label, and one points label. Epics use the release/multi-sprint milestone only if GitHub supports the desired view; otherwise leave them unmilestoned.

- [ ] **Step 4: Capacity audit**

Report totals for every sprint and correct any sprint above 10 points before proceeding.

### Task 7: Reconcile branches and publish the planning PR

**Files:**
- Branches: `main`, `develop`, `planning/cross-border-roadmap`, `sprint-0/foundation`
- Pull request targeting `develop`

**Interfaces:**
- Consumes: committed spec, ADR, agent configuration, and updated backlog.
- Produces: reviewed planning changes on `develop` and clean branches.

- [ ] **Step 1: Recheck branch relationships**

Expected:

- `main` remains behind `develop` until a stable release is intentionally promoted.
- planning branch is ahead of and not behind `develop`.
- `sprint-0/foundation` contains no unique desired work beyond the squash-merged foundation.

- [ ] **Step 2: Run repository validation**

Verify documentation links, agent-role validation, backend CI configuration, and any metadata consistency script added by this plan.

- [ ] **Step 3: Open a PR to `develop`**

The PR must summarize product repositioning, architecture decisions, agent workflow, backlog changes, branch audit, and verification evidence.

- [ ] **Step 4: Request parallel reviews**

Use one read-only reviewer for architecture/security and one for backlog/acceptance-criteria consistency. Wait for both and resolve all Critical and Important findings.

- [ ] **Step 5: Verify gates and hand off to the owner**

Fetch the latest head SHA and verify all required checks, acceptance criteria, reviews, and actionable comment threads. Keep the PR unassigned while any gate remains pending. When every gate passes, assign it to the repository owner and post a concise handoff with the final SHA and evidence. Agents must not approve, enable auto-merge, or merge the PR.

- [ ] **Step 6: Clean merged branches only after owner merge**

After the owner confirms the merge, verify it reached `develop`. Delete `planning/cross-border-roadmap` and `sprint-0/foundation` only when the owner explicitly authorizes cleanup; otherwise report them as cleanup candidates. Do not delete or retarget `main` or `develop`.

- [ ] **Step 7: Final audit**

Confirm:

- no open planning PR remains
- `develop` contains the approved specification and agent workflow
- `main` remains the stable branch
- Sprint 0 totals 10 points or less
- Sprints 1–7 each total 8–10 points
- post-MVP spikes are clearly separated
