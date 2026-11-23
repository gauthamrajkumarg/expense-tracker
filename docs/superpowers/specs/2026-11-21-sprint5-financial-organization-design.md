# Sprint 5 Financial Organization Design

## Intent

Complete roadmap issues #29 and #24 so a signed-in owner can organize transactions predictably, preserve every manual correction, and review recurring obligations without opaque automation. The feature is for one private financial workspace, but every boundary remains tenant-safe and production-shaped.

## Goals

- Finish deterministic categorization rules: explicit ordering, preview, apply, provenance, and manual-override precedence.
- Add personal `tax-deductible` and `reimbursable` tags without implying tax eligibility.
- Record category and tag correction history and allow a supported correction to be reversed.
- Detect recurring candidates deterministically from owned, non-deleted expense transactions.
- Let the owner confirm, dismiss, or correct a candidate and preserve that decision across reruns.
- Show a responsive, accessible subscription/recurring-obligation overview with evidence, cadence, amount/currency, uncertainty, and next expected date.
- Keep ASP.NET OpenAPI authoritative and consume only the generated client from Next.js.

## Non-goals

- AI/probabilistic classification, financial or tax advice, payments, subscription cancellation, bank connectivity, notifications, or background scheduling.
- Automatically creating future transactions.
- Cross-currency recurring grouping: candidates remain in one original currency and retain their source transactions.
- Reconstructing audit history for corrections made before Sprint 5.

## Anti-goals

- A rule must never silently replace a manual or imported category assignment.
- Detection must never present a weak guess as a confirmed subscription.
- A decision rerun must not erase a prior confirmation, dismissal, correction, or reversal.
- API errors, telemetry, and logs must not expose merchant text, descriptions, amounts, rule content, transaction IDs, or owner identifiers.

## Constraints

- Domain remains independent of ASP.NET Core, MongoDB, and Infrastructure.
- Every repository read/write accepts `UserIdentity` and applies the owner filter together with resource IDs.
- Decimal money and original transaction currency remain authoritative; no current-rate conversion is introduced.
- Contract changes regenerate and commit `frontend/src/lib/api/generated/schema.d.ts` in the same change.
- New behavior is test-first and covers validation, authorization, cross-user isolation, stale versions, failure states, keyboard access, and responsive layouts.
- Candidate reads are bounded. Detection fails safely rather than scanning an unbounded ledger.

## Approaches considered

### 1. Frontend-only organization

Add local tags and recurring grouping in the browser. This looks fast but duplicates financial rules, cannot guarantee owner isolation or durable decisions, and loses correction history. Rejected.

### 2. Batch analysis subsystem

Create jobs, queues, and stored analysis snapshots. This scales later but adds scheduling, retry, and operational complexity that Sprint 5 does not require. Rejected for now.

### 3. Server-authoritative vertical slices — selected

Extend the existing rule/transaction model, then add an on-demand recurring analysis service. Persist only user-owned decisions and correction events; derive candidates deterministically from ledger data each time. Each slice ships API, generated client, UI, and tests together. This is the shortest path that still meets the full acceptance criteria.

## Classification and correction model

`FinancialTransaction` gains two personal boolean tags: `IsTaxDeductible` and `IsReimbursable`. API copy consistently calls these personal markers and states that they are not tax determinations.

Every supported category or tag change creates an owner-scoped immutable `ClassificationCorrection` containing:

- correction ID and transaction ID;
- prior and new category IDs;
- prior and new tag values;
- source (`manual`, `rule`, `import`, or `reversal`);
- a bounded reason code and optional bounded user note;
- initiating rule ID when applicable;
- timestamp, transaction version before/after, and nullable reversal link.

Correction entries are embedded as bounded immutable subdocuments in the owned transaction document so the transaction change and history append are one MongoDB compare-and-set update, including on standalone local MongoDB. A transaction retains at most 100 corrections; further correction attempts fail safely and require export/retention handling rather than silently dropping audit entries. The history API returns newest-first bounded pages. Reversal is an explicit compare-and-set operation: it may reverse only the latest unreversed correction for that transaction and only when the transaction still has the correction's resulting version/state. A reversal writes a new event; history is never deleted or rewritten.

Ordinary transaction editing and tag editing are manual actions. They clear `AppliedRuleId`, set category assignment source to `manual`, and write history when category/tags change. Import assignments stay `import`. Sprint 5 adds `uncategorized` assignment provenance for an explicit system fallback category. New imported rows with no user/category mapping use that fallback plus `uncategorized`; mapped imports remain `import`, and manually created/edited transactions remain `manual`. Existing manual/import data is never reclassified automatically. Rule application may update only `uncategorized` or already `rule`-assigned transactions. Manual and import assignments are always protected.

Rules continue to sort by ascending priority, then creation time, and the first enabled matching rule wins. The existing selected-rule Apply action evaluates all enabled rules for each candidate and changes a transaction only when the selected rule is that transaction's winner; preview reports winning matches separately from matches shadowed by a higher-priority rule. The UI exposes priority as ordering and shows winning, shadowed, protected, and skipped counts. Applying a rule is repeat-safe and records each applied category change.

Correction entries retain prior/new assignment provenance and prior/new applied-rule IDs for explanation. Reversal restores the prior category and tags but deliberately marks the resulting transaction `manual` and clears `AppliedRuleId`; a user-requested reversal is authoritative and must stay protected from later rules.

