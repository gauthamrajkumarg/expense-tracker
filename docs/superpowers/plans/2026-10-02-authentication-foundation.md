# Authentication Foundation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add production-shaped Keycloak authentication for the Next.js web BFF and Expo mobile client, with ASP.NET Core authorization, PostgreSQL identity persistence, Redis web sessions, and user-wide logout.

**Architecture:** Keycloak is the single identity provider and persists to PostgreSQL. Next.js completes OIDC server-side and stores encrypted token sessions in Redis behind an opaque HttpOnly cookie; Expo uses system-browser Authorization Code with PKCE and OS secure storage. ASP.NET Core validates Keycloak JWTs, derives ownership from `(issuer, subject)`, and coordinates Keycloak plus Redis for idempotent global logout.

**Tech Stack:** .NET 10, ASP.NET Core JWT bearer authentication, Aspire 13.5.4, Keycloak, PostgreSQL, Redis, MongoDB, Next.js 16.3.6, React 19.2.8, TypeScript, `openid-client`, Expo SDK 57, `expo-auth-session`, `expo-secure-store`, xUnit, Vitest, and Docker Compose.

**Spec:** `docs/superpowers/specs/2026-10-02-authentication-foundation-design.md`

## Global Constraints

- Preserve Clean Architecture: Domain has no framework dependencies; Application owns identity/session abstractions; Infrastructure implements external integrations; API is the composition root.
- Keep MongoDB exclusively for expense-domain data. PostgreSQL belongs to Keycloak; Redis belongs to web sessions.
- Identify application users by the immutable `(issuer, subject)` pair; never use email or username as an ownership key.
- Access tokens target a 15-minute lifetime. Web sessions use a seven-day inactivity window with sliding renewal and a 30-day absolute maximum.
- Browser JavaScript never receives OAuth access or refresh tokens.
- The mobile client is public, uses Authorization Code with S256 PKCE through the system browser, and contains no client secret.
- Git may contain safe realm/client structure but no production secrets, signing material, real users, reusable credentials, raw tokens, or session bodies.
- Global logout is idempotent, revokes Keycloak first, clears every indexed Redis web session second, and returns a retryable failure on dependency errors.
- Aspire is the primary local application model; Docker Compose must expose the same essential topology and dependency behavior.
- Use npm during this phase. Do not introduce Nx, pnpm, or Turborepo.
- Any changed API endpoint or response requires regenerated `frontend/src/lib/api/generated/schema.d.ts` in the same commit.

## Review Focus

- A token with a valid signature but the wrong issuer or audience must receive `401`, covered by Task 3 integration tests.
- A caller attempting to revoke another user by injecting an identifier must be unable to choose the target, covered by Task 4 endpoint tests.
- Concurrent refresh of one web session must not corrupt or expose tokens, covered by Task 5 session-store tests.
- A Keycloak-success/Redis-failure global logout must be safe to retry and must not report success, covered by Task 4 coordinator tests.
- A forged mobile callback with mismatched state or PKCE data must not persist credentials, covered by Task 8 auth-session tests.

---

### Task 1: Reproducible Keycloak Realm and Secret Contract

**Files:**
- Create: `deploy/keycloak/realms/expense-tracker-realm.json`
- Create: `tests/platform/test_keycloak_realm.py`
- Modify: `.env.example`
- Modify: `docs/configuration.md`

**Interfaces:**
- Consumes: no earlier task.
- Produces: realm `expense-tracker`; audience `expense-tracker-api`; clients `expense-tracker-web`, `expense-tracker-mobile`, and backend-only `expense-tracker-session-admin`; role `user`; environment placeholders for confidential client credentials.

- [ ] **Step 1: Write failing realm-contract tests**

Add tests named `test_realm_has_expected_clients_and_token_lifetime`, `test_mobile_client_is_public_and_requires_pkce`, `test_confidential_secrets_are_environment_placeholders`, `test_realm_enables_registration_and_password_recovery`, and `test_realm_contains_no_seed_users`. Assert the exact names above, a 900-second access-token lifetime, S256 PKCE for mobile, confidential web/admin clients, enabled self-registration and reset-password flows, and an absent or empty `users` collection.

- [ ] **Step 2: Run the focused tests and confirm failure**

Run: `python -m unittest tests.platform.test_keycloak_realm -v`

Expected: FAIL because the realm export does not exist.

- [ ] **Step 3: Add the minimal development realm export and secret documentation**

