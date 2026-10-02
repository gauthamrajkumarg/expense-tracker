/** @param {NodeJS.ProcessEnv} env */
export function readServerConfig(env) {
  const value = env.API_BASE_URL?.trim();
  if (!value || !/^https?:\/\//i.test(value)) {
    throw new Error("API_BASE_URL must be an absolute HTTP(S) URL");
  }

  let apiBaseUrl;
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

/** @param {URL} url */
export function isLocalHttpOrigin(url) {
  return (
    url.protocol === "http:" &&
    ["localhost", "127.0.0.1", "[::1]"].includes(url.hostname)
  );
}

/** @param {Record<string, string | undefined>} env */
export function readAuthConfig(env) {
  /** @param {string} name */
  const required = (name) => {
    const value = env[name]?.trim();
    if (!value || value === "__SET_IN_IGNORED_DOT_ENV__")
      throw new Error(`${name} is required`);
    return value;
  };
  /** @param {string} name */
  const httpUrl = (name) => {
    const value = required(name);
    let url;
    try {
      url = new URL(value);
    } catch {
      throw new Error(`${name} must be an absolute HTTP(S) URL`);
    }
    if (
      !/^https?:\/\//i.test(value) ||
      !["http:", "https:"].includes(url.protocol) ||
      url.username ||
      url.password ||
      url.href.includes("?") ||
      url.href.includes("#")
    ) {
      throw new Error(
        `${name} must be a credential-free HTTP(S) URL without query or fragment`,
      );
    }
    return url;
  };
  const issuer = httpUrl("OIDC_ISSUER");
  const realm = /\/realms\/([\w-]+)$/.exec(issuer.pathname)?.[1];
  if (!realm) throw new Error("OIDC_ISSUER must identify a Keycloak realm");
  const discoveryUrl = httpUrl("OIDC_DISCOVERY_URL");
  const clientId = required("OIDC_CLIENT_ID");
  const clientSecret = required("OIDC_CLIENT_SECRET");
  const redirectUri = httpUrl("OIDC_REDIRECT_URI");
  const appOrigin = httpUrl("APP_ORIGIN");
  if (appOrigin.pathname !== "/")
    throw new Error("APP_ORIGIN must contain only an origin");
  if (appOrigin.protocol !== "https:" && !isLocalHttpOrigin(appOrigin))
    throw new Error("APP_ORIGIN requires HTTPS outside local HTTP development");
  if (issuer.protocol !== "https:" && !isLocalHttpOrigin(issuer))
    throw new Error(
      "OIDC_ISSUER requires HTTPS outside local HTTP development",
    );
  if (
    redirectUri.origin !== appOrigin.origin ||
    redirectUri.pathname !== "/auth/callback"
  )
    throw new Error("OIDC_REDIRECT_URI must match APP_ORIGIN/auth/callback");
  if (!isLocalHttpOrigin(appOrigin) && discoveryUrl.protocol !== "https:")
    throw new Error(
      "OIDC_DISCOVERY_URL requires HTTPS outside local HTTP development",
    );
  const redisUrl = required("REDIS_URL");
  let redis;
  try {
    redis = new URL(redisUrl);
  } catch {
    throw new Error("REDIS_URL must be an absolute Redis URL");
  }
  // Both runtimes must share the default database used by Task 4's revoker.
  if (
    !/^rediss?:\/\//i.test(redisUrl) ||
    !["redis:", "rediss:"].includes(redis.protocol) ||
    !redis.hostname ||
    !["", "/", "/0"].includes(redis.pathname) ||
    redis.href.includes("?") ||
    redis.href.includes("#")
  )
    throw new Error(
      "REDIS_URL must use redis(s) with database zero and no query or fragment",
    );
  const encryptionKey = required("SESSION_ENCRYPTION_KEY");
  if (!/^[a-f\d]{64}$/i.test(encryptionKey))
    throw new Error(
      "SESSION_ENCRYPTION_KEY must contain exactly 64 hexadecimal characters",
    );
  return {
    realm,
    issuer,
    discoveryUrl,
    clientId,
    clientSecret,
    redirectUri,
    appOrigin,
    redisUrl,
    encryptionKey,
  };
}
