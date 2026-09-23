# Cross-Border Personal Finance Product Design

**Date:** 2026-09-22  
**Status:** Proposed for backlog implementation  
**Cadence:** Two-week sprints with 8–10 story points of solo capacity

## Product vision

Build a privacy-first personal finance intelligence platform for freelancers and remote workers who earn or spend across currencies. The product helps users consolidate transactions, understand normalized cash flow, manage irregular income, identify recurring costs, and estimate financial runway without becoming full accounting software or a banking platform.

The application should be credible as a real product and as a portfolio demonstration of modern full-stack engineering, security, testing, observability, integration design, accessibility, and delivery discipline.

## Personas

### Primary persona

A freelancer or remote worker who receives irregular income, pays expenses in multiple currencies, and needs a reliable view of spending, available funds, obligations, and runway.

### Secondary personas

- Expats managing daily finances away from their home currency
- International students receiving and spending money across countries
- Contractors tracking tax-deductible and reimbursable expenses
- Cross-border households that need one normalized financial view

## Product positioning

The product is a friendly, mobile-first personal finance companion with fintech-grade engineering. It is not a bank, lender, insurer, payment processor, autonomous financial adviser, or full double-entry accounting system.

The initial product differentiators are:

- multi-currency transactions with historical conversion context
- irregular-income-aware cash-flow reporting and budgets
- reusable bank-statement import profiles
- duplicate-resistant and idempotent imports
- explainable categorization rules
- recurring-spend detection
- tax-deductible and reimbursable classifications
- financial runway estimates
- privacy-first export and self-hosting options

## Experience principles

- Design for phone-sized screens first and enhance for larger screens.
- Use a friendly visual language with the restraint and clarity expected of a financial product.
- Make totals, currencies, conversion dates, and uncertainty explicit.
- Provide intentional loading, empty, success, validation, and failure states.
- Meet WCAG 2.2 AA expectations for core workflows.
- Never use color as the only carrier of financial meaning.
- Keep automated insights explainable and reversible.

## System architecture

The repository remains a language-agnostic monorepo with separately deployable applications.

```text
Browser
  │
  │ HTTPS / JSON using a generated OpenAPI client
  ▼
Next.js web application — TypeScript
  │
  ▼
ASP.NET Core 10 API — C#
  │
  ├── Application and Domain layers
  ├── MongoDB
  ├── background processing
  └── third-party exchange-rate and identity integrations
```

### Backend

Retain the existing ASP.NET Core 10 Clean Architecture projects:

- API: HTTP boundary, authentication, authorization, middleware, OpenAPI, and composition
- Application: use cases, interfaces, validation, and DTOs
- Domain: financial entities, value objects, invariants, and calculations
- Infrastructure: MongoDB, identity adapters, exchange-rate clients, telemetry, and external integrations

All user-owned operations must derive the user identity from the authenticated principal and scope storage queries by that identity.

### Web frontend

Replace the generic React placeholder with a Next.js application using TypeScript and Tailwind CSS. Next.js is the presentation application; authoritative business logic remains in the .NET API.

Use feature-first source organization:

```text
frontend/
├── apps/
│   └── web/
│       └── src/
│           ├── app/
│           ├── features/
│           ├── shared/
│           └── test/
└── packages/
    ├── api-client/
    ├── domain/
    ├── validation/
    └── design-tokens/
```

Create packages only when code has a real second consumer. Sprint 0 may establish the intended directories without publishing speculative libraries.

### Native strategy

Do not build React Native during the initial MVP. Deliver a responsive web application first, then add PWA capabilities. Evaluate an Expo application after native requirements—camera capture, offline synchronization, push notifications, or biometrics—are validated.

When native work begins, share API contracts, validation schemas, domain types, and design tokens. Do not force web and native presentation components into a common abstraction.

### Repository tooling

- Use npm during the initial web implementation.
- Do not introduce Nx, pnpm, or Turborepo during Sprint 0.
- Evaluate pnpm workspaces and Turborepo when a second TypeScript application or at least three independently built shared TypeScript packages exist.
- Evaluate Nx only if project-graph enforcement, generators, or affected-only execution provides a measured benefit beyond the lighter workspace.
- Nx Console is an optional editor interface only after Nx adoption; it is not a runtime orchestrator.
- Use Aspire to model and run the .NET API, Next.js application, MongoDB, and development telemetry from one application model.
- Provide Docker Compose as the portable local-development and CI fallback. Keep Aspire's application model authoritative and verify generated or maintained Compose artifacts against it.

