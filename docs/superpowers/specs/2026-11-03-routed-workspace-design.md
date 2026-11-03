# Routed Workspace Design

## Outcome

Replace the authenticated single-page ledger with separately addressable workspace pages, a consistent menu, and accessible breadcrumbs. The personal MVP keeps one access level: every workspace page is available to an authenticated user and unavailable to an anonymous user. Route metadata will carry an explicit permission value so later role-based access can be introduced without redesigning navigation.

## Routes

| Route | Menu label | Breadcrumb | Content |
| --- | --- | --- | --- |
| `/dashboard` | Dashboard | Home / Dashboard | Monthly insights and ledger summary |
| `/transactions` | Transactions | Home / Transactions | Transaction entry, list, and normalization detail |
| `/imports` | Imports | Home / Imports | Statement upload, mapping, and import status |
| `/accounts` | Accounts | Home / Accounts | Account list, maintenance, and creation |
| `/categories` | Categories | Home / Categories | Category maintenance |
| `/rules` | Rules | Home / Rules | Organization rules and previews |
| `/exports` | Exports | Home / Exports | Personal data export |
| `/settings/profile` | Profile | Home / Settings / Profile | Profile preferences |

The public `/` page remains the signed-out product landing page. After authentication it sends a completed profile to `/dashboard`; incomplete profiles continue through onboarding before entering the workspace. Unknown paths use Next.js not-found behavior.

## Architecture

A single typed route registry is the source of truth for paths, labels, icons, breadcrumb segments, and the required `authenticated` permission. Desktop and mobile navigation consume this registry and render Next.js links with an active-page indication. Breadcrumbs also consume the registry and expose semantic `nav` and ordered-list markup.

The workspace route group owns a shared client layout. It checks the current session, preserves the existing account controls and sign-out behavior, and redirects anonymous visitors to `/auth/login?returnTo=<safe workspace path>`. After authentication, one bootstrap provider loads the owned profile, accounts, and categories and keeps that data available while users move between workspace pages. Onboarding remains a gate: incomplete bootstrap data shows the setup form; successful setup navigates to `/dashboard`.

Each page is a thin route entry that renders only its feature. Shared bootstrap state provides the owner ID, home currency, accounts, categories, and a ledger revision counter. Feature mutations update the provider or increment the revision so dependent views refresh without combining every feature into one DOM tree.

## Access and failure behavior

- `anonymous` may access `/` and authentication endpoints only; a workspace URL initiates sign-in and preserves a safe local return target.
- `authenticated` may access every workspace route in the MVP.
- Navigation visibility and route enforcement both use the route registry; hiding a menu is never treated as authorization.
- Session-check failures show retryable account feedback rather than assuming the user is anonymous.
- A `401` from bootstrap offers sign-in again; other bootstrap failures preserve the shell and offer retry.
- Route metadata rejects or falls back safely for unknown paths and never produces an external return URL.

## Accessibility and responsive behavior

The desktop sidebar and mobile navigation expose the same destinations and active state. The breadcrumb has an accessible label, marks the final item with `aria-current="page"`, and does not turn the current page into a redundant link. The skip link continues to focus the shared main region. Page changes produce exactly one level-one heading for the selected workspace view.

## Testing

Focused component tests cover the registry, active navigation, breadcrumb semantics, anonymous redirect, session failure, onboarding transition, and isolated page composition. Existing feature tests continue to verify feature behavior. Playwright coverage verifies direct/deep links, browser back/forward navigation, menu navigation, and anonymous workspace access. Formatting, linting, type checking, unit tests, production build, and the relevant end-to-end suite form the completion gate.

## Deferred

Keycloak feature roles, administrator assignment UI, per-role API policies, and multi-user organization membership are intentionally deferred. The explicit permission field and enforcement boundary are extension points, not a claim that full RBAC exists in this MVP.
