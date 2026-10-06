# Financial Ledger Core and Quick Entry Design

**Date:** 2026-10-06  
**Status:** Proposed for review  
**Target:** Sprint 2, delivered as a sequence of independently reviewable vertical slices

## Purpose

Sprint 2 turns the authenticated foundation into the first useful product experience. An authenticated user can bootstrap a personal profile, create cash or bank accounts, organize categories, record income and expenses, and review a paginated transaction history. The web experience is responsive from small phones through wide desktop screens.

The product is not positioned as another generic expense tracker. Its long-term promise is:

> Record money in one line across currencies, then understand what is actually safe to spend after taxes, commitments, transfer fees, and currency losses.

Sprint 2 establishes the ledger and capture layers required for that promise. It does not calculate cross-currency safe-to-spend or financial runway yet; those depend on the historical conversion and planning capabilities scheduled for later sprints.

## Users and success criteria

The primary user is a freelancer, contractor, remote worker, or expat whose income is irregular and whose earning and spending currencies may differ.

Sprint 2 succeeds when that user can:

- complete first-use setup with a display name, home currency, and first financial account;
- maintain user-owned cash and bank accounts;
- use system defaults and personal income or expense categories;
- record, edit, soft-delete, filter, and page through income and expense transactions;
- enter a routine transaction as one line, review predicted fields, and explicitly confirm it;
- fall back to a complete manual form with any recognized values prefilled;
- use the complete workflow at phone, tablet, laptop, and wide-desktop sizes without clipped controls or page-level horizontal scrolling;
- receive clear loading, empty, validation, failure, and recovery states;
- remain isolated from every other user's profile and financial records.

## Scope

### Included

- User profile bootstrap from the authenticated Keycloak issuer and subject
- Home-currency preference
- Cash and bank financial accounts
- Income and expense categories
- Income and expense transactions
- Deterministic Quick Entry interpretation with confidence and warnings
- Merchant-history category and account suggestions
- Explicit preview and confirmation before every Quick Entry save
- Manual transaction entry and editing
- Server-side filtering and cursor-based pagination
- Responsive transaction workspace and adaptive navigation
- User isolation, validation, observability, accessibility, and automated verification

### Deferred

- Hosted generative-AI calls
- Training or shipping a local machine-learning model
- Automatic saving from a prediction
- Voice, receipt, image, or OCR capture
- Transfers as a first-class ledger operation
- Split expenses and reimbursements
- Historical exchange-rate lookup and currency conversion
- Cross-currency aggregation
- Tax-reserve calculations
- Safe-to-spend and runway calculations
- Bank synchronization and statement import
- Offline mutation queues and conflict resolution
- Native Expo implementation

Quick Entry may recognize language that suggests a deferred operation, such as a transfer or split. It must respond with an explicit unsupported-operation warning and prefill only fields that are unambiguous. It must not coerce a transfer into income or expense.

## Domain model

All user-owned records use an internal identifier and an immutable owner key derived from the authenticated `(issuer, subject)` pair. Email and client-supplied owner identifiers are never authorization keys.

### UserProfile

- `id`
- `ownerKey`
- `displayName`
- `email` as mutable display/contact metadata, not identity
- `homeCurrency` as an ISO 4217 code
- `createdAt`
- `updatedAt`

Profile bootstrap is idempotent. Reading or creating the profile uses only the authenticated identity. The client may update display name and home currency but cannot supply the owner key.

### FinancialAccount

- `id`
- `ownerKey`
- `name`
- `type`: `cash` or `bank`
- `currency`: one ISO 4217 code
- `openingBalance`: decimal-safe value
- `status`: `active` or `archived`
- `createdAt`
- `updatedAt`

Opening balance is immutable after creation. Corrections are represented by a transaction rather than rewriting the opening state. An account with transactions is archived, not physically deleted.

### Category

- `id`
- `ownerKey` for personal categories; absent only for repository-defined system defaults
- `name`
- `transactionType`: `income` or `expense`
- `icon`
- `colorToken`
- `isSystemDefault`
- `status`: `active` or `archived`
- `createdAt`
- `updatedAt`

System defaults are readable by every authenticated user and immutable through user endpoints. Personal categories are strictly owner-scoped. Names are unique per owner and transaction type after normalization.

### Transaction

- `id`
- `ownerKey`
- `accountId`
- `categoryId`
- `type`: `income` or `expense`
- `amount`: positive, decimal-safe value
- `currency`: copied from the selected account
- `occurredOn`: user-local calendar date
- `merchant`
- `note`
- `status`: `active` or `deleted`
- `createdAt`
- `updatedAt`
- `deletedAt` when deleted

