# Authentication operating guide

Use the [local platform runbook](local-platform.md) to configure all eight private parameters and start Aspire, or its matching Compose fallback. PostgreSQL stores Keycloak identities; MongoDB stores expense data; Redis stores encrypted browser sessions. Local development uses Keycloak 26.6.3, PostgreSQL 17.11, Redis 8.2.7 and the committed realm. HTTP endpoints and bootstrap administration are development-only.

## Generate private settings

For a disposable Compose run, this command creates a new ignored `.env` exclusively, with distinct cryptographically random URI-safe credentials and a 32-byte hexadecimal encryption key. It refuses to overwrite an existing file and prints no credentials. On POSIX its permissions are 0600; on Windows keep the checkout under your private user profile and restrict its ACL if other accounts can access it.

```bash
node -e "const fs=require('node:fs'),c=require('node:crypto');const names=['MONGO_ROOT_PASSWORD','KEYCLOAK_DB_PASSWORD','KEYCLOAK_ADMIN_PASSWORD','KEYCLOAK_WEB_CLIENT_SECRET','KEYCLOAK_SESSION_ADMIN_CLIENT_SECRET','REDIS_PASSWORD'];fs.writeFileSync('.env','MONGO_ROOT_USERNAME=local_user\n'+names.map(n=>n+'='+c.randomBytes(24).toString('hex')).join('\n')+'\nSESSION_ENCRYPTION_KEY='+c.randomBytes(32).toString('hex')+'\n',{flag:'wx',mode:0o600});"
```

Aspire uses the same distinct values through its `Parameters:*` user-secrets contract, listed in the platform runbook. Keep the web client secret and encryption key on the web server, session-admin credential on API, and database/Redis credentials on their owning services. Do not print rendered Compose configuration with real settings. The realm contains one passwordless service account and no human seed users. `manage-users` is Keycloak's available administration permission; it is broader than logout, so only the backend coordinator may use it and always derives the user from validated claims.

## Web and native acceptance

Open `http://localhost:3000`, select Sign in and use Keycloak registration or a disposable account created in the development admin console. Use `localhost` consistently: issuer `http://localhost:8080/realms/expense-tracker`, web callback `http://localhost:3000/auth/callback`, signed-out destination `http://localhost:3000/`. Browser JavaScript receives only an authenticated boolean. The `et_session` cookie is opaque, HttpOnly, SameSite=Lax and Secure except HTTP loopback development. Redis values use AES-256-GCM; inactivity expires after seven days and the absolute maximum is 30 days. The shared unidentified-client login limiter allows ten starts per minute per realm; no incoming forwarded address may create a new rate-limit partition.

