# Financial organization runbook

## Purpose

Sprint 5 adds explainable transaction classification and recurring-expense review without sending financial data to an external analysis service. All reads, changes, decisions, and history are scoped to the authenticated issuer and subject.

## Classification behavior

- Manual and imported classifications are protected from automatic rules.
- Rules may classify only uncategorized or previously rule-classified transactions.
- The winner is the lowest numeric priority, then the earliest creation time, then the stable rule identifier.
- A manual edit can change the category and personal tags and must include a reason.
- The transaction exposes the current provenance, applied rule when present, and correction count.
- Correction history retains the latest 100 immutable entries.
- Reverse restores the latest unreversed correction, records that reversal, changes provenance to manual, and clears rule attribution.

Personal tags are organization aids. They are not tax, accounting, or legal classifications.

## Recurring detection

The detector considers owner-scoped expense transactions and groups them by normalized merchant and currency. At least three occurrences are required. Supported cadence windows are daily, weekly, monthly, quarterly, and annual, and at least two-thirds of consecutive date gaps must fit one window.

Amounts are stable when their variation stays within the greater of five percent or one minor currency unit. Candidates outside that tolerance are shown as variable rather than hidden. Each card presents its cadence, amount behavior, occurrence count, date span, and supporting transactions.

Review actions are:

- **Confirm**: accept the detected obligation.
- **Dismiss**: hide it from the likely list while preserving the decision.
- **Correct**: save an owner correction to the presented recurring details.
- **Reset**: deactivate the current decision and return the candidate to detection review without deleting audit history.

Decisions use optimistic concurrency. If another tab changes the same candidate, reload before trying again. Detection intentionally stops with a safe capacity error above 5,000 eligible transactions; it never returns an incomplete recurring picture. Archive older data or introduce a separately designed pagination/materialization phase before raising this limit.

## Troubleshooting

If a rule does not apply, verify that the transaction is uncategorized or already rule-classified and inspect higher-precedence matching rules. Manual and imported classifications are intentionally skipped.

If a correction conflicts, reload the transaction and review the newest category, tags, and history before submitting a new explicit change. If reversal is unavailable, the latest correction is already reversed or there is no reversible entry.

If a recurring item is absent, confirm that it has a merchant, is an expense, has at least three occurrences in one currency, and meets a supported cadence. Variable amounts are allowed and are labeled. A dismissed candidate appears in the dismissed view and can be reset.

## Privacy and telemetry

Do not log or attach to telemetry merchant names, notes, amounts, tags, correction reasons, fingerprints with surrounding financial context, or supporting transaction details. Safe operational telemetry is limited to bounded result categories, timings, and counts. API errors must not echo financial input or internal exceptions.

## Verification

From the repository root, run:

```bash
dotnet format backend/ExpenseTracker.sln --verify-no-changes
dotnet build backend/ExpenseTracker.sln -warnaserror
dotnet test backend/ExpenseTracker.sln
npm --prefix frontend run format:check
npm --prefix frontend run lint
npm --prefix frontend run typecheck
npm --prefix frontend test
npm --prefix frontend run api:check
npm --prefix frontend run build
npm --prefix frontend run test:e2e
```

The generated API schema must change in the same commit as its backend contract. Browser tests use synthetic intercepted data and must cover classification/history, recurring decisions, routing, keyboard use, and responsive layouts.

## Acceptance map

- Classification and rule acceptance is covered by domain/application precedence tests, owner-scoped persistence tests, API contract tests, the classification editor/history component tests, and ledger browser tests.
- Recurring acceptance is covered by cadence/amount detector tests, decision persistence and API tests, recurring workspace tests, and routing/browser tests.