The server derives currency from the account and rejects a mismatched client value. Account and category must belong to the authenticated user, except that a category may be a system default. Category type must match transaction type. Soft-deleted transactions are omitted from ordinary queries.

Sprint 2 does not convert money. A Quick Entry currency that differs from the selected account currency remains unresolved and requires the user to select a matching account or use the manual form.

## Application boundaries

The backend remains a modular monolith with Clean Architecture boundaries.

### Domain

Owns entities, decimal-safe money invariants, account and category status rules, and transaction consistency. It has no ASP.NET Core, MongoDB, parsing, or model-runtime dependency.

### Application

Owns profile, account, category, transaction, and interpretation use cases. It defines repositories and an `ITransactionDraftInterpreter` contract. Interpretation returns a draft and never writes a transaction.

### Infrastructure

Implements MongoDB repositories and indexes. The initial deterministic interpreter may live in Application when it contains only domain-neutral parsing rules; user-history lookup remains behind Application repository contracts. A future local model implements the interpreter contract in Infrastructure so ONNX or another runtime never enters Domain or Application.

### API

Authenticates requests, derives the owner key, validates transport input, exposes OpenAPI, applies bounded rate and request-size limits to interpretation, and maps failures to Problem Details. The API never logs raw Quick Entry text, merchant text, notes, or financial amounts.

### Web

Uses the generated OpenAPI client through feature adapters. Presentation components never call product endpoints directly. The transactions feature owns Quick Entry state, the confirmation preview, filters, pagination, manual form, and responsive transaction presentation.

## API surface

Endpoint names are design-level contracts; the implementation plan will lock exact DTO names through tests and OpenAPI generation.

### Profile

- `GET /api/profile`
- `PUT /api/profile`

`GET` idempotently bootstraps the user profile when necessary. `PUT` updates allowed profile fields only.

### Accounts

- `GET /api/accounts`
- `POST /api/accounts`
- `PATCH /api/accounts/{accountId}`
- `DELETE /api/accounts/{accountId}` to archive

### Categories

- `GET /api/categories?type=`
- `POST /api/categories`
- `PATCH /api/categories/{categoryId}`
- `DELETE /api/categories/{categoryId}` to archive a personal category

### Transactions

- `GET /api/transactions?cursor=&limit=&type=&accountId=&categoryId=&from=&to=&query=`
- `POST /api/transactions`
- `GET /api/transactions/{transactionId}`
- `PUT /api/transactions/{transactionId}`
- `DELETE /api/transactions/{transactionId}` to soft-delete

The list endpoint uses stable cursor pagination ordered by occurrence date and a deterministic tie-breaker. Limits are bounded by the server. Filters are user-scoped before any resource identifier is evaluated.

### Quick Entry

- `POST /api/transactions/interpret`

Input contains a bounded plain-text entry plus optional user-local date and preferred account context. Output is a non-persisted transaction draft:

- recognized transaction type;
- decimal amount;
- ISO currency hint;
- occurrence date;
- merchant hint;
- category and account suggestions;
- confidence per field, not only one aggregate score;
- warnings and unsupported-operation signals;
- a normalized explanation of why each suggestion was made.

The endpoint never creates a transaction. Confirmation uses the ordinary `POST /api/transactions` contract, which revalidates all fields authoritatively.

## Quick Entry prediction design

### MVP interpreter

The deterministic interpreter processes:

1. explicit ISO currency codes and common currency symbols;
2. locale-aware decimal and grouping separators;
3. positive monetary amounts;
4. today, yesterday, ISO dates, and supported locale date forms;
5. income and expense intent keywords;
6. keyword-based category candidates;
7. exact normalized merchant matches from the user's confirmed history;
8. account suggestions based on currency and prior confirmed merchant/account use;
9. ambiguity and unsupported-operation warnings.

The interpreter must prefer an unresolved field over an invented value. A default home currency may be suggested only when the input omits currency, and the preview must label it as a default rather than explicit input.

### Confidence and learning

Each field records its source and confidence:

- `explicit`: directly present in input;
- `history`: derived from the user's prior confirmed entries;
- `rule`: deterministic keyword or format rule;
- `default`: derived from profile or selected account context;
- `unresolved`.

Confirmed transactions provide personal suggestion history without creating a separate opaque training-data store. Corrections affect future merchant suggestions because confirmed ledger data is authoritative. Raw failed interpretations are not retained.

