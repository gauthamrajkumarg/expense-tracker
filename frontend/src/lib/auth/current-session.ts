import "server-only";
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
import type { OidcClient } from "./oidc";

const RENEW_BEFORE = 60_000;
interface CurrentSession {
  id: string | null;
  session: AuthSession | null;
}
const cookieDecisions = new WeakMap<Request, string | null>();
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
      try {
        const replacement = await oidc.refresh(session, request.signal);
        request.signal.throwIfAborted();
        return await sessions.update(id, session.version, replacement);
      } catch (error) {
        // A concurrent process may have won CAS or used the single-use refresh
        // credential. Only a newer, sufficiently fresh record can authenticate.
        const winner = await sessions.read(id).catch(() => null);
        if (winner && winner.version > session.version && fresh(winner))
          return winner;
        if (!(error instanceof SessionConflictError) || winner) {
          // Redis may also be unavailable during cleanup. The browser still
          // loses its cookie and no stale token is returned in that case.
          await sessions.delete(id).catch(() => undefined);
        }
        return null;
      }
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
  try {
    return (
      (await resolveCurrentSession(request, env, getAuthServices(env))).session
        ?.accessToken ?? null
    );
  } catch {
    return null;
  }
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
