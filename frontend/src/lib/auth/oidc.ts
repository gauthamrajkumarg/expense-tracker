import "server-only";
import * as oidc from "openid-client";
import { readAuthConfig, isLocalHttpOrigin } from "../../config/server";
import { publicRequestUrl, safeReturnTo } from "./csrf";
import type { AuthSession } from "./types";
import { logServerEvent } from "../server-events";
import { createPublicKey, type JsonWebKey } from "node:crypto";

export interface LoginTransaction {
  state: string;
  nonce: string;
  codeVerifier: string;
  createdAt: number;
  returnTo: string;
}
export interface OidcClient {
  begin(
    returnTo: string,
    signal?: AbortSignal,
  ): Promise<{ transaction: LoginTransaction; url: URL }>;
  complete(
    request: Request,
    transaction: LoginTransaction,
  ): Promise<AuthSession>;
  refresh(session: AuthSession, signal?: AbortSignal): Promise<AuthSession>;
  logout(session: AuthSession, signal?: AbortSignal): Promise<void>;
}

export class OidcUnavailableError extends Error {
  constructor() {
    super("Authentication failed");
    this.name = "OidcUnavailableError";
  }
}

export class OidcTerminalRefreshError extends Error {
  constructor() {
    super("Authentication failed");
    this.name = "OidcTerminalRefreshError";
  }
}

