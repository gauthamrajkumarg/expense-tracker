import { expect, it } from "vitest";
import { encodeStatement } from "./upload";

it("encodes original UTF-8 bytes without Unicode or chunk boundary corruption", async () => {
  const bytes = new TextEncoder().encode(
    "\uFEFFDate,Merchant\r\n2026-10-11,ร้านกาแฟ ☕\r\n",
  );
  const blob = new Blob([bytes]);
  const encoded = await encodeStatement(blob);
  expect(atob(encoded)).toBe(
    Array.from(bytes, (byte) => String.fromCharCode(byte)).join(""),
  );
});
it("rejects empty and over 2 MiB files before reading their contents", async () => {
  await expect(encodeStatement(new Blob([]))).rejects.toThrow(/empty/);
  await expect(
    encodeStatement(new Blob([new Uint8Array(2 * 1024 * 1024 + 1)])),
  ).rejects.toThrow(/2 MiB/);
});
it("accepts exactly 2 MiB and preserves the last byte", async () => {
  const bytes = new Uint8Array(2 * 1024 * 1024);
  bytes[bytes.length - 1] = 255;
  const result = atob(await encodeStatement(new Blob([bytes])));
  expect(result.length).toBe(bytes.length);
  expect(result.charCodeAt(result.length - 1)).toBe(255);
});
