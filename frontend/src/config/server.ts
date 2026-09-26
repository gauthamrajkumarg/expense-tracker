export function readServerConfig(env: NodeJS.ProcessEnv): { apiBaseUrl: URL } {
  const value = env.API_BASE_URL?.trim();

  if (!value || !/^https?:\/\//i.test(value)) {
    throw new Error("API_BASE_URL must be an absolute HTTP(S) URL");
  }

  let apiBaseUrl: URL;

  try {
    apiBaseUrl = new URL(value);
  } catch {
    throw new Error("API_BASE_URL must be an absolute HTTP(S) URL");
  }

  if (
    !["http:", "https:"].includes(apiBaseUrl.protocol) ||
    apiBaseUrl.username ||
    apiBaseUrl.password ||
    apiBaseUrl.href.includes("?") ||
    apiBaseUrl.href.includes("#")
  ) {
    throw new Error(
      "API_BASE_URL must not include credentials, query, or fragment",
    );
  }

  apiBaseUrl.pathname = apiBaseUrl.pathname.replace(/\/+$/, "") || "/";

  if (/\/api$/i.test(apiBaseUrl.pathname)) {
    throw new Error(
      "API_BASE_URL must not end in /api; the proxy appends /api to the configured base path",
    );
  }

  return { apiBaseUrl };
}

