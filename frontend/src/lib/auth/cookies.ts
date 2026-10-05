import "server-only";
import { isLocalHttpOrigin } from "../../config/server";

const COOKIE_NAME = "et_session";
const IDENTIFIER = /^[A-Za-z0-9_-]{43}$/;

export function sessionCookie(sessionId: string, appOrigin: string) {
  if (!IDENTIFIER.test(sessionId))
    throw new Error("Invalid session identifier");
  return {
    name: COOKIE_NAME,
    value: sessionId,
    httpOnly: true,
    secure: !isLocalHttpOrigin(new URL(appOrigin)),
    sameSite: "lax" as const,
    path: "/",
    maxAge: 604_800,
  };
}

export function clearSessionCookie(appOrigin: string) {
  return { ...sessionCookie("a".repeat(43), appOrigin), value: "", maxAge: 0 };
}

export function readSessionCookie(request: Request): string | null {
  const matches = (request.headers.get("cookie") ?? "")
    .split(";")
    .map((part) => part.trim())
    .filter((part) => part.startsWith(`${COOKIE_NAME}=`));
  if (matches.length !== 1) return null;
  const value = matches[0].slice(COOKIE_NAME.length + 1);
  return IDENTIFIER.test(value) ? value : null;
}