Use Keycloak environment substitution for confidential client secrets. Configure exact local redirect origins for `http://localhost:3000` and the Expo development scheme `expensetracker://auth/callback`; do not use wildcard production redirects. Document every new variable in `.env.example` and `docs/configuration.md` without providing a working shared secret.

- [ ] **Step 4: Re-run the focused tests**

Run: `python -m unittest tests.platform.test_keycloak_realm -v`

Expected: PASS.

- [ ] **Step 5: Commit the realm contract**

```bash
git add deploy/keycloak/realms/expense-tracker-realm.json tests/platform/test_keycloak_realm.py .env.example docs/configuration.md
git commit -m "feat(auth): define development Keycloak realm"
```

### Task 2: Local Identity and Session Topology

**Files:**
- Modify: `backend/src/ExpenseTracker.AppHost/ExpenseTracker.AppHost.csproj`
- Modify: `backend/src/ExpenseTracker.AppHost/AppHost.cs`
- Modify: `backend/tests/ExpenseTracker.AppHost.Tests/AppHostContractTests.cs`
- Modify: `compose.yaml`
- Modify: `tests/platform/test_contract.py`
- Modify: `docs/runbooks/local-platform.md`

**Interfaces:**
- Consumes: Task 1 realm import and secret variable names.
- Produces: Aspire/Compose resources named `keycloak-postgres`, `keycloak-db`, `redis`, and `keycloak`; connection settings for API and web; persistent local storage and readiness gates.

- [ ] **Step 1: Extend AppHost contract tests first**

Add assertions that PostgreSQL, Redis, and Keycloak resources exist; Keycloak waits for PostgreSQL, API waits for Keycloak and MongoDB, web waits for API, Redis, and Keycloak; only API receives the backend administration credential; only web receives its OIDC secret and Redis connection.

- [ ] **Step 2: Run AppHost tests and confirm failure**

Run: `dotnet test backend/tests/ExpenseTracker.AppHost.Tests/ExpenseTracker.AppHost.Tests.csproj --filter AppHostContractTests`

Expected: FAIL because the identity resources are absent.

- [ ] **Step 3: Add pinned Aspire hosting integrations and resources**

Add `Aspire.Hosting.PostgreSQL`, `Aspire.Hosting.Redis`, and `Aspire.Hosting.Keycloak` at 13.5.4. Configure a stable Keycloak browser port, PostgreSQL-backed Keycloak persistence, the Task 1 realm import, persistent named volumes, resource references, and health-based waits. Keep secrets as Aspire secret parameters.

- [ ] **Step 4: Add the matching Compose topology and platform contract assertions**

Add pinned Keycloak, PostgreSQL, and Redis services with health checks, named volumes, least-exposed ports, realm import, required-secret guards, and matching API/web environment contracts. Do not expose PostgreSQL or Redis publicly by default.

- [ ] **Step 5: Verify both orchestration contracts**

Run: `dotnet test backend/tests/ExpenseTracker.AppHost.Tests/ExpenseTracker.AppHost.Tests.csproj`

Run: `python -m unittest tests.platform.test_contract -v`

Run: `docker compose --env-file .env.example config --quiet`

Expected: all commands PASS; Compose renders without embedding real secrets.

- [ ] **Step 6: Commit local identity orchestration**

```bash
git add backend/src/ExpenseTracker.AppHost backend/tests/ExpenseTracker.AppHost.Tests compose.yaml tests/platform/test_contract.py docs/runbooks/local-platform.md
git commit -m "feat(platform): orchestrate Keycloak Postgres and Redis"
```

### Task 3: API JWT Validation and Stable Current User

**Files:**
- Create: `backend/src/ExpenseTracker.Application/Identity/UserIdentity.cs`
- Create: `backend/src/ExpenseTracker.Application/Abstractions/ICurrentUser.cs`
- Create: `backend/src/ExpenseTracker.Api/Authentication/HttpCurrentUser.cs`
- Create: `backend/src/ExpenseTracker.Api/Authentication/AuthenticationExtensions.cs`
- Create: `backend/tests/ExpenseTracker.IntegrationTests/AuthenticationTests.cs`
- Modify: `backend/src/ExpenseTracker.Api/ExpenseTracker.Api.csproj`
- Modify: `backend/src/ExpenseTracker.Api/Program.cs`
- Modify: `backend/src/ExpenseTracker.Api/appsettings.json`
- Modify: `backend/src/ExpenseTracker.Api/appsettings.Development.json`
- Modify: `backend/tests/ExpenseTracker.IntegrationTests/TestApiFactory.cs`

