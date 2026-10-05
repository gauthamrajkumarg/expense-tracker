// Synthetic unit-test configuration, never a reusable deployment credential.
export const authEnv = {
  OIDC_ISSUER: "http://localhost:8080/realms/expense-tracker",
  OIDC_DISCOVERY_URL:
    "http://keycloak:8080/realms/expense-tracker/.well-known/openid-configuration",
  OIDC_CLIENT_ID: "expense-tracker-web",
  OIDC_CLIENT_SECRET: "synthetic-test-only-client-secret",
  OIDC_REDIRECT_URI: "http://localhost:3000/auth/callback",
  APP_ORIGIN: "http://localhost:3000",
  REDIS_URL: "redis://:synthetic-test-only-password@redis:6379",
  SESSION_ENCRYPTION_KEY: "ab".repeat(32),
};
