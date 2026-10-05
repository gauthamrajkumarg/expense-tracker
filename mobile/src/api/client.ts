import createClient from "openapi-fetch";
import type { paths } from "../../../frontend/src/lib/api/generated/schema";
import type { AuthConfig } from "../config/auth";
import { bounded, SafeRequestError, validCredential } from "../network";

export function createApiClient(
  config: AuthConfig,
  getAccessToken: () => Promise<string | null>,
  network: typeof fetch = fetch,
  onUnauthorized: (token: string | null) => Promise<void> = async () => {},
) {
  async function apiFetch(
    path: string,
    init: RequestInit = {},
  ): Promise<Response> {
    let token: string | null = null;
    try {
      // No queries are needed by the committed foundation contract. Future
      // endpoints must add an explicit typed query allowlist here.
      if (!/^\/api\/[A-Za-z0-9_-]+(?:\/[A-Za-z0-9_-]+)*$/.test(path))
        throw new SafeRequestError();
      token = await getAccessToken();
      if (!validCredential(token)) throw new SafeRequestError(401);
      const headers = new Headers();
      const callerHeaders = new Headers(init.headers);
      for (const name of ["accept", "content-type", "if-none-match"]) {
        const value = callerHeaders.get(name);
        if (value !== null) headers.set(name, value);
      }
      headers.set("authorization", `Bearer ${token}`);
      const response = await bounded(
        async (signal) => {
          const request = new Request(config.apiBaseUrl + path, {
            ...init,
            headers,
            credentials: "omit",
            redirect: "manual",
            signal,
          });
          const result = await network(request);
          if (result.status < 200 || result.status >= 300) {
            await result.body?.cancel();
            throw new SafeRequestError(result.status);
          }
          const bytes = await result.arrayBuffer();
          if (bytes.byteLength > 1024 * 1024) throw new SafeRequestError();
          const safeHeaders = new Headers();
          const contentType = result.headers.get("content-type");
          if (contentType?.startsWith("application/json"))
            safeHeaders.set("content-type", "application/json");
          return new Response(
            [204, 205].includes(result.status) ? null : bytes,
            { status: result.status, headers: safeHeaders },
          );
        },
        config.timeoutMs,
        init.signal,
      );
      return response;
    } catch (error) {
      const status = error instanceof SafeRequestError ? error.status : 0;
      if (status === 401) {
        try {
          await onUnauthorized(token);
        } catch {
          /* Memory is fenced; credential deletion can be retried. */
        }
      }
      throw new SafeRequestError(status);
    }
  }
  const typed = createClient<paths>({
    baseUrl: config.apiBaseUrl,
    fetch: async (request) => {
      const path = request.url.slice(config.apiBaseUrl.length);
      return apiFetch(path, {
        method: request.method,
        headers: request.headers,
        signal: request.signal,
      });
    },
  });
  return {
    apiFetch,
    revokeAll: () => typed.POST("/api/account/sessions/revoke-all"),
  };
}
