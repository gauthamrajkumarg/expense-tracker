import { defineConfig } from "@playwright/test";
import { randomBytes } from "node:crypto";

export default defineConfig({
  testDir: "./e2e",
  fullyParallel: false,
  forbidOnly: Boolean(process.env.CI),
  retries: 0,
  workers: 1,
  timeout: 30_000,
  maxFailures: 12,
  reporter: "list",
  use: {
    baseURL: "http://127.0.0.1:3100",
    browserName: "chromium",
    timezoneId: "UTC",
    serviceWorkers: "block",
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
    video: "off",
  },
  webServer: {
    command: "npm run start",
    url: "http://127.0.0.1:3100/health/live",
    reuseExistingServer: false,
    timeout: 60_000,
    env: {
      PORT: "3100",
      HOSTNAME: "127.0.0.1",
      API_BASE_URL: "http://127.0.0.1:3199",
      OIDC_ISSUER: "http://127.0.0.1:3199/realms/synthetic",
      OIDC_DISCOVERY_URL:
        "http://127.0.0.1:3199/realms/synthetic/.well-known/openid-configuration",
      OIDC_CLIENT_ID: "synthetic-browser",
      OIDC_CLIENT_SECRET: randomBytes(24).toString("hex"),
      OIDC_REDIRECT_URI: "http://127.0.0.1:3100/auth/callback",
      APP_ORIGIN: "http://127.0.0.1:3100",
      REDIS_URL: "redis://127.0.0.1:3198/0",
      SESSION_ENCRYPTION_KEY: randomBytes(32).toString("hex"),
      OTEL_SDK_DISABLED: "true",
    },
  },
});