The MVP never auto-saves, even at high confidence. This is required because the feasibility spike found that a complex multi-currency sentence could receive high confidence while its type was wrong.

### Future local model

`ITransactionDraftInterpreter` permits a future local inference implementation. Before enabling it, the project must have:

- an opt-in, anonymized and legally reviewed training-data policy;
- a versioned evaluation corpus containing routine and adversarial phrases;
- accuracy and calibration thresholds by field;
- deterministic validation after inference;
- model provenance, versioning, size, latency, and rollback controls;
- a no-model fallback.

The local model is an enhancement to interpretation, never the authority for ledger writes or financial advice.

## Web experience

### Onboarding

The authenticated first-use flow asks for display name, home currency, and the first cash or bank account. Defaults are explained and reversible. Completion leads to the transaction workspace.

### Transaction workspace

Transactions are the primary page. It contains:

- a prominent Quick Entry control;
- income, expense, and available account summaries based on real ledger data;
- URL-backed filters;
- a paginated transaction list;
- add, edit, and delete actions;
- empty, loading, validation, degraded, and retry states.

Charts are not part of Sprint 2. Summary cards must not imply cross-currency totals before Sprint 3; mixed-currency accounts are presented separately.

### Quick Entry interaction

The user types a phrase and requests interpretation. The interface shows an editable preview with source and uncertainty cues. Uncertain fields receive text and icon treatment rather than color alone. Confirmation creates the transaction through the normal endpoint. “Edit all details” opens the manual form with recognized values prefilled.

Keyboard behavior on desktop includes a documented shortcut to focus Quick Entry, predictable tab order, Escape to close overlays, and no shortcut that submits without review.

### Manual entry

The complete form remains available at all times and is the fallback for unsupported or ambiguous entries. It includes type, amount, account, category, occurrence date, merchant, and note. Currency is displayed from the selected account and is not independently editable.

## Responsive and adaptive UI requirements

The web UI is mobile-first and must reflow continuously rather than support only a few screenshots.

### Supported range

- Core flows work from 320 CSS pixels wide through at least 1920 CSS pixels.
- No page-level horizontal scrolling is permitted at 320 pixels or at browser zoom/reflow equivalent to 320 CSS pixels.
- Components tolerate long translated labels, long merchant/category names, large monetary values, validation text, and 200% text zoom without clipping essential controls.
- Content uses fluid widths, `minmax`, wrapping, and bounded maximum widths. Fixed widths are allowed only for small icons and intentionally fixed affordances.

### Navigation and composition

- Phone: compact header, bottom navigation, and a reachable add action.
- Tablet: content-aware grid with navigation chosen by available width rather than device detection.
- Desktop: persistent sidebar and a constrained readable content column.
- Wide desktop: additional space improves scanning; it does not stretch forms or text to unreadable widths.

### Adaptive controls

- Inputs, buttons, segmented controls, menus, and icon controls meet a minimum 44 by 44 CSS-pixel touch target where practical.
- Quick Entry is full-width on small screens and remains visually primary on larger screens.
- The transaction editor is a bottom sheet or full-screen dialog on small screens and a side sheet on larger screens.
- Transaction rows become stacked cards below the width where the tabular layout can remain readable. The semantic information and available actions remain equivalent.
- Filter controls collapse into an accessible filter sheet on small screens and appear inline when space permits.
- Summary cards use one, two, or three columns according to available width and never force overflow.
- Monetary values use tabular numerals, wrap or truncate only with an accessible full-value label, and never lose the currency code.

Components adapt automatically. User-facing drag-to-resize panels are out of scope because they do not improve the core transaction workflow.

### Accessibility

- WCAG 2.2 AA is the baseline for core workflows.
- Every interaction is keyboard operable with visible focus.
- Dialogs and sheets manage focus and return it to the invoking control.
- Status changes use appropriate live regions without excessive announcements.
- Financial direction, prediction confidence, and validation never rely on color alone.
- Motion respects `prefers-reduced-motion`.

## Data flow

### Confirmed Quick Entry

1. The web client submits bounded text and context to the interpretation endpoint.
2. The API derives the authenticated owner and calls the interpreter.
3. Rules extract explicit values and repositories provide owner-scoped history suggestions.
4. The API returns a non-persisted draft with per-field source, confidence, and warnings.
5. The user reviews or edits the draft.
6. The web client submits the confirmed transaction through the generated client.
7. The API revalidates ownership and domain invariants, persists the transaction, and returns the resource.
8. The UI invalidates relevant list and summary data and announces success.

