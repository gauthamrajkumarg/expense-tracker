import "server-only";

export function publicRequestUrl(
  request: Request,
  appOrigin: string,
  env: Record<string, string | undefined> = process.env,
): URL | null {
  try {
    const incoming = new URL(request.url);
    const approved = new URL(appOrigin);
    const host = request.headers.get("host");
    // Host does not select our authority. When present it must exactly name the
    // configured public authority; forwarded authority/protocol claims are ignored.
    if (host !== null && host.toLowerCase() !== approved.host.toLowerCase())
      return null;
    if (incoming.username || incoming.password) return null;
    if (incoming.origin !== approved.origin) {
      // Next's Node adapter uses its wildcard bind address in Request.url.
      // Admit only the explicit server-owned bind/port contract, with a public
      // Host match. An arbitrary request URL or forwarded Host cannot opt in.
      const bind = env.HOSTNAME;
      const port = env.PORT ?? approved.port;
      if (
        !host ||
        !["0.0.0.0", "::"].includes(bind ?? "") ||
        incoming.hostname !== (bind === "::" ? "[::]" : bind) ||
        incoming.port !== port ||
        !["http:", "https:"].includes(incoming.protocol)
      )
        return null;
    }
    approved.pathname = incoming.pathname;
    approved.search = incoming.search;
    approved.hash = incoming.hash;
    return approved;
  } catch {
    return null;
  }
}

export function isAppRequest(
  request: Request,
  appOrigin: string,
  env: Record<string, string | undefined> = process.env,
): boolean {
  return publicRequestUrl(request, appOrigin, env) !== null;
}

export function isSameOriginMutation(
  request: Request,
  appOrigin: string,
  env: Record<string, string | undefined> = process.env,
): boolean {
  const site = request.headers.get("sec-fetch-site");
  return (
    request.method === "POST" &&
    isAppRequest(request, appOrigin, env) &&
    request.headers.get("origin") === new URL(appOrigin).origin &&
    (site === null || site === "same-origin")
  );
}

export function safeReturnTo(value: string | null): string {
  if (!value || value.length > 2048) return "/";
  try {
    let decoded = value;
    for (let pass = 0; pass < 5; pass++) {
      if (
        !decoded.startsWith("/") ||
        decoded.startsWith("//") ||
        /[\\\u0000-\u0020\u007f]/.test(decoded)
      )
        return "/";
      const url = new URL(decoded, "https://application.invalid");
      if (
        url.origin !== "https://application.invalid" ||
        /^\/auth(?:\/|$)/i.test(url.pathname)
      )
        return "/";
      const next = decodeURIComponent(decoded);
      if (next === decoded) return value;
      decoded = next;
    }
  } catch {
    // Malformed escapes and normalization bypasses are not navigation targets.
  }
  return "/";
}