**Interfaces:**
- Consumes: issuer, realm, and `expense-tracker-api` audience from Tasks 1-2.
- Produces: `public sealed record UserIdentity(string Issuer, string Subject)`; `ICurrentUser.RequireIdentity()` returning `UserIdentity`; authenticated API policy `AuthenticatedUser`.

- [ ] **Step 1: Write failing authentication integration tests**

Add tests for no token, expired token, wrong signature, wrong issuer, wrong audience, and valid token. The first five assert `401`; the valid token asserts success from a test-only protected endpoint and the exact issuer/subject mapping. Generate test JWTs with an isolated test signing key; do not weaken production validation.

- [ ] **Step 2: Run the focused tests and confirm failure**

Run: `dotnet test backend/tests/ExpenseTracker.IntegrationTests/ExpenseTracker.IntegrationTests.csproj --filter AuthenticationTests`

Expected: FAIL because JWT authentication and `ICurrentUser` do not exist.

- [ ] **Step 3: Implement JWT authentication and current-user mapping**

Register JWT bearer authentication with explicit issuer, audience, signature, and lifetime validation. Implement `HttpCurrentUser.RequireIdentity()` to require non-empty `iss` and `sub` claims and return `UserIdentity`; never fall back to email or username. Require HTTPS metadata outside Development.

- [ ] **Step 4: Run authentication and full backend tests**

Run: `dotnet test backend/ExpenseTracker.sln`

Expected: PASS.

- [ ] **Step 5: Commit API authentication**

```bash
git add backend/src/ExpenseTracker.Application backend/src/ExpenseTracker.Api backend/tests/ExpenseTracker.IntegrationTests
git commit -m "feat(api): validate Keycloak access tokens"
```

### Task 4: Idempotent Global Logout Coordinator

**Files:**
- Create: `backend/src/ExpenseTracker.Application/Abstractions/IIdentitySessionRevoker.cs`
- Create: `backend/src/ExpenseTracker.Application/Abstractions/IWebSessionRevoker.cs`
- Create: `backend/src/ExpenseTracker.Application/Identity/GlobalLogoutCoordinator.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Identity/KeycloakSessionRevoker.cs`
- Create: `backend/src/ExpenseTracker.Infrastructure/Identity/RedisWebSessionRevoker.cs`
- Create: `backend/src/ExpenseTracker.Api/Endpoints/AccountSessionEndpoints.cs`
- Create: `backend/tests/ExpenseTracker.IntegrationTests/GlobalLogoutTests.cs`
- Create: `backend/tests/ExpenseTracker.IntegrationTests/GlobalLogoutCoordinatorTests.cs`
- Modify: `backend/src/ExpenseTracker.Infrastructure/ExpenseTracker.Infrastructure.csproj`
- Modify: `backend/src/ExpenseTracker.Infrastructure/DependencyInjection.cs`
- Modify: `backend/src/ExpenseTracker.Api/Program.cs`
- Modify: `frontend/src/lib/api/generated/schema.d.ts`

**Interfaces:**
- Consumes: `ICurrentUser.RequireIdentity()` from Task 3; Keycloak admin and Redis settings from Task 2.
- Produces: `IIdentitySessionRevoker.RevokeAllAsync(UserIdentity, CancellationToken)`; `IWebSessionRevoker.RevokeAllAsync(UserIdentity, CancellationToken)`; `GlobalLogoutCoordinator.RevokeAllAsync(UserIdentity, CancellationToken)`; authenticated `POST /api/account/sessions/revoke-all` returning `204` or retryable `503`.

- [ ] **Step 1: Write failing coordinator and endpoint tests**

Assert Keycloak revocation occurs before Redis deletion, repeated calls are safe, Keycloak failure skips Redis and returns `503`, Redis failure after Keycloak returns `503`, the per-user rate limit rejects more than five attempts per minute with `429`, and the endpoint always derives its target from `ICurrentUser`. Include a request body with an injected `subject` and assert it cannot alter the target.

- [ ] **Step 2: Run focused tests and confirm failure**

Run: `dotnet test backend/tests/ExpenseTracker.IntegrationTests/ExpenseTracker.IntegrationTests.csproj --filter "GlobalLogout"`