### Application servers and edge routing

- Run the ASP.NET Core API on Kestrel inside its container.
- Run the Next.js application using its standalone Node.js output inside a separate container.
- Do not place Nginx or another proxy inside either application container.
- Terminate public TLS and route traffic at the deployment edge.
- Prefer Envoy Gateway for the Kubernetes Gateway API; document Traefik as the simpler compatible alternative.
- Route web traffic to the Next.js Service and `/api` traffic to the Kestrel-backed API Service.
- Configure forwarded headers, request limits, timeouts, and trusted proxy networks explicitly.

### Local orchestration

The ordinary developer workflow uses one Aspire command to run the API, web application, MongoDB, and local telemetry dashboard. A Docker Compose workflow must provide the same core API, web, and MongoDB topology without requiring Aspire.

Full self-hosted observability is an optional Compose profile. It must not be required for the normal edit-build-test loop.

### API contracts

The ASP.NET Core OpenAPI document is the source of truth for HTTP contracts. Generate a typed TypeScript client and fail CI when committed generated output is stale or a breaking contract is introduced without an intentional update.

Frontend features access the backend only through the shared API client. UI components must not issue ad hoc endpoint requests. Browser requests use the same-origin relative `/api` path; the local orchestrator or deployment Gateway routes `/api` to the ASP.NET Core service. Do not bake environment-specific API origins into `NEXT_PUBLIC_` variables. If a Next.js server-side proxy needs a local upstream override, read the server-only `API_BASE_URL` at runtime.

## Security and privacy

- Use standards-based OIDC/OAuth authentication through an established identity provider; do not implement password storage or token issuance from scratch.
- Enforce user isolation in repositories and integration tests.
- Do not log credentials, tokens, connection strings, raw imported statements, or personal financial details.
- Encrypt transport and use deployment secret stores.
- Validate file type, size, structure, and content before import processing.
- Keep import processing idempotent and auditable.
- Make destructive actions explicit and recoverable where practical.
- Provide complete user data export and deletion workflows before production release.

## Data and integration principles

- Store monetary values using decimal-safe representations and explicit ISO 4217 currency codes.
- Preserve the original transaction amount and currency alongside normalized values.
- Record the exchange-rate source, rate, and effective time used for conversions.
- Treat imported external identifiers as untrusted and source-scoped.
- Separate deterministic categorization rules from optional probabilistic assistance.
- Place third-party integrations behind Application-layer interfaces.
- Apply timeouts, retries with backoff, circuit breaking where justified, and observable failure handling.

## Quality strategy

### Backend

- Domain and Application unit tests
- API integration tests
- authorization and cross-user isolation tests
- configuration and publishing checks
- import idempotency and duplicate-detection tests
- currency precision and date-boundary tests

### Frontend

- unit tests for configuration, formatting, validation, and state reducers
- component tests for user-visible behavior and accessibility
- integration tests for feature workflows with controlled API boundaries
- end-to-end tests for authentication, import, transaction review, and dashboard flows
- responsive and keyboard navigation checks

### Delivery

Pre-commit and CI must run relevant formatting, linting, type checking, tests, builds, generated-contract verification, and security checks. The system must be runnable from a fresh clone without undocumented steps.

## Observability

OpenTelemetry is the permanent vendor-neutral instrumentation contract for traces, metrics, and structured logs. Application code exports OTLP to an OpenTelemetry Collector rather than coupling directly to a storage vendor.

Use:

- Aspire dashboard for the normal local development loop
- an optional Docker Compose observability profile with OpenTelemetry Collector, Prometheus, Loki, Tempo, and Grafana
- the same OTLP boundary in Kubernetes
- Elastic/ELK only as an alternative collector destination when advanced full-text search or an existing Elastic operating model justifies it

Correlate frontend, API, and background-job activity without recording private financial content. Define retention and redaction policies before production ingestion.

Monitor:

- API latency, traffic, saturation, and error rate
- import duration and failure category
- exchange-rate dependency health
- background job backlog
- authentication and authorization failures
- client-side errors and failed API operations
- pod restarts, readiness failures, resource pressure, and deployment regressions

## Container images

