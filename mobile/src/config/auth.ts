export interface AuthConfig {
  issuer: string;
  apiBaseUrl: string;
  clientId: "expense-tracker-mobile";
  redirectUri: "expensetracker://auth/callback";
  timeoutMs: number;
  browserTimeoutMs: number;
}

export function createAuthConfig(
  env: Record<string, string | undefined>,
  development: boolean,
): AuthConfig {
  try {
    const issuer =
      env.EXPO_PUBLIC_OIDC_ISSUER ??
      (development ? "http://localhost:8080/realms/expense-tracker" : "");
    const apiBaseUrl =
      env.EXPO_PUBLIC_API_BASE_URL ??
      (development ? "http://localhost:5000" : "");
    for (const [value, path] of [
      [issuer, "/realms/expense-tracker"],
      [apiBaseUrl, ""],
    ]) {
      const url = new URL(value);
      if (
        url.username ||
        url.password ||
        url.search ||
        url.hash ||
        !url.hostname ||
        (url.protocol !== "https:" &&
          !(development && url.protocol === "http:")) ||
        url.pathname !== (path || "/") ||
        value !== url.origin + path
      )
        throw new Error();
    }
    return {
      issuer,
      apiBaseUrl,
      clientId: "expense-tracker-mobile",
      redirectUri: "expensetracker://auth/callback",
      timeoutMs: 10000,
      browserTimeoutMs: 120000,
    };
  } catch {
    throw new Error("Authentication configuration is unavailable.");
  }
}