Expected: FAIL because the coordinator and endpoint do not exist.

- [ ] **Step 3: Implement the Application coordinator and Infrastructure adapters**

Use a backend-only Keycloak client-credentials grant, never a user-supplied admin token. Delete Redis keys through the shared contract `auth:{realm}:user:{subject}:sessions` and `auth:{realm}:session:{sessionId}`. Treat already-absent Keycloak/Redis sessions as success and emit only correlation IDs plus safe failure categories.

- [ ] **Step 4: Map the protected endpoint and regenerate the API contract**

Require `AuthenticatedUser`, apply a five-per-minute per-user rate-limit policy, add explicit OpenAPI `204`, `401`, `429`, and `503` responses, then run `npm --prefix frontend run api:generate`.

- [ ] **Step 5: Verify backend behavior and generated contract freshness**

Run: `dotnet test backend/ExpenseTracker.sln`

Run: `npm --prefix frontend run api:check`

Expected: PASS.

- [ ] **Step 6: Commit global logout**

```bash
git add backend frontend/src/lib/api/generated/schema.d.ts
git commit -m "feat(auth): revoke all user sessions"
```

### Task 5: Encrypted Redis Web Session Store

**Files:**
- Create: `frontend/src/lib/auth/types.ts`
- Create: `frontend/src/lib/auth/session-crypto.ts`
- Create: `frontend/src/lib/auth/session-store.ts`
- Create: `frontend/src/lib/auth/session-store.test.ts`
- Create: `frontend/src/lib/auth/cookies.ts`
- Create: `frontend/src/lib/auth/cookies.test.ts`
- Modify: `frontend/src/config/server.ts`
- Modify: `frontend/src/config/server.test.ts`
- Modify: `frontend/package.json`
- Modify: `frontend/package-lock.json`

**Interfaces:**
- Consumes: Redis connection and realm settings from Task 2; Redis key contract from Task 4.
- Produces: `AuthSession` containing `version`, `realm`, `issuer`, `subject`, `accessToken`, `refreshToken`, `idToken`, `accessTokenExpiresAt`, `createdAt`, `lastSeenAt`, and `absoluteExpiresAt`; `SessionStore.create(session): Promise<string>`; `SessionStore.read(sessionId): Promise<AuthSession | null>`; `SessionStore.rotate(sessionId, expectedVersion, session): Promise<string>`; `SessionStore.delete(sessionId): Promise<void>`; `SessionStore.deleteAllForUser(realm, subject): Promise<void>`; opaque cookie name `et_session`.

- [ ] **Step 1: Write failing configuration, encryption, expiry, index, and concurrency tests**

Assert missing or malformed Redis/OIDC/encryption settings fail startup validation; stored Redis values do not contain token plaintext; inactivity expires after seven days; absolute expiry is 30 days; rotation replaces the old identifier; user indexes allow complete deletion; and concurrent refresh updates use a compare-and-set/version check so stale writes cannot overwrite fresh tokens.

- [ ] **Step 2: Run focused tests and confirm failure**

Run: `npm --prefix frontend test -- --run src/config/server.test.ts src/lib/auth/session-store.test.ts src/lib/auth/cookies.test.ts`

Expected: FAIL because the auth session modules do not exist.

- [ ] **Step 3: Implement the focused session modules**

Use the official Redis client and AES-256-GCM with a versioned payload and a 32-byte base64 secret. Generate high-entropy opaque session IDs. Configure the cookie as `HttpOnly`, `Secure` outside local HTTP development, `SameSite=Lax`, `Path=/`, with no OAuth data in the cookie.

- [ ] **Step 4: Re-run focused and full frontend tests**

Run: `npm --prefix frontend test`

Expected: PASS.

- [ ] **Step 5: Commit the session store**

```bash
git add frontend/package.json frontend/package-lock.json frontend/src/config frontend/src/lib/auth
git commit -m "feat(web): add encrypted Redis auth sessions"
```

### Task 6: Next.js OIDC BFF Login and Logout

**Files:**
- Create: `frontend/src/lib/auth/oidc.ts`
- Create: `frontend/src/lib/auth/oidc.test.ts`
- Create: `frontend/src/lib/auth/current-session.ts`
- Create: `frontend/src/lib/auth/csrf.ts`
- Create: `frontend/src/lib/auth/csrf.test.ts`
- Create: `frontend/src/app/auth/login/route.ts`
- Create: `frontend/src/app/auth/callback/route.ts`
- Create: `frontend/src/app/auth/logout/route.ts`
- Create: `frontend/src/app/auth/logout-all/route.ts`
- Create: `frontend/src/app/auth/session/route.ts`
- Create: `frontend/src/app/auth/routes.test.ts`
- Modify: `frontend/package.json`
- Modify: `frontend/package-lock.json`