Build and release separate `expense-tracker-api` and `expense-tracker-web` images. Each image must use a multi-stage build, a minimal runtime base, a non-root user, graceful termination, health checks, and read-only-root-filesystem compatibility. No secret or local configuration file may be included.

Publish images to GitHub Container Registry using semantic release tags and immutable commit-SHA tags. Generate an SBOM, scan dependencies and images, sign the images, attach build provenance, and deploy by digest. Build once and promote the same digest between environments.

## Kubernetes deployment and maintenance

Maintain a distribution-neutral Helm chart for the API and web applications. Aspire may generate deployment artifacts for comparison or bootstrapping, but reviewed Helm sources remain the reproducible Kubernetes deployment contract.

The deployment must include:

- separate API and web Deployments and ClusterIP Services
- Gateway API or Ingress routing with TLS termination
- ConfigMaps for non-secret settings and External Secrets-compatible references for secrets
- startup, readiness, and liveness probes
- CPU and memory requests and limits
- horizontal autoscaling policies
- rolling-update settings and graceful termination
- PodDisruptionBudgets for replicated workloads
- restricted security contexts and NetworkPolicies
- topology spread for replicated pods
- smoke-test, maintenance, and migration Jobs where required
- revision history and rollback to a previously verified image digest

Use a named-volume MongoDB container for local development. A Kubernetes demonstration may use the MongoDB Community Operator or a clearly labeled non-production single-node deployment. A real production deployment must use a managed service or properly operated replica set with tested backup, restore, upgrade, and disaster-recovery procedures.

The release pipeline must test both applications, verify generated OpenAPI clients, build images once, generate SBOMs, scan and sign images, validate the Helm chart, deploy to a temporary namespace, run smoke tests, and promote verified digests. Maintenance includes automated dependency updates, base-image rebuilds, backup-restore drills, certificate monitoring, observability alerts, and documented upgrade and rollback runbooks.

## Roadmap

### Sprint 0 — Full-stack foundation

**Goal:** A fresh clone runs a polished Next.js shell, ASP.NET Core API, MongoDB, and development telemetry with documented configuration.

Planned scope:

- update issue #3 to Next.js, TypeScript, Tailwind, responsive shell, accessibility baseline, linting, testing, and production build
- update issue #4 to include containerized MongoDB connectivity, Aspire orchestration, and a portable Docker Compose workflow
- update issue #5 for backend and Next.js configuration validation
- add typed OpenAPI client generation and stale-contract verification
- add frontend CI and pre-commit gates
- establish separate development container images for the Kestrel API and Next.js standalone server
- document the future OpenTelemetry Collector and Kubernetes deployment boundaries
- update architecture, configuration, and development documentation
- run a fresh-clone full-stack smoke test

### Sprint 1 — Identity and user boundaries

**Goal:** A user can authenticate through an OIDC provider and all private data access is demonstrably user-scoped.

Planned scope:

- identity-provider integration
- session/token handling
- user profile bootstrap
- protected API and web routes
- authorization policies
- cross-user isolation tests
- security threat model

### Sprint 2 — Financial ledger core

**Goal:** An authenticated user can manage accounts, categories, income, and expense transactions.

Planned scope:

- financial account model
- categories and default categories
- income and expense transactions
- merchant and note fields
- filtering and pagination
- transaction CRUD UI
- audit-safe validation and errors

### Sprint 3 — Multi-currency foundation

**Goal:** Users can record and understand money across currencies without losing original-value context.

Planned scope:

- money and currency value objects
- user home currency
- exchange-rate provider abstraction
- historical rate retrieval and caching
- original and normalized transaction values
- conversion provenance
- precision, unavailable-rate, and date-boundary tests

### Sprint 4 — Statement import

**Goal:** Users can import supported CSV statements safely and repeatedly.

Planned scope:

- upload validation and safe storage lifecycle
- reusable column-mapping profiles
- parsing preview and correction
- background import execution
- duplicate detection and idempotency
- partial-failure reporting
- import audit summary

### Sprint 5 — Financial organization

**Goal:** Users spend less time organizing transactions and can identify obligations.

Planned scope:

- explainable categorization rules
- rule preview and ordering
- recurring transaction detection
- subscription overview
- tax-deductible and reimbursable tags
- manual override and correction history

### Sprint 6 — Cash flow and runway

**Goal:** Users with irregular income can understand current position and near-term sustainability.

