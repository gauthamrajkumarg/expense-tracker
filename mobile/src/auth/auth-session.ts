import type { AuthConfig } from "../config/auth";
import type {
  AuthDependencies,
  AuthSession,
  AuthSnapshot,
  BrowserRequest,
  Discovery,
} from "./types";
import {
  bounded,
  readJson,
  SafeRequestError,
  validCredential,
} from "../network";
import { createApiClient } from "../api/client";

class TerminalRefreshError extends Error {}
export class LocalCleanupError extends Error {
  constructor() {
    super("Local sign out could not be confirmed. Retry account check.");
  }
}

export function createAuthSession(
  config: AuthConfig,
  dependencies: AuthDependencies,
): AuthSession {
  const { storage, browser, network, now } = dependencies;
  let access: string | null = null;
  let refresh: string | null = null;
  let idToken: string | null = null;
  let expiresAt = 0;
  let epoch = 0;
  let snapshot: AuthSnapshot = { signedIn: false, ready: false };
  let discovery: Discovery | null = null;
  let refreshFlight: Promise<string | null> | null = null;
  let initializeFlight: Promise<void> | null = null;
  let loginPending = false;
  let deletionPending = false;
  let storageQueue: Promise<unknown> = Promise.resolve();
  const listeners = new Set<() => void>();
  const controllers = new Set<AbortController>();
  function publish(ready = true) {
    snapshot = { signedIn: !!refresh, ready };
    for (const listener of listeners) listener();
  }
  function enqueue<T>(operation: () => Promise<T>): Promise<T> {
    const next = storageQueue.catch(() => undefined).then(operation);
    storageQueue = next;
    return next;
  }
  async function clear() {
    epoch++;
    access = refresh = idToken = null;
    expiresAt = 0;
    refreshFlight = null;
    for (const controller of controllers) controller.abort();
    deletionPending = true;
    publish();
    await enqueue(() => storage.remove());
    deletionPending = false;
  }
  async function transport<T>(
    operation: (signal: AbortSignal) => Promise<T>,
  ): Promise<T> {
    const controller = new AbortController();
    controllers.add(controller);
    try {
      return await bounded(operation, config.timeoutMs, controller.signal);
    } finally {
      controllers.delete(controller);
    }
  }
  async function discover(): Promise<Discovery> {
    if (discovery) return discovery;
    const value = await transport(async (signal) => {
      const response = await network(
        `${config.issuer}/.well-known/openid-configuration`,
        { signal, redirect: "manual", credentials: "omit" },
      );
      if (response.status !== 200) throw new SafeRequestError();
      return readJson(response);
    });
    const root = `${config.issuer}/protocol/openid-connect`;
    if (
      value.issuer !== config.issuer ||
      value.authorization_endpoint !== `${root}/auth` ||
      value.token_endpoint !== `${root}/token` ||
      value.end_session_endpoint !== `${root}/logout` ||
      !Array.isArray(value.code_challenge_methods_supported) ||
      !value.code_challenge_methods_supported.includes("S256")
    )
      throw new SafeRequestError();
    return (discovery = {
      authorizationEndpoint: `${root}/auth`,
      tokenEndpoint: `${root}/token`,
      endSessionEndpoint: `${root}/logout`,
    });
  }
  async function exchange(
    endpoint: string,
    body: URLSearchParams,
    refreshing: boolean,
  ) {
    return transport(async (signal) => {
      const response = await network(endpoint, {
        method: "POST",
        headers: { "content-type": "application/x-www-form-urlencoded" },
        body: body.toString(),
        signal,
        redirect: "manual",
        credentials: "omit",
      });
      if (response.status !== 200) {
        if (refreshing && response.status === 401)
          throw new TerminalRefreshError();
        if (refreshing && response.status === 400) {
          const value = await readJson(response);
          if (value.error === "invalid_grant") throw new TerminalRefreshError();
        }
        throw new SafeRequestError();
      }
      let value: Record<string, unknown>;
      try {
        value = await readJson(response);
      } catch {
        if (refreshing) throw new TerminalRefreshError();
        throw new SafeRequestError();
      }
      if (
        !validCredential(value.access_token) ||
        !validCredential(value.refresh_token) ||
        (value.id_token !== undefined && !validCredential(value.id_token)) ||
        value.token_type !== "Bearer" ||
        typeof value.expires_in !== "number" ||
        !Number.isFinite(value.expires_in) ||
        value.expires_in <= 30 ||
        value.expires_in > 900
      )
        throw refreshing ? new TerminalRefreshError() : new SafeRequestError();
      return {
        access: value.access_token,
        refresh: value.refresh_token,
        id: typeof value.id_token === "string" ? value.id_token : null,
        expires: now() + value.expires_in * 1000,
      };
    });
  }
  async function accept(
    value: Awaited<ReturnType<typeof exchange>>,
    generation: number,
  ): Promise<string | null> {
    if (epoch !== generation) return null;
    await enqueue(async () => {
      if (epoch === generation) await storage.set(value.refresh);
    });
    if (epoch !== generation) return null;
    // A fenced successful write replaces the credential whose deletion failed.
    deletionPending = false;
    access = value.access;
    refresh = value.refresh;
    idToken = value.id ?? idToken;
    expiresAt = value.expires;
    publish();
    return access;
  }
  async function getAccessToken(): Promise<string | null> {
    if (!refresh) return null;
    if (access && expiresAt - 30000 > now()) return access;
    if (refreshFlight) return refreshFlight;
    const generation = epoch;
    const credential = refresh;
    const flight = (async () => {
      try {
        const metadata = await discover();
        if (epoch !== generation) return null;
        const value = await exchange(
          metadata.tokenEndpoint,
          new URLSearchParams({
            grant_type: "refresh_token",
            client_id: config.clientId,
            refresh_token: credential,
          }),
          true,
        );
        return await accept(value, generation);
      } catch (error) {
        if (epoch !== generation) return null;
        if (error instanceof TerminalRefreshError) {
          try {
            await clear();
          } catch {
            throw new Error(
              "Authentication is temporarily unavailable. Try again.",
            );
          }
          return null;
        }
        throw new Error(
          "Authentication is temporarily unavailable. Try again.",
        );
      }
    })();
    refreshFlight = flight;
    try {
      return await flight;
    } finally {
      if (refreshFlight === flight) refreshFlight = null;
    }
  }
  const api = createApiClient(
    config,
    getAccessToken,
    network,
    async (token) => {
      if (token && token === access) await clear();
    },
  );
  return {
    getSnapshot: () => snapshot,
    subscribe: (listener) => {
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
      };
    },
    getAccessToken,
    async apiFetch(path, init = {}) {
      const generation = epoch;
      const controller = new AbortController();
      controllers.add(controller);
      const cancel = () => controller.abort();
      init.signal?.addEventListener("abort", cancel, { once: true });
      if (init.signal?.aborted) cancel();
      try {
        const response = await api.apiFetch(path, {
          ...init,
          signal: controller.signal,
        });
        if (generation !== epoch) throw new SafeRequestError();
        return response;
      } finally {
        controllers.delete(controller);
        init.signal?.removeEventListener("abort", cancel);
      }
    },
    initialize() {
      if (initializeFlight) return initializeFlight;
      const generation = epoch;
      initializeFlight = Promise.resolve().then(async () => {
        try {
          if (deletionPending) {
            await clear();
            return;
          }
          const stored = await enqueue(() => storage.get());
          if (epoch !== generation) return;
          if (stored !== null && !validCredential(stored)) {
            await clear();
            return;
          }
          refresh = stored;
          publish();
          if (refresh) await getAccessToken();
        } catch {
          throw new Error(
            "Authentication is temporarily unavailable. Try again.",
          );
        } finally {
          publish();
          initializeFlight = null;
        }
      });
      return initializeFlight;
    },
    async signIn() {
      if (loginPending) throw new Error("Sign in could not be completed.");
      loginPending = true;
      const generation = ++epoch;
      try {
        const metadata = await discover();
        if (epoch !== generation) throw new SafeRequestError();
        const controller = new AbortController();
        controllers.add(controller);
        let prepared: BrowserRequest | undefined;
        let outcome: {
          request: BrowserRequest;
          codeVerifier: string;
          result: Awaited<ReturnType<BrowserRequest["prompt"]>>;
        };
        try {
          outcome = await bounded(
            async (signal) => {
              if (epoch !== generation || signal.aborted)
                throw new SafeRequestError();
              const request = (prepared = await browser.createRequest(
                {
                  clientId: config.clientId,
                  redirectUri: config.redirectUri,
                  responseType: "code",
                  usePKCE: true,
                  codeChallengeMethod: "S256",
                  scopes: ["openid"],
                },
                metadata,
              ));
              try {
                if (epoch !== generation || signal.aborted)
                  throw new SafeRequestError();
                if (
                  !request.state ||
                  !request.codeVerifier ||
                  request.codeVerifier.length < 43 ||
                  request.codeVerifier.length > 128 ||
                  !/^[A-Za-z0-9._~-]+$/.test(request.codeVerifier) ||
                  request.codeChallengeMethod !== "S256" ||
                  !request.codeChallenge
                )
                  throw new SafeRequestError();
                // No asynchronous preparation may occur between this fence and launch.
                if (epoch !== generation || signal.aborted)
                  throw new SafeRequestError();
                return {
                  request,
                  codeVerifier: request.codeVerifier,
                  result: await request.prompt(),
                };
              } finally {
                // Also discard preparation that finishes after the deadline/logout.
                request.cancel();
              }
            },
            config.browserTimeoutMs,
            controller.signal,
          );
        } finally {
          controllers.delete(controller);
          prepared?.cancel();
        }
        const { request, result, codeVerifier } = outcome;
        if (epoch !== generation || result.type !== "success" || !result.url)
          throw new SafeRequestError();
        const url = new URL(result.url);
        if (
          url.origin !== new URL(config.redirectUri).origin ||
          `${url.protocol}//${url.host}${url.pathname}` !==
            config.redirectUri ||
          url.hash ||
          url.username ||
          url.password
        )
          throw new SafeRequestError();
        const allowed = new Set(["code", "state", "session_state", "iss"]);
        for (const key of url.searchParams.keys())
          if (!allowed.has(key) || url.searchParams.getAll(key).length !== 1)
            throw new SafeRequestError();
        const code = url.searchParams.get("code");
        if (
          url.searchParams.get("state") !== request.state ||
          !code ||
          code.length > 4096 ||
          (url.searchParams.has("iss") &&
            url.searchParams.get("iss") !== config.issuer)
        )
          throw new SafeRequestError();
        const value = await exchange(
          metadata.tokenEndpoint,
          new URLSearchParams({
            grant_type: "authorization_code",
            client_id: config.clientId,
            redirect_uri: config.redirectUri,
            code,
            code_verifier: codeVerifier,
          }),
          false,
        );
        if (!(await accept(value, generation))) throw new SafeRequestError();
      } catch {
        throw new Error("Sign in could not be completed.");
      } finally {
        loginPending = false;
        publish();
      }
    },
    async signOut() {
      const logoutId = idToken;
      const logoutRefresh = refresh;
      // Fence before any asynchronous work. Storage deletion runs after any
      // already-started write, preventing a late write from restoring a token.
      let failed = false;
      let localFailed = false;
      try {
        await clear();
      } catch {
        localFailed = true;
      }
      try {
        if (logoutRefresh) {
          const metadata = await discover();
          await transport(async (signal) => {
            const body = new URLSearchParams({
              client_id: config.clientId,
              refresh_token: logoutRefresh,
            });
            if (logoutId) body.set("id_token_hint", logoutId);
            const response = await network(metadata.endSessionEndpoint, {
              method: "POST",
              headers: { "content-type": "application/x-www-form-urlencoded" },
              body: body.toString(),
              signal,
              credentials: "omit",
              redirect: "manual",
            });
            if (response.status !== 204) throw new SafeRequestError();
          });
        }
      } catch {
        failed = true;
      }
      if (localFailed) throw new LocalCleanupError();
      if (failed)
        throw new Error(
          "Signed out on this device. Provider sign out could not be confirmed.",
        );
    },
    async signOutAll() {
      const generation = epoch;
      try {
        const result = await api.revokeAll();
        if (result.response.status !== 204) throw new SafeRequestError();
        if (generation === epoch) await clear();
      } catch {
        throw new Error(
          "All-device sign out could not be completed. Try again.",
        );
      }
    },
  };
}
