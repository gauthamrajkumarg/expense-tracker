import "server-only";
import { NextResponse } from "next/server";
import { readAuthConfig, readServerConfig } from "../../config/server";
import { apiClient } from "../api/client";
import {
  readSessionCookie,
  sessionCookie,
  clearSessionCookie,
} from "./cookies";
import { isAppRequest, isSameOriginMutation, safeReturnTo } from "./csrf";
import { getAuthServices } from "./runtime";
import {
  resolveCurrentSession,
  applyCurrentSessionCookie,
} from "./current-session";
import { OidcUnavailableError } from "./oidc";

const headers = {
  "cache-control": "no-store",
  "referrer-policy": "no-referrer",
  "x-content-type-options": "nosniff",
};
const error = (status: number, message: string) =>
  NextResponse.json({ error: message }, { status, headers });
const signedOut = (origin: string) =>
  NextResponse.redirect(origin, { status: 303, headers });
function loginCookie(handle: string, origin: string) {
  return {
    ...sessionCookie(handle || "a".repeat(43), origin),
    name: "et_login",
    value: handle,
    path: "/auth",
    maxAge: handle ? 300 : 0,
  };
}
function loginHandle(request: Request): string | null {
  const values = (request.headers.get("cookie") ?? "")
    .split(";")
    .map((value) => value.trim())
    .filter((value) => value.startsWith("et_login="));
  if (values.length !== 1) return null;
  const handle = values[0].slice(9);
  return /^[A-Za-z0-9_-]{43}$/.test(handle) ? handle : null;
}

export async function authLogin(
  request: Request,
  env: NodeJS.ProcessEnv,
): Promise<Response> {
  try {
    const config = readAuthConfig(env);
    if (
      request.method !== "GET" ||
      !isAppRequest(request, config.appOrigin.href, env) ||
      request.headers.get("sec-fetch-site") === "cross-site"
    )
      return error(403, "Invalid authentication request");
    const { transactions, oidc } = getAuthServices(env);
    if (!(await transactions.allowLogin())) {
      const response = error(429, "Too many login attempts");
      response.headers.set("retry-after", "60");
      return response;
    }
    const started = await oidc.begin(
      safeReturnTo(new URL(request.url).searchParams.get("returnTo")),
      request.signal,
    );
    const handle = await transactions.save(started.transaction);
    const response = NextResponse.redirect(started.url, {
      status: 303,
      headers,
    });
    response.cookies.set(loginCookie(handle, config.appOrigin.href));
    return response;
  } catch {
    return error(503, "Authentication unavailable");
  }
}

export async function authCallback(
  request: Request,
  env: NodeJS.ProcessEnv,
): Promise<Response> {
  let origin: string;
  try {
    origin = readAuthConfig(env).appOrigin.href;
  } catch {
    return error(503, "Authentication unavailable");
  }
  let response: NextResponse;
  let storing = false;
  try {
    if (!isAppRequest(request, origin, env))
      throw new Error("Invalid callback");
    const handle = loginHandle(request);
    if (!handle) throw new Error("Invalid callback");
    storing = true;
    const { transactions, sessions, oidc } = getAuthServices(env);
    // Atomic GET+DEL consumes even failed callbacks. Browser binding prevents
    // a stolen authorization URL from being used in a different browser.
    const transaction = await transactions.consume(handle);
    storing = false;
    if (!transaction) throw new Error("Invalid callback");
    const session = await oidc.complete(request, transaction);
    storing = true;
    const previous = readSessionCookie(request);
    if (previous) await sessions.delete(previous);
    const id = await sessions.create(session);
    response = NextResponse.redirect(
      new URL(safeReturnTo(transaction.returnTo), origin),
      { status: 303, headers },
    );
    response.cookies.set(sessionCookie(id, origin));
  } catch (failure) {
    response =
      storing || failure instanceof OidcUnavailableError
        ? error(503, "Authentication unavailable")
        : error(400, "Authentication failed");
  }
  response.cookies.set(loginCookie("", origin));
  return response;
}

export async function authSession(
  request: Request,
  env: NodeJS.ProcessEnv,
): Promise<Response> {
  try {
    const config = readAuthConfig(env);
    if (
      request.method !== "GET" ||
      !isAppRequest(request, config.appOrigin.href, env)
    )
      return error(403, "Invalid authentication request");
    const current = await resolveCurrentSession(
      request,
      env,
      getAuthServices(env),
    );
    return applyCurrentSessionCookie(
      NextResponse.json({ authenticated: !!current.session }, { headers }),
      request,
      env,
    );
  } catch {
    return error(503, "Authentication unavailable");
  }
}

export async function authLogout(
  request: Request,
  env: NodeJS.ProcessEnv,
): Promise<Response> {
  try {
    const config = readAuthConfig(env);
    if (!isSameOriginMutation(request, config.appOrigin.href, env))
      return error(403, "Invalid authentication request");
    const { sessions, oidc } = getAuthServices(env);
    const id = readSessionCookie(request);
    const session = id ? await sessions.read(id) : null;
    if (id) await sessions.delete(id);
    let response = signedOut(config.appOrigin.href);
    try {
      if (session) await oidc.logout(session, request.signal);
    } catch {
      response = error(503, "Signed out locally; identity service unavailable");
    }
    response.cookies.set(clearSessionCookie(config.appOrigin.href));
    return response;
  } catch {
    return error(503, "Sign out unavailable; retry");
  }
}

export async function authLogoutAll(
  request: Request,
  env: NodeJS.ProcessEnv,
): Promise<Response> {
  try {
    const config = readAuthConfig(env);
    if (!isSameOriginMutation(request, config.appOrigin.href, env))
      return error(403, "Invalid authentication request");
    const services = getAuthServices(env);
    const current = await resolveCurrentSession(request, env, services);
    if (!current.session || !current.id)
      return applyCurrentSessionCookie(
        error(401, "Authentication required"),
        request,
        env,
      );
    const { apiBaseUrl } = readServerConfig(env);
    const signal = AbortSignal.any([
      request.signal,
      AbortSignal.timeout(5_000),
    ]);
    // Typed generated contract, private upstream and bearer credential are
    // supplied exclusively by this server. Never forward browser headers.
    const result = await apiClient.POST("/api/account/sessions/revoke-all", {
      baseUrl: apiBaseUrl.href.replace(/\/$/, ""),
      headers: { authorization: `Bearer ${current.session.accessToken}` },
      redirect: "manual",
      signal,
      fetch: async (input) => {
        const response = await services.fetcher(input);
        // This endpoint's contract uses status only. Cancel even malformed or
        // stalled error bodies before openapi-fetch can parse private details.
        await response.body?.cancel();
        return new Response(null, {
          status: response.status,
          headers: { "content-length": "0" },
        });
      },
      parseAs: "stream",
    });
    await result.response.body?.cancel();
    if (result.response.status !== 204) {
      if (result.response.status === 401) {
        await services.sessions.delete(current.id);
        const response = error(401, "Authentication required");
        response.cookies.set(clearSessionCookie(config.appOrigin.href));
        return response;
      }
      const response = error(
        result.response.status === 429 ? 429 : 503,
        "Sign out from all devices unavailable; retry",
      );
      response.headers.set("retry-after", "60");
      return applyCurrentSessionCookie(response, request, env);
    }
    await services.sessions.delete(current.id);
    const response = signedOut(config.appOrigin.href);
    response.cookies.set(clearSessionCookie(config.appOrigin.href));
    return response;
  } catch {
    return error(503, "Sign out from all devices unavailable; retry");
  }
}
