# Mobile guidance

- Use Expo SDK 57, TypeScript, npm and the committed lockfile. Install native libraries with Expo compatibility tooling.
- Authenticate through the system browser with Authorization Code and S256 PKCE. The public mobile client has no secret.
- Keep access and ID tokens only in memory. Store only refresh credentials in Expo SecureStore with device-only accessibility. Never log credentials or provider bodies.
- Validate discovery and callbacks against the configured issuer and exact registered `expensetracker://auth/callback` URI. Fence asynchronous results after logout; serialize secure-storage writes and coalesce refresh.
- Consume the generated API schema from `frontend/src/lib/api/generated/schema.d.ts` only via type imports and `openapi-fetch`; no runtime web imports.
- Network calls have deadlines, cancellation and manual redirects. API paths and outbound headers must be restricted; mutation retries are explicit user actions.
- Use focused failing tests before implementation. Before handoff run format, lint, types, all tests, Expo validation/export and dependency audits; record device/provider smoke limitations.
