import "server-only";
import { setTimeout as delay } from "node:timers/promises";
import { NextResponse } from "next/server";
import { readAuthConfig } from "../../config/server";
import {
  readSessionCookie,
  sessionCookie,
  clearSessionCookie,
} from "./cookies";
import { SessionConflictError } from "./session-store";
import { getAuthServices } from "./runtime";
import type { AuthSession, SessionStore } from "./types";
import { OidcTerminalRefreshError, type OidcClient } from "./oidc";

const RENEW_BEFORE = 60_000;
interface CurrentSession {
  id: string | null;
  session: AuthSession | null;
}
const cookieDecisions = new WeakMap<Request, string | null>();
const unavailableRequests = new WeakSet<Request>();
const refreshing = new WeakMap<
  SessionStore,
  Map<string, Promise<AuthSession | null>>
>();

export async function resolveCurrentSession(
  request: Request,
  env: Record<string, string | undefined>,
  services: { sessions: SessionStore; oidc: OidcClient },
): Promise<CurrentSession> {
  const config = readAuthConfig(env);
  const id = readSessionCookie(request);
  if (!id) {
    if (request.headers.get("cookie")?.includes("et_session="))
      cookieDecisions.set(request, null);
    return { id: null, session: null };
  }
  const { sessions, oidc } = services;
  // Share the read as well as refresh: a concurrent sliding read changes the
  // authenticated ciphertext and must not invalidate this process's own CAS.
  let pending = refreshing.get(sessions);
  if (!pending) {
    pending = new Map();
    refreshing.set(sessions, pending);
  }
  let resolution = pending.get(id);
  if (!resolution) {
    resolution = (async () => {
      const session = await sessions.read(id);
      if (
        !session ||
        session.issuer !== config.issuer.href ||
        session.realm !== config.realm
      ) {
        if (session) await sessions.delete(id);
        return null;
      }
      const fresh = (value: AuthSession | null) =>
        value !== null &&
        value.issuer === session.issuer &&
        value.subject === session.subject &&
        value.realm === session.realm &&
        value.accessTokenExpiresAt > Date.now() + RENEW_BEFORE;
      if (fresh(session)) return session;
      const waitUntil = Date.now() + 10_000;
      let mayRefresh = true;
      while (Date.now() < waitUntil) {
        request.signal.throwIfAborted();
        const owner = mayRefresh
          ? await sessions.acquireRefresh(id, session.version)
          : null;
        if (owner) {
          try {
            let replacement: AuthSession;
            try {
              replacement = await oidc.refresh(session, request.signal);
            } catch (error) {
              const winner = await sessions.read(id);
              if (winner && winner.version > session.version && fresh(winner))
                return winner;
              if (!(error instanceof OidcTerminalRefreshError)) throw error;
              // Cleanup must prove both ciphertext/version and current lease in
              // one Lua operation. Explicit/global logout still delete unconditionally.
              const removed = await sessions.deleteIfVersion(
                id,
                session.version,
                owner,
              );
              if (removed) return null;
              mayRefresh = false;
              continue;
            }
            request.signal.throwIfAborted();
            // Polling readers may slide the same version. Retry only our own
            // validated result while the atomic update still proves lease ownership.
            for (let attempt = 0; attempt < 3; attempt++) {
              try {
                return await sessions.update(
                  id,
                  session.version,
                  replacement,
                  owner,
                );
              } catch (error) {
                if (!(error instanceof SessionConflictError)) throw error;
                const winner = await sessions.read(id);
                if (!winner) return null;
                if (winner.version > session.version && fresh(winner))
                  return winner;
                if (winner.version !== session.version) throw error;
              }
            }
            throw new SessionConflictError();
          } finally {
            await sessions.releaseRefresh(id, owner).catch(() => undefined);
          }
        }
        const winner = await sessions.read(id);
        if (!winner) return null;
        if (winner.version > session.version && fresh(winner)) return winner;
        await delay(25, undefined, { signal: request.signal });
      }
      // A live owner may still be committing. Fail closed but preserve the
      // cookie for retry rather than deleting an in-flight cross-instance winner.
      throw new SessionConflictError();
    })().finally(() => pending!.delete(id));
    pending.set(id, resolution);
  }
  const current = await resolution;
  cookieDecisions.set(request, current ? id : null);
  return { id, session: current };
}

export async function getValidAccessToken(
  request: Request,
  env: NodeJS.ProcessEnv,
): Promise<string | null> {
  unavailableRequests.delete(request);
  try {
    return (
      (await resolveCurrentSession(request, env, getAuthServices(env))).session
        ?.accessToken ?? null
    );
  } catch {
    unavailableRequests.add(request);
    return null;
  }
}

// Consume only a fixed retry classification. No exception or session data leaves
// this server-only, request-scoped boundary; terminal failures remain null/401.
export function consumeSessionUnavailable(request: Request): boolean {
  const unavailable = unavailableRequests.has(request);
  unavailableRequests.delete(request);
  return unavailable;
}

// The API proxy must apply this to its returned response after token resolution.
// This keeps request-context cookie mutation explicit and works with streaming.
export function applyCurrentSessionCookie(
  response: Response,
  request: Request,
  env: Record<string, string | undefined>,
): Response {
  if (!cookieDecisions.has(request)) return response;
  const origin = readAuthConfig(env).appOrigin.href;
  const id = cookieDecisions.get(request);
  const next = new NextResponse(response.body, {
    status: response.status,
    headers: response.headers,
  });
  next.cookies.set(id ? sessionCookie(id, origin) : clearSessionCookie(origin));
  cookieDecisions.delete(request);
  return next;
}