Build and install the Expo development client as described in [README](../../README.md#native-authentication-development). Expo Go is insufficient. Its exact callback is `expensetracker://auth/callback`; it uses the system browser, S256 PKCE and no client secret. Align the public Keycloak hostname, API issuer, and device-reachable public URLs. An emulator alias alone cannot change the issuer accepted by API. Release configuration requires HTTPS. Access and ID tokens stay in memory; only refresh credentials use device-only SecureStore.

Physical acceptance still requires Android and iOS devices/development builds: verify sign in, callback, cancellation/state mismatch, protected API, refresh, cold-launch SecureStore restoration, current and global logout, credential deletion and retry after an outage. Check VoiceOver/TalkBack, focus, large text, narrow layout and visual contrast. On Android, timeout/logout fences credential results but cannot close Custom Tabs; manually close/return, reject the late result, then verify the next login works after Expo releases its shared lock. On iOS dismissal is best effort; additionally test two concurrent prepared adapters where cancelling a rejected/locked second adapter must not dismiss the first adapter's browser. This shared-prompt ownership edge is an accepted optional review item; application login serialization prevents the ordinary duplicate-button path, but static/unit exports do not establish physical ownership behavior.

## Logout and account lifecycle

Current web logout deletes that Redis record and cookie, then completes a server-side RP-initiated POST with the ID-token hint and exact registered signed-out URI. Tokens never appear in the browser redirect URL. Native logout clears memory/SecureStore and sends the public-client refresh-token logout request. A provider outage can leave remote logout incomplete after local deletion; the fixed error says so. Retry local deletion if the OS reports a SecureStore cleanup failure.

Global logout calls authenticated `POST /api/account/sessions/revoke-all`: Keycloak session revocation precedes atomic deletion of all `auth:expense-tracker:user:{subject}:sessions` members and their `auth:expense-tracker:session:{id}` records. API accepts no caller-selected subject. Temporary failure returns retryable 503 (rate limit 429); the initiating client retains retry credentials until confirmed 204, or clears them on terminal 401. Other mobile clients clear on refresh invalidation. Existing access tokens remain usable until their natural expiry, at most 15 minutes; no denylist/introspection is implemented. Ordinary API bearer authorization does not query Redis.

Disabling an account rejects refresh. Password recovery is enabled but sending mail requires private SMTP setup. For administrative password reset or disablement, explicitly terminate that user's Keycloak sessions and invoke the same user-wide Redis revocation workflow; no automatic Keycloak event-listener bridge is implemented. Do not promise immediate Redis deletion from an external admin change. An issued access token is still bounded by its expiry, and terminal BFF refresh removes its own session. Do not test recovery email against real users.

## Persistence and readiness

Routine `restart keycloak` or Compose/Aspire stop/start preserves PostgreSQL users, credentials and clients. Startup import skips an existing realm. Changing environment secrets or the import file does not rotate an already persisted client: update the local client explicitly and coordinate its server consumers. Redis uses AOF/every-second fsync; abrupt host failure can lose the latest second. Normal `down` retains volumes. Removing volumes intentionally deletes identities, expenses and sessions, so use only a dedicated disposable project or backed-up local data.

| Probe               | Success means                                               | Failure behavior                                                               |
| ------------------- | ----------------------------------------------------------- | ------------------------------------------------------------------------------ |
| API `/alive`        | Process responds                                            | Independent of MongoDB, Redis and Keycloak                                     |
| API `/health`       | MongoDB is a writable, transaction-capable replica set and fresh exact-issuer metadata/JWKS work | 503, no dependency details; auth probe has an overall five-second deadline |
| Web `/health/live`  | Process responds                                            | No external calls or secret requirements                                       |
| Web `/health/ready` | Authenticated Redis PING plus exact OIDC metadata/JWKS work | 503 with only `unavailable`, five-second overall bound; no stale healthy cache |

Aspire uses live/ready probes for each application. Compose's health gate uses readiness, with a longer outer web probe budget than the internal five-second check. No readiness probe obtains user tokens. Each checks only configured public/private authorities and fixed realm paths, refuses redirects, discards bodies/errors, and recovers after restoration. Collector availability never gates readiness. API readiness is independent of Redis.

Authentication telemetry exports only operation, bounded duration and allowlisted success/invalid-credentials/dependency-unavailable categories. Backend bearer validation emits `auth.duration` from `ExpenseTracker.Authentication`. Web protocol operations emit normalized `auth.operation` server events. Tokens, cookies, codes, state, verifier, credentials, email, provider bodies, session IDs and raw subjects are excluded. Next incoming access logging is disabled. Any external proxy/ingress must also redact callback query strings and credential headers; application suppression cannot configure external access logs.

## Automated live checks

Run `python -m unittest tests.platform.test_auth_topology tests.platform.test_provider_credentials tests.platform.test_smoke_runner -v` for static topology and executable transport/control-flow checks. Run full web/mobile suites for negative callback, storage, refresh fencing, origin/header and log privacy cases. These checks do not claim a native browser/device run.

Live helpers keep disposable administrator grants only in memory, honor the returned expiry with a skew, renew before expiry, and reacquire after restart or for cleanup. A definite admin 401 permits one new grant and retry; forbidden, ambiguous network or server failures are not retried. No provider token lifetime is extended to keep the smoke running. Private log scans include every deployment credential and every newly issued OAuth credential; raw values are never printed. Web discovery and JWKS are streaming-bounded to 64 KiB before parsing.

The backend `KeycloakAuthenticationTests` automatically run when Docker engine, Compose and all three pinned identity images are cached. They start only a random `et-auth-*` project with loopback ephemeral ports and disposable credentials; no image pull occurs in the default run. Without prerequisites one test explicitly skips. Force live execution (including image pulls) with `AUTH_LIVE_TESTS=1`; unavailable Docker/startup/cleanup then fails. Python 3.11+ must be executable as `python`, or set `AUTH_TEST_PYTHON` to its executable. From `backend/`:

```bash
AUTH_LIVE_TESTS=1 dotnet test tests/ExpenseTracker.IntegrationTests/ExpenseTracker.IntegrationTests.csproj --filter KeycloakAuthenticationTests
```

In PowerShell set `$env:AUTH_LIVE_TESTS='1'` before the same `dotnet test` command. The .NET test retains the production JWT/JWKS pipeline and tests real signed tokens, wrong issuer/audience/signature, a provider-issued expired token, persistence, readiness outage/recovery, refresh invalidation/account disable and real Redis/backend logout. Only expense-store readiness is substituted. The helper `auth_provider_fixture.py` has a private stdin/stdout credential protocol: never run it interactively, tee its output, or upload it as diagnostics.

For the complete Compose BFF topology, stop normal instances to free 3000/5000/8080 and create disposable private `.env` settings first:

```bash
python scripts/smoke_local_platform.py --project-name expense-tracker-auth-smoke --timeout-seconds 600 --remove-volumes
```

This explicitly starts/builds infrastructure and runs login/protected proxy/short-token refresh/current logout/global logout, cross-user session preservation, Redis cleanup, native deep-link provider callback, refresh invalidation/account disable, identity restart persistence, provider and Redis outage recovery, and private log inspection. It uses manual redirects, bounded HTTP body reads and waits, creates/deletes only disposable users, restores transient realm lifespan changes, and always removes the chosen project. It reports fixed categories without publishing raw service logs. `--platform-only` deliberately skips these auth flows and is not authentication evidence. CI uses the complete mode. Docker absence is a failure for this explicitly requested smoke, not a pass. Native callback protocol success does not install/open a device app.

## Troubleshooting and dependency advisories

Healthy liveness with failed readiness points to a dependency: check MongoDB credentials, provider exact issuer/JWKS and Redis authentication privately. On callback 400 check exact host/registered URI/state/nonce/PKCE; on 503 check provider/store readiness. Preserve the configured public Host at reverse proxies and ignore untrusted forwarded authority; the standalone wildcard listener accepts only its configured port/public Host. Retry 429 explicitly after the indicated interval. Restore dependencies and repeat readiness rather than restarting away a cached failure. Do not paste private URLs, provider responses or fully rendered real-secret configuration into tickets.

Retain the compatible npm lockfiles and unsuppressed audit evidence. Frontend's accepted development-only [braces advisory](https://github.com/advisories/GHSA-vfj7-8cjw-p6xm) has no compatible patch; production audit is clean. Expo host tools retain braces, [node-forge](https://github.com/advisories/GHSA-86w9-cpqp-85rv) and [uuid/xcode](https://github.com/advisories/GHSA-w5hq-g745-h8pq) findings even under omit-dev classification. Verified Android/iOS exports exclude those affected npm modules. Do not feed untrusted nested patterns/certificates/buffers to affected host tools, suppress audits, force-fix, add transitive overrides or downgrade Next/Expo. Monitor upstream compatible releases and rerun audits, tests and both native exports after updates. A source-map reachability check does not certify the build host against malicious inputs.
