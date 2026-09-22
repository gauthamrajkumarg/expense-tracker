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
- Use Aspire to model and run the .NET API, Next.js application, MongoDB, and development telemetry from one application model.

### API contracts

The ASP.NET Core OpenAPI document is the source of truth for HTTP contracts. Generate a typed TypeScript client and fail CI when committed generated output is stale or a breaking contract is introduced without an intentional update.

Frontend features access the backend only through the shared API client. UI components must not issue ad hoc endpoint requests.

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

Adopt OpenTelemetry-compatible traces, metrics, and structured logs. Aspire provides local orchestration and the development dashboard. Correlate frontend/API requests without recording private financial content.

Monitor:

- API latency and error rate
- import duration and failure category
- exchange-rate dependency health
- background job backlog
- authentication and authorization failures
- client-side errors and failed API operations

## Roadmap

### Sprint 0 — Full-stack foundation

**Goal:** A fresh clone runs a polished Next.js shell, ASP.NET Core API, MongoDB, and development telemetry with documented configuration.

Planned scope:

- update issue #3 to Next.js, TypeScript, Tailwind, responsive shell, accessibility baseline, linting, testing, and production build
- update issue #4 to include containerized MongoDB connectivity and Aspire orchestration
- update issue #5 for backend and Next.js configuration validation
- add typed OpenAPI client generation and stale-contract verification
- add frontend CI and pre-commit gates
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

- OpenTelemetry dashboards and alerts
- dependency and container security scanning
- deployment pipeline and environment promotion
- backup and restore verification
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