**Interfaces:**
- Consumes: `SessionStore` and cookie helpers from Task 5; generated global-logout API route from Task 4.
- Produces: `LoginTransaction` containing `state`, `nonce`, `codeVerifier`, `createdAt`, and `returnTo`; browser routes `/auth/login`, `/auth/callback`, `/auth/logout`, `/auth/logout-all`, and `/auth/session`; `getValidAccessToken(request: Request, env: NodeJS.ProcessEnv): Promise<string | null>`.

- [ ] **Step 1: Write failing route and protocol tests**

Assert login uses Authorization Code, S256 PKCE, state, and nonce; callback rejects mismatched state/nonce/PKCE without a session; successful callback rotates the cookie; refresh occurs before expiry; refresh failure deletes the session; login initiation rejects more than ten attempts per minute per client IP; logout deletes the current Redis session and completes Keycloak RP-initiated logout; logout-all calls the generated API client then clears the cookie; mutation routes reject cross-origin requests.

- [ ] **Step 2: Run focused tests and confirm failure**

Run: `npm --prefix frontend test -- --run src/lib/auth/oidc.test.ts src/lib/auth/csrf.test.ts src/app/auth/routes.test.ts`

Expected: FAIL because OIDC and route handlers do not exist.

- [ ] **Step 3: Implement server-only OIDC and route handlers**

Use `openid-client`; keep client secret, PKCE verifier, state, nonce, and tokens server-only. Store short-lived login transactions and the ten-per-minute login-start limiter in Redis. Validate exact callback origin and issuer metadata. Make logout and logout-all POST-only and same-origin protected; current-device logout must use Keycloak's end-session endpoint before returning to the signed-out page.

- [ ] **Step 4: Run frontend verification**

Run: `npm --prefix frontend run lint`

Run: `npm --prefix frontend run typecheck`

Run: `npm --prefix frontend test`

Expected: PASS.

- [ ] **Step 5: Commit the web OIDC flow**

```bash
git add frontend
git commit -m "feat(web): add Keycloak BFF authentication"
```

### Task 7: Authenticated BFF Proxy and Web Account UI

**Files:**
- Modify: `frontend/src/lib/api-proxy.ts`
- Modify: `frontend/src/lib/api-proxy.test.ts`
- Create: `frontend/src/components/auth/account-menu.tsx`
- Create: `frontend/src/components/auth/account-menu.test.tsx`
- Modify: `frontend/src/components/shell/app-shell.tsx`
- Modify: `frontend/src/components/shell/app-shell.test.tsx`
- Modify: `frontend/src/app/page.tsx`

**Interfaces:**
- Consumes: `getValidAccessToken` from Task 6 and existing same-origin API proxy.
- Produces: authenticated proxy forwarding with a server-generated `Authorization: Bearer` header; accessible signed-in/signed-out account controls.

- [ ] **Step 1: Write failing proxy security and UI tests**

Assert unauthenticated proxy requests return `401`; inbound `Authorization`, cookie, and identity-spoofing headers are never forwarded; the BFF adds only its validated bearer token; mutating cross-origin requests are rejected; refresh failure returns `401`; and account controls expose login, current-device logout, and logout-all with accessible labels and pending/error states.

- [ ] **Step 2: Run focused tests and confirm failure**

Run: `npm --prefix frontend test -- --run src/lib/api-proxy.test.ts src/components/auth/account-menu.test.tsx src/components/shell/app-shell.test.tsx`

Expected: FAIL for the new authentication expectations.

- [ ] **Step 3: Secure the proxy and add account controls**

Resolve the server-side session before constructing upstream headers. Replace rather than preserve any client-supplied authorization or identity headers. Use POST forms/actions for logout operations and show safe retry guidance without exposing upstream details.

- [ ] **Step 4: Run the complete frontend quality gate**

Run: `npm --prefix frontend run format:check`

Run: `npm --prefix frontend run lint`

Run: `npm --prefix frontend run typecheck`

Run: `npm --prefix frontend test`

