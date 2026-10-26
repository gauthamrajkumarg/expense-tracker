# Personal MVP Completion Design

**Status:** Proposed  
**Date:** 2026-10-26  
**Audience:** One owner using a private, Windows-first installation

## Goal

Finish the smallest useful personal-finance MVP after Sprint 4. The owner can sign in, enter or import multi-currency activity, organize it with transparent rules, and understand monthly cash flow, recurring obligations, budgets, and financial runway. The release must also provide a safe export and a repeatable local start and recovery path.

This is a personal release, not a public SaaS launch. Public hosting, collaboration, AI categorization, bank connections, Kubernetes, image signing, and enterprise observability are deferred.

## Chosen approach

Complete the remaining user journey as one tightly scoped MVP sprint instead of implementing the original Sprints 5–7 in full. Reuse the existing ledger, currency normalization, authentication, and statement-import boundaries. Add only the organization and insight capabilities needed for the owner to make a monthly financial decision, followed by lightweight personal-release safeguards.

Alternatives considered:

- A dashboard-first release would look complete quickly, but uncategorized and recurring activity would make its conclusions unreliable.
- An automation-first release would reduce maintenance work, but would postpone the core reason to use the product: understanding cash flow and runway.
- The chosen thin vertical slice establishes trustworthy inputs, then produces actionable insight, then makes the data portable and recoverable.

## MVP scope

### 1. Explainable organization

- Create ordered personal categorization rules based on normalized merchant text, transaction description, direction, account, and bounded amount conditions.
- Preview how a rule changes matching transactions before saving it.
- Apply rules deterministically; manual category changes take precedence and remain visible in correction history.
- For v1, match case-normalized merchant or description text plus transaction direction. Account and amount predicates are deferred.
- A rule may change only transactions whose category was assigned by that same rule system. Imported or manually selected categories are protected. This avoids requiring a new general audit-history subsystem.
- Recurring-expense detection and tax/reimbursement markers are stretch work and do not gate the personal MVP.

### 2. Monthly insight

- Provide a month selector and one responsive summary containing normalized income, expenses, net cash flow, category breakdown, and currency breakdown.
- Show confirmed and likely recurring monthly costs separately.
- Allow exactly one monthly spending budget in the home currency. Category budgets are deferred.
- Calculate runway as the sum of active cash and bank account balances, including negative balances and excluding archived accounts, divided by a clearly labelled monthly expense assumption. The owner can choose a trailing average of up to the latest three complete months or enter a manual monthly assumption. When fewer than three complete months exist, use the available complete months and label the sample size; with none, require a manual assumption.
- Display the calculation inputs, home currency, missing-rate warnings, and excluded data so the result is explainable rather than presented as advice.

### 3. Personal release safeguards

- Export the owner's accounts, categories, transactions, normalization provenance, import summaries, rules, recurring decisions, and budgets as a privacy-safe CSV bundle or ZIP of CSV files.
- Support Docker Desktop with Docker Compose as the personal Windows launcher and prerequisite. Aspire remains a developer alternative; no desktop wrapper is added.
- Document start, stop, data locations, backup, and restore. A complete backup covers `mongodb-data` financial data and `keycloak-postgres-data` identities; `redis-data` contains disposable sessions and need not be restored. Verification signs in after restore and checks expected account and transaction counts.
- Keep operational status and recovery guidance in the runbook; an in-app release checklist is deferred.
- Keep deletion automation, public deployment, Kubernetes hardening, and full Grafana operations outside this personal MVP.

## User journey

1. The owner signs in and imports a statement or enters transactions manually.
2. The organization view lets the owner create and preview deterministic rules without silently overriding imported or manual choices.
3. The owner confirms rules and reviews their applied results.
4. The dashboard opens on the current month and explains income, expenses, net cash flow, budget status, recurring obligations, and runway.
5. The owner can change the month or runway assumption and immediately see recomputed results.
6. The owner exports all personal data and follows the documented backup/restore steps before relying on the installation.

## Architecture and data boundaries

- The ASP.NET Core API remains authoritative for rule evaluation, recurrence detection, aggregation, budget calculations, runway calculations, ownership, and export assembly.
- Next.js renders workflows through the generated API client and performs no independent financial calculations.
- New MongoDB records are owner-scoped. Rules store priority, enabled state, bounded match conditions, action, and timestamps. Recurring decisions refer to stable fingerprints rather than copying statement rows. Budgets store month/home currency and decimal amounts.
- Aggregations use stored normalization snapshots and decimal arithmetic. Missing-rate data produces an explicit partial result; it never silently substitutes a current rate.
- Existing privacy rules continue to prohibit financial text, amounts, identifiers, exports, or owner information in logs and telemetry.

## Failure behavior

- A rule preview or save fails as a whole on invalid conditions; it never partially applies a malformed rule.
- Rule reprocessing is repeat-safe and records its outcome without overwriting manual corrections.
- Dashboard sections remain available when one calculation is partial, with a precise warning and excluded-count summary.
- Export is generated only for the authenticated owner, uses bounded memory/disk behavior, and leaves no durable temporary archive behind.
- Backup and restore instructions include verification that the restored owner can sign in and see expected account and transaction counts.

## Delivery order

1. Categorization rules with preview and manual-override protection.
2. Cash-flow aggregation and accessible dashboard.
3. One total monthly budget and explainable runway.
4. Owner export, local backup/restore runbook, and end-to-end release verification.
5. Recurring-expense detection only if every mandatory gate is already green.

Each slice must be usable through the web interface before the next slice starts. Contract changes and regenerated clients land together.

## Acceptance criteria

The personal MVP is complete when:

- the owner can import or enter transactions and organize them with previewed, explainable rules;
- manual corrections survive rule reprocessing;
- the selected month shows normalized income, expenses, net cash flow, category/currency breakdowns, total budget status, and explainable runway;
- missing exchange-rate data is visible and cannot produce a falsely complete total;
- a complete owner export can be produced and inspected;
- the local stack has documented start, stop, backup, restore, and verification steps;
- keyboard use, narrow-screen layout, focus behavior, labels, contrast, reduced motion, and empty/error/loading states pass the existing accessibility gates;
- focused tests cover validation, authorization, user isolation, decimal behavior, idempotency, missing-rate behavior, and export privacy;
- formatting, linting, type checks, unit/integration tests, builds, generated-contract checks, and relevant security checks pass.

## Explicitly deferred

- AI or probabilistic categorization
- Direct bank connections, OCR, PDF, and XLSX imports
- Recurring-expense detection, category budgets, tax/reimbursement markers, and an in-app operations screen unless completed after every mandatory gate
- Shared households, multiple owners, invitations, or public accounts
- Native/mobile feature expansion or offline synchronization
- Public cloud production hosting, Helm/Kubernetes release work, image signing, and full observability dashboards
- Financial advice, tax filing, payment initiation, investment tracking, and accounting workflows