### Manual entry

The manual form skips interpretation and submits the same create-transaction contract used after Quick Entry confirmation. There is only one authoritative write path.

## Error handling

- Validation errors map to specific fields and preserve user input.
- An interpretation timeout or failure leaves Quick Entry text intact and offers the prefilled manual form.
- Unsupported language or operation returns a successful draft response with explicit warnings when safe partial extraction is possible.
- Missing or archived account/category references return safe Problem Details.
- Cross-user identifiers are indistinguishable from missing resources.
- Concurrent edits use an update token or equivalent optimistic-concurrency mechanism; the UI offers reload and retry rather than silently overwriting.
- Delete is recoverable at the persistence level through soft deletion, although an end-user restore flow is deferred.
- Raw financial input, merchant names, notes, amounts, and prediction text are excluded from logs, traces, metrics, and error bodies.

## Persistence and indexes

MongoDB collections remain owned by Infrastructure. Required indexes include:

- unique profile owner key;
- account owner plus normalized name/status;
- personal category owner plus type plus normalized name/status;
- transaction owner plus status plus occurrence date plus deterministic identifier;
- transaction owner plus account and date;
- transaction owner plus category and date;
- transaction owner plus normalized merchant and recent date for suggestions.

Repository methods accept the owner key as a required parameter. No user-owned lookup has an overload that accepts only a resource identifier.

## Security and privacy

- All product endpoints require the existing authenticated session and API bearer boundary.
- The API derives ownership exclusively from validated claims.
- Request sizes and list limits are bounded.
- Quick Entry is rate-limited independently from transaction creation.
- Free text is treated as sensitive financial data.
- No hosted AI provider receives Quick Entry text in Sprint 2.
- Confirmation is required before persistence.
- The application does not describe predictions as financial advice.

## Testing strategy

### Domain and Application

- Money precision and positivity
- Account-currency and category-type consistency
- Immutable opening balance
- Archive and soft-delete behavior
- User isolation for every repository operation
- Cursor ordering and filter combinations
- Optimistic concurrency

### Prediction evaluation

- A versioned corpus separates routine examples from adversarial examples.
- Tests cover locale-formatted amounts, currency ambiguity, dates, multiple amounts, fees, refunds, transfers, split language, written numbers, OCR-like mistakes, and incomplete input.
- Accuracy is reported per field and by scenario class; aggregate accuracy alone is insufficient.
- Confidence calibration tests fail when an incorrect required field is marked safe.
- The MVP release gate is 100% correctness for the documented supported grammar and zero incorrect required fields presented without review warnings in the adversarial corpus.
- Performance tests keep deterministic interpretation comfortably below interactive latency budgets.

### API and integration

- Success, validation, not-found, concurrency, and failure responses
- Owner scoping and cross-user isolation
- System versus personal category permissions
- OpenAPI generation and stale-client detection
- MongoDB index and decimal serialization behavior
- Interpretation endpoint privacy and rate limits

### Frontend

- Quick Entry preview, correction, confirmation, fallback, and retry
- Manual create/edit/delete flows
- URL-backed filtering and pagination
- Loading, empty, validation, success, and failure states
- Keyboard navigation, focus management, accessible names, and live announcements
- Responsive component tests plus browser-level checks at representative widths of 320, 390, 768, 1024, 1440, and 1920 pixels
- Reflow at 200% and 400% zoom where applicable
- Long content, large amounts, translated-label expansion, and reduced-motion behavior
- No page-level horizontal overflow in core routes

## Delivery sequence

Implementation should be split into reviewable vertical slices rather than one large pull request:

1. Profile bootstrap and onboarding
2. Accounts and categories
3. Manual transaction ledger and generated contracts
4. Responsive transaction workspace
5. Quick Entry deterministic interpretation and confirmation preview
6. Independent accessibility, responsive, privacy, and cross-user verification

Each slice follows test-first development, updates OpenAPI-generated artifacts with backend contract changes, and passes relevant formatting, lint, type, unit, integration, build, and security gates.

## Decision summary

- Web-first responsive MVP; no native application in Sprint 2
- Manual transaction write path remains authoritative
- Quick Entry is primary capture UX but always produces an editable preview
- Deterministic, private interpretation only for the MVP
- Future local model behind an interpreter interface
- No cross-currency totals or safe-to-spend claims before conversion and planning foundations exist
- One account has one currency in Sprint 2
- User ownership is derived server-side for every operation
- Responsive behavior is an acceptance criterion, not a cosmetic follow-up