Run: `npm --prefix frontend run api:check`

Run: `npm --prefix frontend run build`

Expected: PASS.

- [ ] **Step 5: Commit the authenticated web boundary**

```bash
git add frontend
git commit -m "feat(web): secure API access behind the BFF"
```

### Task 8: Expo Native Authentication Foundation

**Files:**
- Create: `mobile/package.json`
- Create: `mobile/package-lock.json`
- Create: `mobile/app.json`
- Create: `mobile/tsconfig.json`
- Create: `mobile/src/config/auth.ts`
- Create: `mobile/src/auth/types.ts`
- Create: `mobile/src/auth/token-store.ts`
- Create: `mobile/src/auth/auth-session.ts`
- Create: `mobile/src/auth/auth-provider.tsx`
- Create: `mobile/src/auth/auth-session.test.ts`
- Create: `mobile/src/api/client.ts`
- Create: `mobile/src/api/client.test.ts`
- Create: `mobile/app/index.tsx`
- Create: `mobile/AGENTS.md`
- Modify: `README.md`

**Interfaces:**
- Consumes: Keycloak mobile client from Task 1 and `POST /api/account/sessions/revoke-all` from Task 4.
- Produces: `AuthProvider`; `signIn(): Promise<void>`; `signOut(): Promise<void>`; `signOutAll(): Promise<void>`; `getAccessToken(): Promise<string | null>`; `apiFetch(path, init): Promise<Response>` authenticated mobile API wrapper.

- [ ] **Step 1: Scaffold Expo SDK 57 with npm and add auth test seams**

Create a minimal TypeScript Expo app and install Expo-compatible `expo-auth-session`, `expo-web-browser`, and `expo-secure-store` versions through `npx expo install`. Add Vitest or Jest configuration that can replace browser, discovery, and secure-storage adapters without invoking a device during unit tests.

- [ ] **Step 2: Write failing native auth tests**

Assert S256 PKCE and system-browser authorization, exact issuer/client/redirect configuration, mismatched state rejection, no client secret, secure refresh-token persistence, in-memory access-token use, refresh cleanup, bearer API calls, and logout-all calling the API before clearing local credentials.

- [ ] **Step 3: Run mobile tests and confirm failure**

Run: `npm --prefix mobile test`

Expected: FAIL because auth behavior is not implemented.

- [ ] **Step 4: Implement the minimal native authentication boundary**

Use provider discovery from Keycloak, `AuthSession.makeRedirectUri`, Authorization Code with S256 PKCE, and `expo-secure-store`. Never use an embedded WebView or persist a client secret. Return the UI to signed-out state on terminal refresh failure.

- [ ] **Step 5: Verify mobile behavior and static quality**

Run: `npm --prefix mobile run format:check`

Run: `npm --prefix mobile run lint`

Run: `npm --prefix mobile run typecheck`

Run: `npm --prefix mobile test`

Expected: PASS.

- [ ] **Step 6: Commit the native authentication foundation**

```bash
git add mobile README.md
git commit -m "feat(mobile): add Keycloak PKCE authentication"
```

### Task 9: Full-Stack Security Verification and Operating Guide

**Files:**
- Create: `backend/tests/ExpenseTracker.IntegrationTests/KeycloakAuthenticationTests.cs`
- Create: `backend/tests/ExpenseTracker.IntegrationTests/KeycloakFixture.cs`
- Modify: `backend/tests/ExpenseTracker.IntegrationTests/ExpenseTracker.IntegrationTests.csproj`
- Create: `backend/src/ExpenseTracker.Api/Authentication/AuthenticationReadinessHealthCheck.cs`
- Create: `frontend/src/app/health/live/route.ts`
- Create: `frontend/src/app/health/ready/route.ts`
- Create: `frontend/src/app/health/health-routes.test.ts`
- Modify: `frontend/src/lib/server-events.ts`
- Modify: `frontend/src/lib/server-events.test.ts`
- Modify: `backend/src/ExpenseTracker.Api/Program.cs`
- Modify: `backend/src/ExpenseTracker.AppHost/AppHost.cs`
- Modify: `compose.yaml`
- Create: `tests/platform/test_auth_topology.py`
- Modify: `scripts/smoke_local_platform.py`
- Modify: `tests/platform/test_smoke_runner.py`
- Modify: `docs/development.md`
- Modify: `docs/runbooks/local-platform.md`
- Modify: `docs/architecture.md`
- Modify: `README.md`

