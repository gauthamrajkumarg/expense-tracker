import "server-only";
import { createCipheriv, createDecipheriv, randomBytes } from "node:crypto";
import type { AuthSession } from "./types";

function encryptionKey(value: string): Buffer {
  if (!/^[a-f\d]{64}$/i.test(value)) {
    throw new Error(
      "SESSION_ENCRYPTION_KEY must contain exactly 64 hexadecimal characters",
    );
  }
  return Buffer.from(value, "hex");
}

export function isAuthSession(value: unknown): value is AuthSession {
  if (!value || typeof value !== "object") return false;
  const record = value as Record<string, unknown>;
  return (
    [
      "realm",
      "issuer",
      "subject",
      "accessToken",
      "refreshToken",
      "idToken",
    ].every(
      (field) =>
        typeof record[field] === "string" &&
        (record[field] as string).length > 0,
    ) &&
    [
      "version",
      "accessTokenExpiresAt",
      "createdAt",
      "lastSeenAt",
      "absoluteExpiresAt",
    ].every(
      (field) =>
        typeof record[field] === "number" &&
        Number.isSafeInteger(record[field]) &&
        (record[field] as number) > 0,
    )
  );
}

export function encryptSession(
  session: AuthSession,
  key: string,
  context: string,
): string {
  const iv = randomBytes(12);
  const cipher = createCipheriv("aes-256-gcm", encryptionKey(key), iv);
  // Binding to the Redis key prevents moving valid ciphertext to another session.
  cipher.setAAD(Buffer.from(`v1:${context}`));
  const encrypted = Buffer.concat([
    cipher.update(JSON.stringify(session), "utf8"),
    cipher.final(),
  ]);
  return [
    "v1",
    iv.toString("base64url"),
    cipher.getAuthTag().toString("base64url"),
    encrypted.toString("base64url"),
  ].join(".");
}

export function decryptSession(
  payload: string,
  key: string,
  context: string,
): AuthSession | null {
  const decodedKey = encryptionKey(key);
  try {
    const [version, iv, tag, encrypted, extra] = payload.split(".");
    if (version !== "v1" || extra !== undefined || !iv || !tag || !encrypted)
      return null;
    for (const part of [iv, tag, encrypted]) {
      if (
        !/^[A-Za-z0-9_-]+$/.test(part) ||
        Buffer.from(part, "base64url").toString("base64url") !== part
      )
        return null;
    }
    if (
      Buffer.from(iv, "base64url").length !== 12 ||
      Buffer.from(tag, "base64url").length !== 16
    )
      return null;
    const decipher = createDecipheriv(
      "aes-256-gcm",
      decodedKey,
      Buffer.from(iv, "base64url"),
    );
    decipher.setAAD(Buffer.from(`v1:${context}`));
    decipher.setAuthTag(Buffer.from(tag, "base64url"));
    const decrypted = Buffer.concat([
      decipher.update(Buffer.from(encrypted, "base64url")),
      decipher.final(),
    ]);
    const session: unknown = JSON.parse(decrypted.toString("utf8"));
    return isAuthSession(session) ? session : null;
  } catch {
    return null;
  }
}