## Recurring candidate model

Detection is an owner-scoped, on-demand application query over bounded, non-deleted expense transactions. It normalizes merchant text with the existing `TransactionText` rules and groups only transactions sharing normalized merchant and original currency. A group requires at least three occurrences.

Supported cadences are `weekly`, `monthly`, `quarterly`, and `yearly`. The detector compares consecutive calendar-day gaps to deterministic tolerance windows:

- weekly: 6–8 days;
- monthly: 26–35 days;
- quarterly: 80–100 days;
- yearly: 350–380 days.

At least two-thirds of gaps must fit one cadence. Amount stability is calculated in original currency: the median amount is the display amount and each occurrence must be within the greater of 5% or one minor currency unit of the median. Groups outside the amount tolerance remain visible only as `variable` candidates when cadence evidence passes, with explicit uncertainty and an amount range.

Each candidate has a stable fingerprint derived from owner-independent normalized merchant, currency, and cadence inputs using a versioned hash; owner identity is never included in client-visible or logged values. The API returns evidence transaction summaries, occurrence count, last occurrence, median/range, cadence, next expected date, confidence explanation, and decision state.

## Recurring decisions

An owner-scoped `RecurringDecision` stores fingerprint, state (`confirmed` or `dismissed`), optional corrected display name, optional corrected cadence, version, timestamps, and a bounded audit-event array. Correcting a candidate is a confirmed decision with user-supplied display name and/or cadence; source transactions are never modified. The first PUT omits an expected version and creates version 1; later PUT/DELETE operations require the current version. One-document compare-and-set updates append decision audit events atomically.

When detection reruns:

- exact fingerprints reapply the stored decision;
- dismissed candidates remain hidden from the default overview but can be revealed;
- confirmed/corrected candidates appear separately from undecided likely candidates;
- changed evidence that produces a new fingerprint is undecided and does not inherit an unrelated decision;
- stale decisions whose evidence disappears are listed only in decision history, not as active obligations.

Decision writes are compare-and-set and owner-scoped. The UI supports confirm, dismiss, correct, and reset-to-undecided. Reset deletes no history: the current decision becomes inactive and a decision audit entry is retained.

## API shape

Extend transaction contracts with the two personal tags and classification provenance. Add owner-scoped endpoints:

- `PATCH /api/transactions/{id}/classification` — category/tags with expected version and optional bounded note;
- `GET /api/transactions/{id}/corrections` — bounded newest-first history;
- `POST /api/transactions/{id}/corrections/{correctionId}/reverse` — guarded reversal;
- `GET /api/recurring-candidates?includeDismissed=false` — on-demand bounded analysis plus decisions;
- `PUT /api/recurring-candidates/{fingerprint}/decision` — confirm, dismiss, or correct with expected version;
- `DELETE /api/recurring-candidates/{fingerprint}/decision?version=...` — reset to undecided while retaining audit history.

Existing categorization-rule endpoints remain compatible. Their apply response adds protected/skipped and correction counts.

## User experience

The Transactions route gains concise personal-tag controls and a correction-history action. History is a keyboard-operable dialog/drawer with prior/new category and tag labels, provenance, timestamp, reason, and a reversal button only when safe.

The Rules route keeps the existing create/edit/preview/apply flow, adds clear ordering and explains protected manual/import classifications. Outcome messages report matches, applied changes, and protected/skipped transactions.

Add `/recurring` to the authenticated workspace registry with breadcrumb `Home / Recurring`. The page separates:

- Confirmed obligations;
- Likely recurring candidates;
- Dismissed candidates (collapsed by default).

Cards show display name, original-currency amount or range, cadence, next expected date, occurrence count, and an expandable evidence list. All decisions require explicit controls, announce outcomes, preserve focus, and cover loading, empty, partial, validation, conflict, and service-failure states. Mobile layouts remain usable at 320px and 200% text.

## Error handling and privacy

- Cross-owner IDs/fingerprints return not found without confirming existence.
- Stale transaction or decision versions return conflict and prompt reload.
- Detection reports a safe bounded-ledger error rather than truncating silently.
- Candidate evidence is returned only to its owner and only through authenticated endpoints.
- Telemetry records operation names, counts, duration, and outcome only; no financial or identity content.

## Verification

- Domain/unit tests pin tag validation, correction/reversal invariants, rule precedence/protection, cadence boundaries, amount tolerance, variable candidates, fingerprint stability, and decision reconciliation.
- Mongo and API integration tests cover owner filters, stale versions, protected classifications, immutable history, rerun persistence, malformed fingerprints, bounded reads, and safe errors.
- Frontend unit tests cover generated-client adapters, accessibility, focus, validation, conflict/retry, empty/error states, and responsive rendering.
- Playwright covers rule ordering/application without overwriting manual/import classifications, tagging and reversing a correction, and confirm/dismiss/correct recurring workflows at mobile and desktop widths.
- Required gates: backend format/build/unit/integration, frontend format/lint/typecheck/unit/build, OpenAPI generation/freshness, and full Playwright.

## Delivery order

1. Harden rule precedence and add tags/correction history end-to-end.
2. Add recurring detector and decision persistence end-to-end.
3. Add the Recurring route, navigation, and complete browser journeys.
4. Reconcile issues #29/#24, documentation, and verification evidence.

