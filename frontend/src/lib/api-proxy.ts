import "server-only";
import { readAuthConfig, readServerConfig } from "../config/server";
import { logServerEvent } from "./server-events";
import { isAppRequest, isSameOriginMutation } from "./auth/csrf";
import {
  getValidAccessToken,
  applyCurrentSessionCookie,
  consumeSessionUnavailable,
} from "./auth/current-session";

// Every other browser header, including credentials and identity claims, is
// deliberately excluded. Connection nominations can only remove allowed fields.
const REQUEST_HEADERS = [
  "accept",
  "accept-language",
  "content-type",
  "if-match",
];
const RESPONSE_HEADERS = {
  "cache-control": "no-store",
  "referrer-policy": "no-referrer",
  "x-content-type-options": "nosniff",
};
const METHODS = [
  "GET",
  "HEAD",
  "POST",
  "PUT",
  "PATCH",
  "DELETE",
  "OPTIONS",
] as const;
type ServerMethod = (typeof METHODS)[number];

export function filterProxyHeaders(headers: Headers): Headers {
  const nominated = new Set(
    (headers.get("connection") ?? "")
      .split(",")
      .map((value) => value.trim().toLowerCase()),
  );
  const allowed = new Headers();
  for (const name of REQUEST_HEADERS) {
    const value = headers.get(name);
    if (value !== null && !nominated.has(name)) allowed.set(name, value);
  }
  return allowed;
}

export function createUpstreamUrl(apiBaseUrl: URL, requestUrl: string): URL {
  // Inspect before WHATWG normalization can erase traversal/backslash evidence.
  const rawPath = /^[a-z][a-z\d+.-]*:\/\/[^/?#]+([^?#]*)/i.exec(
    requestUrl,
  )?.[1];
  if (!rawPath) throw new Error("Invalid API path");
  let path = rawPath;
  for (let pass = 0; pass < 5; pass++) {
    if (
      /[\\\u0000-\u001f\u007f]/.test(path) ||
      path.includes("//") ||
      /%(?:2f|5c)/i.test(path) ||
      path.split("/").some((part) => part === "." || part === "..")
    )
      throw new Error("Invalid API path");
    const decoded = decodeURIComponent(path);
    if (decoded === path) break;
    path = decoded;
    if (pass === 4) throw new Error("Invalid API path");
  }
  const incoming = new URL(requestUrl);
  if (
    incoming.username ||
    incoming.password ||
    incoming.hash ||
    (incoming.pathname !== "/api" && !incoming.pathname.startsWith("/api/"))
  )
    throw new Error("Invalid API path");
  const upstream = new URL(apiBaseUrl.origin);
  upstream.pathname = `${apiBaseUrl.pathname.replace(/\/+$/, "")}${incoming.pathname}`;
  upstream.search = incoming.search;
  return upstream;
}

function safeError(status: number, message: string, method: string): Response {
  const headers = new Headers(RESPONSE_HEADERS);
  headers.set("content-type", "application/json");
  if ([429, 502, 503].includes(status))
    headers.set("retry-after", status === 429 ? "60" : "5");
  return new Response(
    method === "HEAD" ? null : JSON.stringify({ error: message }),
    { status, headers },
  );
}
function discard(body: ReadableStream<Uint8Array> | null) {
  // A stalled/malicious cancellation promise must never hold an error response.
  void body?.cancel().catch(() => undefined);
}
function abortable<T>(work: Promise<T>, signal: AbortSignal): Promise<T> {
  return new Promise((resolve, reject) => {
    const aborted = () => reject(new Error("API unavailable"));
    if (signal.aborted) aborted();
    else signal.addEventListener("abort", aborted, { once: true });
    work
      .then(resolve, reject)
      .finally(() => signal.removeEventListener("abort", aborted))
      .catch(() => undefined);
  });
}
function boundedBody(
  body: ReadableStream<Uint8Array>,
  signal: AbortSignal,
  finish: () => void,
): ReadableStream<Uint8Array> {
  const reader = body.getReader();
  let done = false;
  let abort: () => void;
  const cleanup = () => {
    done = true;
    signal.removeEventListener("abort", abort);
    finish();
  };
  const cancel = () => {
    void reader.cancel().catch(() => undefined);
  };
  return new ReadableStream({
    start(controller) {
      abort = () => {
        if (done) return;
        cleanup();
        cancel();
        controller.error(new Error("API response unavailable"));
      };
      if (signal.aborted) abort();
      else signal.addEventListener("abort", abort, { once: true });
    },
    async pull(controller) {
      try {
        const result = await reader.read();
        if (done) return;
        if (result.done) {
          cleanup();
          controller.close();
        } else controller.enqueue(result.value);
      } catch {
        if (done) return;
        cleanup();
        cancel();
        controller.error(new Error("API response unavailable"));
      }
    },
    cancel() {
      if (!done) {
        cleanup();
        cancel();
      }
    },
  });
}