export function createOidcClient(
  env: Record<string, string | undefined>,
  fetcher: typeof fetch = fetch,
): OidcClient & { ready(signal?: AbortSignal): Promise<void> } {
  const settings = readAuthConfig(env);
  const issuer = settings.issuer.href;
  const endpoint = (suffix: string) =>
    `${issuer}/protocol/openid-connect/${suffix}`;
  const privateEndpoint = (suffix: string) =>
    new URL(new URL(endpoint(suffix)).pathname, settings.discoveryUrl.origin)
      .href;
  const endpoints = new Set(
    ["auth", "token", "certs", "logout"].flatMap((suffix) => [
      endpoint(suffix),
      privateEndpoint(suffix),
    ]),
  );

  async function operation<T>(
    name: "login" | "callback" | "refresh" | "logout" | "readiness",
    signal: AbortSignal | undefined,
    work: (config: oidc.Configuration, transport: typeof fetch) => Promise<T>,
  ): Promise<T> {
    let providerUnavailable = false;
    const started = performance.now();
    let category: "success" | "invalid_credentials" | "dependency_unavailable" =
      "success";
    try {
      const deadline = AbortSignal.timeout(5_000);
      const cancellation = new AbortController();
      const operationSignal = AbortSignal.any([
        deadline,
        cancellation.signal,
        ...(signal ? [signal] : []),
      ]);
      operationSignal.throwIfAborted();
      const transport: typeof fetch = async (input, init = {}) => {
        const url = new URL(
          input instanceof Request ? input.url : String(input),
        );
        const discovery = url.href === settings.discoveryUrl.href;
        if (!discovery && !endpoints.has(url.href))
          throw new Error("Invalid provider endpoint");
        // Keycloak advertises its public issuer. Compose reaches the same realm
        // through the explicitly configured private discovery authority instead.
        const target = discovery
          ? url
          : new URL(url.pathname, settings.discoveryUrl.origin);
        const response = await fetcher(target, {
          ...init,
          redirect: "manual",
          cache: "no-store",
          signal: init.signal
            ? AbortSignal.any([operationSignal, init.signal])
            : operationSignal,
        }).catch(() => {
          providerUnavailable = true;
          throw new OidcUnavailableError();
        });
        if (
          response.status === 408 ||
          response.status === 429 ||
          response.status >= 500
        ) {
          providerUnavailable = true;
          void response.body?.cancel().catch(() => {});
          throw new OidcUnavailableError();
        }
        // Only RP logout may return a redirect, and it must be the registered
        // signed-out destination. No provider response body is returned/logged.
        if (
          response.status >= 300 &&
          response.status < 400 &&
          ![endpoint("logout"), privateEndpoint("logout")].includes(url.href)
        ) {
          await response.body?.cancel();
          throw new Error("Invalid provider response");
        }
        if (discovery) {
          // Never let the dependency's unbounded response.json() consume the
          // provider stream. Header hints do not replace the streaming limit.
          const limit = 65_536;
          if (
            response.status !== 200 ||
            Number(response.headers.get("content-length")) > limit
          ) {
            cancellation.abort();
            void response.body?.cancel().catch(() => {});
            throw new Error("Invalid provider metadata");
          }
          const reader = response.body?.getReader();
          if (!reader) throw new Error("Invalid provider metadata");
          const chunks: Uint8Array[] = [];
          let size = 0;
          try {
            for (;;) {
              operationSignal.throwIfAborted();
              const { value, done } = await reader.read();
              if (done) break;
              size += value.byteLength;
              if (size > limit) throw new Error("Invalid provider metadata");
              chunks.push(value);
            }
            return new Response(Buffer.concat(chunks), {
              status: response.status,
              statusText: response.statusText,
              headers: response.headers,
            });
          } catch {
            cancellation.abort();
            throw new Error("Invalid provider metadata");
          } finally {
            void reader.cancel().catch(() => {});
            reader.releaseLock();
          }
        }
        return response;
      };
      const config = await oidc.discovery(
        settings.discoveryUrl,
        settings.clientId,
        { id_token_signed_response_alg: "RS256" },
        oidc.ClientSecretBasic(settings.clientSecret),
        {
          timeout: 5,
          [oidc.customFetch]: (url, init) =>
            transport(url, {
              ...init,
              body:
                init.body instanceof Uint8Array
                  ? new Uint8Array(init.body)
                  : init.body,
            }),
          execute: [
            oidc.enableNonRepudiationChecks,
            ...(isLocalHttpOrigin(settings.appOrigin)
              ? [oidc.allowInsecureRequests]
              : []),
          ],
        },
      );
      const metadata = config.serverMetadata();
      if (
        metadata.issuer !== issuer ||
        metadata.authorization_endpoint !== endpoint("auth") ||
        ![endpoint("token"), privateEndpoint("token")].includes(
          metadata.token_endpoint ?? "",
        ) ||
        ![endpoint("certs"), privateEndpoint("certs")].includes(
          metadata.jwks_uri ?? "",
        ) ||
        ![endpoint("logout"), privateEndpoint("logout")].includes(
          metadata.end_session_endpoint ?? "",
        )
      )
        throw new Error("Invalid provider metadata");
      return await work(config, transport);
    } catch (error) {
      const terminalRefresh =
        name === "refresh" &&
        error instanceof oidc.ResponseBodyError &&
        error.error === "invalid_grant";
      category =
        providerUnavailable ||
        error instanceof OidcUnavailableError ||
        (name === "refresh" && !terminalRefresh)
          ? "dependency_unavailable"
          : "invalid_credentials";
      // Never retain dependency causes: they may contain credentials/response bodies.
      if (terminalRefresh) throw new OidcTerminalRefreshError();
      if (providerUnavailable || error instanceof OidcUnavailableError)
        throw new OidcUnavailableError();
      if (name === "refresh") throw new OidcUnavailableError();
      throw new Error("Authentication failed");
    } finally {
      logServerEvent({
        type: "auth.operation",
        operation: name,
        category,
        durationMs: performance.now() - started,
      });
    }
  }
  function tokenSession(
    tokens: oidc.TokenEndpointResponse & oidc.TokenEndpointResponseHelpers,
    previous?: AuthSession,
  ): AuthSession {
    const claims = tokens.claims();
    const now = Date.now();
    if (
      !tokens.access_token ||
      tokens.token_type.toLowerCase() !== "bearer" ||
      !Number.isFinite(tokens.expires_in) ||
      tokens.expires_in! <= 0 ||
      tokens.expires_in! > 900 ||
      (!previous &&
        (!claims?.sub?.trim() || !tokens.refresh_token || !tokens.id_token)) ||
      (claims &&
        (claims.iss !== issuer ||
          claims.sub !== (previous?.subject ?? claims.sub)))
    )
      throw new Error("Invalid tokens");
    return {
      version: previous?.version ?? 1,
      realm: settings.realm,
      issuer,
      subject: previous?.subject ?? claims!.sub,
      accessToken: tokens.access_token,
      refreshToken: tokens.refresh_token ?? previous!.refreshToken,
      idToken: tokens.id_token ?? previous!.idToken,
      accessTokenExpiresAt: now + tokens.expires_in! * 1000,
      createdAt: previous?.createdAt ?? now,
      lastSeenAt: previous?.lastSeenAt ?? now,
      absoluteExpiresAt: previous?.absoluteExpiresAt ?? now + 30 * 86_400_000,
    };
  }
  return {
    ready: (signal) =>
      operation("readiness", signal, async (_config, transport) => {
        const response = await transport(endpoint("certs"));
        if (response.status !== 200) throw new Error("Invalid keys");
        const reader = response.body?.getReader();
        if (!reader) throw new Error("Invalid keys");
        const chunks: Uint8Array[] = [];
        let size = 0;
        try {
          for (;;) {
            const { value, done } = await reader.read();
            if (done) break;
            size += value.byteLength;
            if (size > 65_536) throw new Error("Invalid keys");
            chunks.push(value);
          }
        } finally {
          await reader.cancel().catch(() => {});
        }
        const keys = JSON.parse(Buffer.concat(chunks).toString("utf8")) as {
          keys?: JsonWebKey[];
        };
        if (
          !Array.isArray(keys.keys) ||
          !keys.keys.some((key) => {
            try {
              return (
                key.kty === "RSA" &&
                (!key.use || key.use === "sig") &&
                createPublicKey({ key, format: "jwk" }).asymmetricKeyType ===
                  "rsa"
              );
            } catch {
              return false;
            }
          })
        )
          throw new Error("Invalid keys");
      }),
    begin: (returnTo, signal) =>
      operation("login", signal, async (config) => {
        const transaction: LoginTransaction = {
          state: oidc.randomState(),
          nonce: oidc.randomNonce(),
          codeVerifier: oidc.randomPKCECodeVerifier(),
          createdAt: Date.now(),
          returnTo: safeReturnTo(returnTo),
        };
        const url = oidc.buildAuthorizationUrl(config, {
          scope: "openid",
          response_type: "code",
          response_mode: "query",
          redirect_uri: settings.redirectUri.href,
          state: transaction.state,
          nonce: transaction.nonce,
          code_challenge: await oidc.calculatePKCECodeChallenge(
            transaction.codeVerifier,
          ),
          code_challenge_method: "S256",
        });
        return { transaction, url };
      }),
    complete: (request, transaction) =>
      operation("callback", request.signal, async (config) => {
        const url = publicRequestUrl(request, settings.appOrigin.href, env);
        if (
          request.method !== "GET" ||
          !url ||
          `${url.origin}${url.pathname}` !== settings.redirectUri.href ||
          url.hash ||
          transaction.createdAt > Date.now() ||
          Date.now() - transaction.createdAt >= 300_000 ||
          !transaction.state ||
          !transaction.nonce ||
          !transaction.codeVerifier
        )
          throw new Error("Invalid callback");
        for (const name of [
          "code",
          "state",
          "iss",
          "error",
          "error_description",
        ]) {
          if (url.searchParams.getAll(name).length > 1)
            throw new Error("Invalid callback");
        }
        if (
          url.searchParams.get("state") !== transaction.state ||
          url.searchParams.has("error")
        )
          throw new Error("Invalid callback");
        const tokens = await oidc.authorizationCodeGrant(config, url, {
          pkceCodeVerifier: transaction.codeVerifier,
          expectedState: transaction.state,
          expectedNonce: transaction.nonce,
          idTokenExpected: true,
        });
        return tokenSession(tokens);
      }),
    refresh: (session, signal) =>
      operation("refresh", signal, async (config) => {
        if (session.issuer !== issuer || session.realm !== settings.realm)
          throw new Error("Invalid identity");
        return tokenSession(
          await oidc.refreshTokenGrant(config, session.refreshToken),
          session,
        );
      }),
    logout: (session, signal) =>
      operation("logout", signal, async (config, transport) => {
        if (session.issuer !== issuer || session.realm !== settings.realm)
          throw new Error("Invalid identity");
        const url = oidc.buildEndSessionUrl(config);
        url.search = "";
        const response = await transport(url, {
          method: "POST",
          headers: { "content-type": "application/x-www-form-urlencoded" },
          body: new URLSearchParams({
            id_token_hint: session.idToken,
            client_id: settings.clientId,
            post_logout_redirect_uri: settings.appOrigin.href,
          }),
        });
        const success =
          response.status === 204 ||
          ((response.status === 302 || response.status === 303) &&
            response.headers.get("location") === settings.appOrigin.href);
        await response.body?.cancel();
        if (!success) throw new Error("Provider logout failed");
      }),
  };
}