**Interfaces:**
- Consumes: all earlier tasks.
- Produces: executable full-stack evidence for realm import, real Keycloak JWT validation, persistence, web login/proxy/logout, mobile redirect smoke coverage, and global logout.

- [ ] **Step 1: Add failing topology and real-provider integration tests**

Cover imported realm/client discovery, PostgreSQL-backed identity persistence across a Keycloak restart, valid and invalid real Keycloak tokens, self-registration/password-recovery availability, account disablement invalidating refresh, web login plus protected proxy access, global logout invalidating refresh and Redis sessions, and a mobile deep-link callback smoke path. Keep credentials ephemeral and never print tokens.

- [ ] **Step 2: Run the focused integration suite and confirm the new checks fail**

Run: `python -m unittest tests.platform.test_auth_topology tests.platform.test_smoke_runner -v`

Run: `dotnet test backend/tests/ExpenseTracker.IntegrationTests/ExpenseTracker.IntegrationTests.csproj --filter KeycloakAuthenticationTests`

Expected: FAIL until the smoke runner and disposable identity fixture support the complete topology.

- [ ] **Step 3: Extend the smoke runner and document exact workflows**

Add separate liveness and readiness checks: liveness proves the process loop is responsive; readiness verifies the API's Keycloak metadata path and the web application's Redis/OIDC dependencies. Point Aspire and Compose probes at the matching routes. Record authentication duration and categorized failures through the existing OpenTelemetry/server-event boundaries without token, cookie, credential, email, or raw subject attributes. Add bounded readiness waits, sanitized diagnostics, deterministic cleanup, and explicit failure categories. Document Aspire and Compose startup, development-secret creation, web login, Expo development-build login, logout-all behavior, persistence expectations, and troubleshooting.

- [ ] **Step 4: Run the repository-wide verification gate**

Run: `dotnet format backend/ExpenseTracker.sln --verify-no-changes`

Run: `dotnet build backend/ExpenseTracker.sln`

Run: `dotnet test backend/ExpenseTracker.sln`

Run: `npm --prefix frontend run format:check`

Run: `npm --prefix frontend run lint`

Run: `npm --prefix frontend run typecheck`

Run: `npm --prefix frontend test`

Run: `npm --prefix frontend run api:check`

Run: `npm --prefix frontend run build`

Run: `npm --prefix mobile run format:check`

Run: `npm --prefix mobile run lint`

Run: `npm --prefix mobile run typecheck`

Run: `npm --prefix mobile test`

Run: `python -m unittest discover -s tests -v`

Run: `docker compose --env-file .env.example config --quiet`

Expected: every command PASS.

- [ ] **Step 5: Perform a manual acceptance smoke test**

Start the Aspire topology, create a disposable development user, sign in through web and an Expo development build, call a protected endpoint from both, restart Keycloak and confirm identity persistence, invoke logout-all, confirm Redis sessions are gone, confirm refresh fails on both clients, and confirm no token or credential appears in logs.

- [ ] **Step 6: Commit verification and operating documentation**

```bash
git add backend/tests tests scripts docs README.md
git commit -m "test(auth): verify full authentication topology"
```

### Task 10: Final Review and Pull Request Readiness

**Files:**
- Modify only files required by verified review findings.

**Interfaces:**
- Consumes: completed Tasks 1-9.
- Produces: a clean, review-ready branch; no merge or approval action.

- [ ] **Step 1: Run independent security and architecture review**

Review for token leakage, secret exposure, redirect validation, CSRF, SSRF through issuer configuration, cross-user access, over-privileged Keycloak administration, Redis key consistency across C# and TypeScript, startup ordering, and missing negative tests. Fix only Critical or Important findings and justified low-cost MVP blockers.

- [ ] **Step 2: Re-run every affected verification command**

Expected: all relevant gates PASS after review fixes.

- [ ] **Step 3: Re-fetch and inspect every pull-request review thread and CI check**

Resolve actionable comments by fixing them. Reply with a technically supported explanation when a comment is irrelevant or deliberately deferred. Do not churn on low-priority suggestions that do not protect MVP correctness, security, or maintainability.

- [ ] **Step 4: Hand off to the repository owner only after all gates pass**

Report the final head SHA, CI results, acceptance evidence, review disposition, and confirmation that no actionable thread remains. Assign the pull request to the owner, but do not approve, enable auto-merge, or merge it.