export async function proxyApiRequest(
  request: Request,
  env: NodeJS.ProcessEnv,
  fetcher: typeof fetch = fetch,
): Promise<Response> {
  const method = request.method.toUpperCase();
  const failure = (
    failureKind:
      "invalid_configuration" | "upstream_unavailable" | "upstream_error",
    statusCode?: number,
  ) =>
    logServerEvent({
      type: "api.proxy.failure",
      method: METHODS.includes(method as ServerMethod)
        ? (method as ServerMethod)
        : "GET",
      failureKind,
      statusCode,
    });
  let apiBaseUrl: URL;
  let appOrigin: string;
  try {
    ({ apiBaseUrl } = readServerConfig(env));
    appOrigin = readAuthConfig(env).appOrigin.href;
  } catch {
    failure("invalid_configuration");
    return safeError(503, "API unavailable; retry", method);
  }
  if (!METHODS.includes(method as ServerMethod))
    return safeError(405, "Method not allowed", method);
  if (!isAppRequest(request, appOrigin, env))
    return safeError(403, "Invalid API request", method);
  if (!["GET", "HEAD", "OPTIONS"].includes(method)) {
    // Task 6 is POST-only. Use the same authority/Origin/Fetch Metadata guard
    // for every mutating proxy verb without weakening that route contract.
    const mutation =
      method === "POST"
        ? request
        : new Request(request.url, {
            method: "POST",
            headers: request.headers,
          });
    if (!isSameOriginMutation(mutation, appOrigin, env))
      return safeError(403, "Invalid API request", method);
  }
  let upstreamUrl: URL;
  try {
    upstreamUrl = createUpstreamUrl(apiBaseUrl, request.url);
  } catch {
    return safeError(400, "Invalid API request", method);
  }

  const token = await getValidAccessToken(request, env);
  const unavailable = consumeSessionUnavailable(request);
  // One final-response path guarantees cookie application on every branch
  // after resolution, including early errors and streamed success responses.
  const finishResponse = (response: Response) =>
    applyCurrentSessionCookie(response, request, env);
  if (!token)
    return finishResponse(
      safeError(
        unavailable ? 503 : 401,
        unavailable
          ? "Authentication unavailable; retry"
          : "Authentication required",
        method,
      ),
    );

  const deadline = new AbortController();
  const timer = setTimeout(() => deadline.abort(), 5_000);
  const signal = AbortSignal.any([request.signal, deadline.signal]);
  const finish = () => {
    clearTimeout(timer);
    // Also tear down transport/upload resources on errors or abandoned bodies,
    // even when the upstream body's own cancellation does not settle.
    deadline.abort();
  };
  const headers = filterProxyHeaders(request.headers);
  headers.set("authorization", `Bearer ${token}`);
  const init: RequestInit & { duplex?: "half" } = {
    method,
    headers,
    redirect: "manual",
    cache: "no-store",
    signal,
  };
  if (method !== "GET" && method !== "HEAD" && request.body) {
    init.body = request.body;
    init.duplex = "half";
  }
  let upstream: Response;
  try {
    signal.throwIfAborted();
    const pending = fetcher(upstreamUrl, init);
    // A non-cooperating transport that resolves after cancellation must also
    // discard its body. Never reissue this request (especially mutations).
    void pending.then(
      (response) => {
        if (signal.aborted) discard(response.body);
      },
      () => undefined,
    );
    upstream = await abortable(pending, signal);
  } catch {
    const interrupted = signal.aborted;
    finish();
    failure("upstream_unavailable");
    return finishResponse(
      safeError(interrupted ? 503 : 502, "API unavailable; retry", method),
    );
  }
  const status = upstream.status;
  if (status >= 300 && status !== 304) {
    discard(upstream.body);
    finish();
    failure("upstream_error", status);
    const messages: Record<number, string> = {
      400: "Invalid API request",
      401: "Authentication required",
      403: "Access denied",
      404: "Not found",
      409: "Request conflict",
      422: "Invalid API request",
      429: "Too many requests; retry",
    };
    const safeStatus =
      status >= 500
        ? 503
        : status < 400
          ? 502
          : status in messages
            ? status
            : 400;
    return finishResponse(
      safeError(
        safeStatus,
        messages[safeStatus] ?? "API unavailable; retry",
        method,
      ),
    );
  }
  const responseHeaders = new Headers(RESPONSE_HEADERS);
  const noBody = method === "HEAD" || [204, 205, 304].includes(status);
  const contentType = upstream.headers.get("content-type");
  if (
    !noBody &&
    contentType &&
    !/^(?:application\/(?:json|[\w.-]+\+json)|text\/plain)(?:;|$)/i.test(
      contentType,
    )
  ) {
    discard(upstream.body);
    finish();
    return finishResponse(safeError(502, "API unavailable; retry", method));
  }
  if (!noBody)
    responseHeaders.set(
      "content-type",
      /^text\/plain(?:;|$)/i.test(contentType ?? "")
        ? "text/plain; charset=utf-8"
        : "application/json",
    );
  let body = null;
  if (noBody || !upstream.body) {
    discard(upstream.body);
    finish();
  } else body = boundedBody(upstream.body, signal, finish);
  return finishResponse(
    new Response(body, { status, headers: responseHeaders }),
  );
}