Planned scope:

- monthly income and expense summaries
- irregular-income-aware budgets
- category and currency breakdowns
- runway calculation with stated assumptions
- trend and recurring-cost visualization
- accessible responsive dashboard

### Sprint 7 — Production readiness and portfolio release

**Goal:** The product is secure, observable, deployable, documented, and compelling to evaluate.

Planned scope:

- OpenTelemetry Collector with Grafana, Loki, Tempo, and Prometheus dashboards and alerts
- hardened API and web images published to GHCR with SBOMs, scanning, signing, and provenance
- distribution-neutral Helm chart with Gateway API routing, probes, resource policies, disruption protection, and rollback
- deployment pipeline and digest promotion through a temporary smoke-test namespace
- MongoDB backup and restore verification
- privacy export and deletion
- performance and accessibility audits
- seeded demonstration environment
- architecture diagrams, ADRs, screenshots, and portfolio case study

### Post-MVP spikes

- PWA offline and installability improvements
- Expo/native feasibility based on validated device requirements
- read-only MCP interface over stable Application-layer queries
- optional assisted categorization with evaluation, explanation, and privacy controls
- direct financial institution aggregation subject to provider, jurisdiction, and compliance review

## Backlog management

Use three levels:

1. Product vision and roadmap
2. Epics with measurable outcomes
3. User stories with acceptance criteria and estimates

Create implementation tasks only during sprint planning. Fully refine Sprints 0–3 now. Keep Sprints 4–7 at outcome-level detail until preceding work validates assumptions.

Each sprint lasts two weeks with a target solo capacity of 8–10 story points. Capacity is a planning constraint, not a target to inflate. Carry incomplete stories forward explicitly rather than silently changing estimates.

## Multi-agent development operating model

Use one primary orchestrator as the accountable owner of scope, integration, verification, and final reporting. Specialized agents are task-scoped workers rather than autonomous long-lived teammates sharing one branch.

Configure these roles:

- backend developer for C#, ASP.NET Core, Domain/Application behavior, MongoDB, and OpenAPI
- frontend developer for Next.js, TypeScript, Tailwind, accessibility, and generated-client consumption
- test engineer for cross-feature integration, authorization, contract, end-to-end, and test-gap work; developers still own test-first coverage for their changes
- documentation writer for stable setup, architecture, ADR, API, operations, and portfolio documentation
- backlog maintainer for approved issue, label, milestone, and PR metadata changes
- pull-request reviewer for read-only correctness, security, architecture, and missing-test findings
- platform engineer for Aspire, Compose, images, Helm, Kubernetes policy, telemetry, and maintenance artifacts

Run agents in waves with no more than three subagents alongside the primary orchestrator:

1. implementation wave: backend developer, frontend developer, and test engineer on independent scopes
2. integration wave: documentation writer and platform engineer after interfaces stabilize
3. control and review wave: backlog maintainer and read-only reviewer after integration

Parallel writers must use isolated worktrees or non-overlapping file ownership. Only the primary orchestrator integrates shared contracts. Review agents remain read-only. Agents keep ownership of PR preparation until the expected head SHA is unchanged, required CI is green, acceptance criteria are satisfied, and every actionable review thread is resolved with no Critical or Important finding remaining. Only then may the PR be assigned to the repository owner, who alone decides whether to approve and merge.

Store durable repository-wide rules in root `AGENTS.md`, specialized rules in `backend/AGENTS.md`, `frontend/AGENTS.md`, and `deploy/AGENTS.md`, and role-specific Codex definitions in `.codex/agents/*.toml`. Keep permissions least-privileged. Live Kubernetes access begins read-only and is not required in Sprint 0.

The GitHub integration is sufficient for current backlog, PR, review, and CI work. Add further MCP integrations only when live external context exists: Kubernetes and Grafana/Prometheus read-only access after environments exist. Do not add direct production database access or duplicate GitHub planning systems.

## Success criteria

The MVP is ready when a new user can authenticate, import or enter multi-currency financial activity, review categorization, and understand cash flow, recurring obligations, budgets, and runway through a secure and accessible interface.

The portfolio release must also demonstrate:

- reproducible local setup
- meaningful automated tests
- secure user isolation
- generated API contracts
- resilient external integrations
- observable runtime behavior
- automated deployment and security checks
- documented architectural decisions and trade-offs
