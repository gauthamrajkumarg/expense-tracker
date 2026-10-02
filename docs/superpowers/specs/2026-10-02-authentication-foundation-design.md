# Authentication Foundation Design

**Date:** 2026-10-02

**Status:** Approved in design review

**Target:** Sprint 1 authentication foundation

## Purpose

Provide production-shaped authentication for the Expense Tracker web and mobile clients without mixing identity data into the expense domain. The design must remain approachable for local development, demonstrate modern security practices, and preserve the separate deployment boundaries of Next.js, Expo, ASP.NET Core, and supporting infrastructure.

Success means a new developer can start the local environment, sign in from web and mobile, call protected user-owned endpoints, restart services without losing identities, and revoke all of a user's sessions.

## Scope

This foundation includes:

- Keycloak-based registration, login, logout, password recovery, and session management.
- A Next.js backend-for-frontend (BFF) session for browser clients.
- A native OAuth flow for the Expo React Native client.
- ASP.NET Core JWT validation and stable user identity mapping.
- PostgreSQL persistence for Keycloak and Redis persistence for web sessions.
- Version-controlled, development-safe realm configuration.
- Local orchestration through Aspire with Docker Compose as the portable fallback.
- Automated security, integration, and end-to-end verification.

Social identity providers, multi-factor authentication, production high availability, advanced database tuning, and immediate denylisting of issued access tokens are deferred.

## System Architecture

Keycloak is the single identity authority for web and mobile. PostgreSQL stores Keycloak's durable state, including users, credentials, clients, roles, and realm configuration. MongoDB remains exclusively the application's expense-domain data store.

The browser uses a BFF boundary. Next.js completes the authorization flow, stores tokens in an opaque Redis-backed session, and gives the browser only a secure session cookie. Browser code never receives OAuth tokens. Next.js proxies authenticated `/api/**` requests to ASP.NET Core and attaches the current access token server-side.

The Expo app is a public OAuth client. It authenticates through the operating system's browser using Authorization Code with PKCE, stores sensitive credentials using the operating system's secure credential facility, and calls ASP.NET Core directly with bearer access tokens.

ASP.NET Core validates Keycloak-issued JWTs and authorizes access to application data. A user is identified by the immutable `(issuer, subject)` pair. Email addresses, usernames, and other mutable profile attributes must not serve as ownership keys.

```mermaid
flowchart LR
    U[User]

    subgraph Web
        W[Next.js BFF]
        R[(Redis sessions)]
    end

    subgraph Mobile
        M[Expo React Native]
        S[OS secure storage]
    end

    K[Keycloak]
    P[(PostgreSQL)]
    API[ASP.NET Core API]
    D[(MongoDB)]

    U --> W
    U --> M
    W -->|Authorization Code + PKCE| K
    W -->|Opaque HttpOnly cookie| R
    W -->|Bearer token through BFF| API
    M -->|System browser + PKCE| K
    M -->|Refresh credential| S
    M -->|Bearer access token| API
    K --> P
    API -->|Validate JWT| K
    API --> D
```

## Keycloak Configuration

Development uses one version-controlled realm configuration that is imported automatically during local startup. It contains realm structure, client definitions, roles, redirect URIs, and safe local defaults. It must not contain production secrets, signing material, real users, or reusable credentials.

The realm defines two clients:

- `expense-tracker-web` is a confidential client used only by the Next.js server. Its secret is injected through environment-specific secret configuration and is never exposed through browser-visible variables.
- `expense-tracker-mobile` is a public client that requires PKCE and has no client secret. Its allowed redirect URIs are restricted to the registered application and universal-link callbacks.

Authentication roles remain minimal for the MVP, initially using only `user`. Household membership, ownership, and permissions are application-domain concepts and remain outside Keycloak.

Local seed users may be created only by an explicit development setup mechanism with clearly non-production credentials. Production identities are created through supported Keycloak flows.

## Web Authentication and Sessions

The web login flow is:

1. Next.js generates `state`, `nonce`, and PKCE values.
2. Keycloak authenticates the user and redirects to a server-only callback.
3. Next.js validates the callback and exchanges the authorization code.
4. Next.js creates an opaque Redis session and returns only a session identifier in a cookie.
5. Authenticated browser API requests pass through the Next.js BFF, which refreshes tokens when required and forwards an access token to ASP.NET Core.

The cookie is `Secure`, `HttpOnly`, appropriately `SameSite`, narrowly scoped, and rotated after authentication. The session has a seven-day inactivity window with sliding renewal and an absolute maximum lifetime of 30 days. Access tokens have a target lifetime of 15 minutes.

Redis session records are keyed by opaque, high-entropy identifiers and indexed by the Keycloak user identifier so all of a user's web sessions can be revoked. Refresh tokens, access tokens, client secrets, and session contents must never appear in application logs.

## Mobile Authentication and Sessions

The Expo client opens Keycloak in the device's system authentication browser. Embedded WebViews and the OAuth implicit flow are prohibited. Authorization Code with S256 PKCE returns to the application through a registered application or universal link.

The client stores refresh credentials only through the operating system's secure credential facility. It keeps short-lived access tokens in memory where practical and sends them directly to ASP.NET Core as bearer tokens. The mobile application contains no client secret.

When refresh fails because the session was revoked or expired, the client removes local credentials and returns to the signed-out state. Keycloak remains the authority for both web and mobile authentication, even though the two client types use different token-handling boundaries.

## Logout and Revocation

The MVP includes current-device logout and **log out from all devices**.

Global logout performs coordinated revocation:

1. The authenticated client calls an ASP.NET Core account-session endpoint with its valid access token. The endpoint always derives the target user from that token; callers cannot supply another user's identifier.
2. A backend-only Keycloak administration client with the minimum available session-management permission tells Keycloak to terminate that user's active sessions and invalidate refresh tokens. Its credential is held only in secret configuration.
3. The account-session coordinator deletes every Redis web session indexed to that Keycloak user.
4. The initiating client removes its local cookie or secure credentials.
5. Other mobile clients clear credentials when token refresh fails.

The operation is idempotent. It revokes Keycloak first and then clears Redis. If either dependency fails, the endpoint returns a retryable failure and records a security-safe operational event. Retrying the request is safe; no distributed transaction is required. A Keycloak success followed by a Redis failure still prevents stored refresh tokens from producing new access tokens, while the retry completes Redis cleanup.

Issued access tokens are self-contained and may remain usable until their natural expiry, with a maximum target window of 15 minutes. The MVP does not add an API denylist or perform token introspection on every request. Immediate access-token revocation can be introduced later if a higher-risk financial capability requires it.

Password reset and account disablement use the same user-wide session revocation behavior.

## API Authentication and Authorization

ASP.NET Core validates token signature, issuer, audience, and expiry using Keycloak's published metadata and signing keys. Invalid or expired credentials produce `401 Unauthorized`. An authenticated user who lacks permission to a resource receives `403 Forbidden`.

Every read or write of user-owned data is scoped by the authenticated `(issuer, subject)` identity. A resource identifier alone never grants access. The API must not trust identity headers supplied directly by clients; identity comes only from a successfully validated access token.

The API remains independent of Redis for ordinary authorization. This preserves stateless request validation and prevents a Redis outage from becoming an API-wide authentication bypass or hard dependency.

## Failure Handling

- Web token refresh failure deletes the Redis session and cookie and requires a new login.
- Mobile token refresh failure clears secure credentials and returns the application to the signed-out state.
- State, nonce, redirect URI, or PKCE mismatches terminate the callback without creating a session.
- Temporary Keycloak or Redis outages fail protected operations closed and return retry-appropriate errors; they never bypass authentication.
- Authentication-adjacent BFF endpoints and global logout are rate limited.
- HTTPS is mandatory outside local development.
- Logs use correlation IDs and non-sensitive identity references. They exclude raw tokens, cookies, credentials, session bodies, and unnecessary personal data.

## Local Orchestration and Persistence

Aspire is the primary local application model. Docker Compose remains the portable fallback. Both describe the same essential topology:

- Keycloak
- PostgreSQL with a logically isolated Keycloak database and user
- Redis
- MongoDB
- ASP.NET Core API
- Next.js web application

A dedicated Keycloak database means logical ownership and lifecycle separation; it does not require a separate physical database server in local development. Local volumes preserve PostgreSQL, Redis where useful, and MongoDB state across routine container restarts.

The MVP uses one PostgreSQL instance and one Redis instance without clustering, replicas, or high-availability configuration. Production backup, replication, autoscaling, and managed-service selection belong to the deployment milestone.

## Verification Strategy

Unit tests cover:

- Session creation, lookup, rotation, expiry, and user-wide deletion.
- Token refresh decisions and refresh-failure cleanup.
- Cookie security attributes.
- Claim mapping to `(issuer, subject)`.
- Global logout coordination.
- Idempotent global-logout retries and partial dependency failures.

Integration tests run against disposable Keycloak, PostgreSQL, and Redis instances and cover:

- Realm import and client configuration.
- Valid login and token validation.
- Missing, expired, wrongly issued, and wrongly targeted tokens.
- Forbidden cross-user resource access.
- Persistence across service restarts.

Web end-to-end tests cover login, authenticated API access, refresh, current-device logout, and global logout. Mobile tests cover callback validation, secure-storage integration boundaries, refresh, and forced sign-out. A smaller device-level smoke suite validates the real system-browser redirect path.

CI validates the committed realm import so configuration drift fails before deployment. Health checks distinguish startup and readiness from liveness and do not report readiness until required dependencies are usable. OpenTelemetry records authentication latency and failure categories without recording credentials or token contents.

## Acceptance Criteria

- A fresh local checkout can start the complete identity topology through documented orchestration.
- Keycloak identities survive ordinary service and container restarts.
- Web users authenticate without exposing OAuth tokens to browser JavaScript.
- Expo users authenticate through the system browser using Authorization Code with PKCE and no client secret.
- ASP.NET Core rejects invalid issuer, audience, signature, and expiry values.
- All application data access is scoped by the authenticated `(issuer, subject)` identity.
- Current-device logout removes that client's local session.
- Global logout revokes Keycloak sessions and all indexed Redis web sessions; remaining access-token exposure is bounded by the 15-minute lifetime.
- Secrets, real credentials, raw tokens, and session contents are absent from Git and logs.
- Automated tests demonstrate valid access, authentication failures, authorization failures, refresh behavior, user isolation, and global logout.

## Deferred Work

- Social identity-provider brokering.
- Multi-factor and passkey authentication.
- Immediate API-side access-token denylisting.
- Keycloak, PostgreSQL, or Redis high availability.
- Production backup, disaster recovery, autoscaling, and capacity tuning.
- Administrative identity-management UI beyond Keycloak's supported administration surface.

## References

- [OAuth 2.0 for Native Apps (RFC 8252)](https://www.rfc-editor.org/info/rfc8252/)
- [Expo AuthSession](https://docs.expo.dev/versions/latest/sdk/auth-session/)
- [Keycloak database configuration](https://www.keycloak.org/server/db)
- [Keycloak production configuration](https://www.keycloak.org/server/configuration-production)
