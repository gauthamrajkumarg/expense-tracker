import { readServerConfig } from "../config/server";
import { logServerEvent } from "./server-events";

const HOP_BY_HOP_HEADERS = new Set([
  "connection",
  "keep-alive",
  "proxy-authenticate",
  "proxy-authorization",
  "te",
  "trailer",
  "transfer-encoding",
  "upgrade",
  "host",
]);

function connectionHeaderTokens(headers: Headers): Set<string> {
  return new Set(
    (headers.get("connection") ?? "")
      .split(",")
      .map((token) => token.trim().toLowerCase())
      .filter(Boolean),
  );
}

export function filterProxyHeaders(headers: Headers): Headers {
  const blockedHeaders = new Set([
    ...HOP_BY_HOP_HEADERS,
    ...connectionHeaderTokens(headers),
  ]);
  const filtered = new Headers();

  headers.forEach((value, name) => {
    if (!blockedHeaders.has(name.toLowerCase())) {
      filtered.append(name, value);
    }
  });

  return filtered;
}

export function createUpstreamUrl(apiBaseUrl: URL, requestUrl: string): URL {
  const incoming = new URL(requestUrl);
  const apiPrefix = "/api";
  if (
    incoming.pathname !== apiPrefix &&
    !incoming.pathname.startsWith(`${apiPrefix}/`)
  ) {
    throw new Error("Proxy request path must begin with /api");
  }

  const basePath = apiBaseUrl.pathname.replace(/\/+$/, "");
  const upstream = new URL(apiBaseUrl.origin);
  upstream.pathname = `${basePath}/api${incoming.pathname.slice(apiPrefix.length)}`;
  upstream.search = incoming.search;
  return upstream;
}

function safeErrorResponse(status: 502 | 503, message: string): Response {
  return Response.json({ error: message }, { status });
}

function filterUpstreamResponseHeaders(headers: Headers): Headers {
  const filtered = filterProxyHeaders(headers);
  for (const name of [
    "content-encoding",
    "content-length",
    "content-md5",
    "content-digest",
    "digest",
    "location",
    "repr-digest",
  ]) {
    filtered.delete(name);
  }
  return filtered;
}

export async function proxyApiRequest(
  request: Request,
  env: NodeJS.ProcessEnv,
  fetcher: typeof fetch = fetch,
): Promise<Response> {
  const method = request.method.toUpperCase();
  let apiBaseUrl: URL;
  try {
    ({ apiBaseUrl } = readServerConfig(env));
  } catch {
    logServerEvent({
      type: "api.proxy.failure",
      method: isKnownMethod(method) ? method : "GET",
      failureKind: "invalid_configuration",
    });
    return safeErrorResponse(503, "API proxy is not configured");
  }

  let upstreamUrl: URL;
  try {
    upstreamUrl = createUpstreamUrl(apiBaseUrl, request.url);
  } catch {
    return Response.json(
      { error: "Invalid API proxy request" },
      { status: 400 },
    );
  }

  const headers = filterProxyHeaders(request.headers);
  const init: RequestInit & { duplex?: "half" } = {
    method,
    headers,
    redirect: "manual",
    signal: request.signal,
  };
  if (method !== "GET" && method !== "HEAD" && request.body) {
    init.body = request.body;
    init.duplex = "half";
  }

  let upstreamResponse: Response;
  try {
    upstreamResponse = await fetcher(upstreamUrl, init);
  } catch {
    logServerEvent({
      type: "api.proxy.failure",
      method: isKnownMethod(method) ? method : "GET",
      failureKind: "upstream_unavailable",
    });
    return safeErrorResponse(502, "Upstream API unavailable");
  }

  if (
    upstreamResponse.status >= 500 ||
    (upstreamResponse.status >= 300 &&
      upstreamResponse.status < 400 &&
      upstreamResponse.status !== 304)
  ) {
    await upstreamResponse.body?.cancel().catch(() => undefined);
    logServerEvent({
      type: "api.proxy.failure",
      method: isKnownMethod(method) ? method : "GET",
      failureKind: "upstream_error",
      statusCode: upstreamResponse.status,
    });
    return safeErrorResponse(502, "Upstream API unavailable");
  }

  const responseBody =
    method === "HEAD" ||
    upstreamResponse.status === 204 ||
    upstreamResponse.status === 205 ||
    upstreamResponse.status === 304
      ? null
      : upstreamResponse.body;
  return new Response(responseBody, {
    status: upstreamResponse.status,
    headers: filterUpstreamResponseHeaders(upstreamResponse.headers),
  });
}

function isKnownMethod(method: string): method is ServerMethod {
  return ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"].includes(
    method,
  );
}

type ServerMethod =
  "GET" | "HEAD" | "POST" | "PUT" | "PATCH" | "DELETE" | "OPTIONS";

