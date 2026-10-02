import "server-only";

export function isAppRequest(request: Request, appOrigin: string): boolean {
  try {
    return new URL(request.url).origin === new URL(appOrigin).origin;
  } catch {
    return false;
  }
}

export function isSameOriginMutation(
  request: Request,
  appOrigin: string,
): boolean {
  const site = request.headers.get("sec-fetch-site");
  return (
    request.method === "POST" &&
    isAppRequest(request, appOrigin) &&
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
