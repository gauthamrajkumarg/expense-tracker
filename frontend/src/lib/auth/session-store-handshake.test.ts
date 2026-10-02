import { createServer, type Socket } from "node:net";
import type { AddressInfo } from "node:net";
import { describe, expect, it, vi } from "vitest";

import { authEnv } from "../../test/auth-env";
import { createSessionStore } from "./session-store";

vi.mock("server-only", () => ({}));

// A TCP peer, not a Redis service or mocked Redis client. The installed official
// client performs its real RESP3 HELLO/AUTH/CLIENT handshake over this socket.
function parseCommand(
  buffer: Buffer,
): { args: string[]; consumed: number } | null {
  const headerEnd = buffer.indexOf("\r\n");
  if (headerEnd === -1) return null;
  const count = Number(buffer.subarray(1, headerEnd).toString());
  const args: string[] = [];
  let offset = headerEnd + 2;
  for (let index = 0; index < count; index++) {
    const lengthEnd = buffer.indexOf("\r\n", offset);
    if (lengthEnd === -1) return null;
    const length = Number(buffer.subarray(offset + 1, lengthEnd).toString());
    offset = lengthEnd + 2;
    if (buffer.length < offset + length + 2) return null;
    args.push(buffer.subarray(offset, offset + length).toString());
    offset += length + 2;
  }
  return { args, consumed: offset };
}

async function within<T>(
  promise: Promise<T>,
  milliseconds: number,
): Promise<T | null> {
  let timer: ReturnType<typeof setTimeout> | undefined;
  try {
    return await Promise.race([
      promise,
      new Promise<null>((resolve) => {
        timer = setTimeout(() => resolve(null), milliseconds);
      }),
    ]);
  } finally {
    clearTimeout(timer);
  }
}

describe("real Redis client handshake deadline", () => {
  it.each(["HELLO/AUTH", "CLIENT metadata"])(
    "terminates a stalled %s handshake, settles shared callers and reconnects on a later request",
    async (phase) => {
      const sockets = new Set<Socket>();
      let connections = 0;
      let healthy = false;
      let firstClosed = false;
      let sawAuthenticatedHello = false;
      let sawClientMetadata = false;
      const server = createServer((socket) => {
        sockets.add(socket);
        const connection = ++connections;
        socket.on("close", () => {
          sockets.delete(socket);
          if (connection === 1) firstClosed = true;
        });
        socket.on("error", () => {});
        let buffer = Buffer.alloc(0);
        socket.on("data", (data) => {
          buffer = Buffer.concat([buffer, data]);
          let command;
          while ((command = parseCommand(buffer))) {
            buffer = buffer.subarray(command.consumed);
            const name = command.args[0];
            if (name === "HELLO") {
              sawAuthenticatedHello ||=
                command.args[1] === "3" && command.args.includes("AUTH");
            }
            if (name === "CLIENT") sawClientMetadata = true;
            if (!healthy && (phase === "HELLO/AUTH" || name !== "HELLO"))
              continue;
            if (name === "HELLO") socket.write("%0\r\n");
            else if (name === "CLIENT") socket.write("+OK\r\n");
            else if (name === "GET") socket.write("$-1\r\n");
            else socket.write("-ERR unexpected command\r\n");
          }
        });
      });
      try {
        const port = await new Promise<number>((resolve) => {
          server.listen(0, "127.0.0.1", () =>
            resolve((server.address() as AddressInfo).port),
          );
        });
        const store = createSessionStore({
          ...process.env,
          ...authEnv,
          REDIS_URL: `redis://:synthetic-test-only-password@127.0.0.1:${port}`,
        });
        expect(connections).toBe(0);
        const started = Date.now();
        const results = await within(
          Promise.allSettled([
            store.read("a".repeat(43)),
            store.read("b".repeat(43)),
          ]),
          6_200,
        );
        expect(sawAuthenticatedHello).toBe(true);
        expect(sawClientMetadata).toBe(true);
        expect(connections).toBe(1);
        expect(
          results,
          "TCP accepted but handshake wait exceeded the complete connection deadline",
        ).not.toBeNull();
        expect(Date.now() - started).toBeLessThan(6_200);
        for (const result of results ?? []) {
          expect(result.status).toBe("rejected");
          if (result.status === "rejected") {
            expect(result.reason).toBeInstanceOf(Error);
            expect(result.reason.message).toBe("Session storage unavailable");
            expect(result.reason.cause).toBeUndefined();
          }
        }
        // The timeout must actually close the peer, not merely race the callers.
        if (!firstClosed)
          await within(
            new Promise<void>((resolve) => {
              const first = [...sockets][0];
              if (first) first.once("close", () => resolve());
              else resolve();
            }),
            500,
          );
        expect(firstClosed).toBe(true);
        expect(sockets.size).toBe(0);
        expect(connections).toBe(1); // No automatic retry after the timeout.
        healthy = true;
        expect(
          await within(
            store.read("c".repeat(43)).then((value) => ({ value })),
            2_000,
          ),
        ).toEqual({ value: null });
        expect(connections).toBe(2);
        expect(sockets.size).toBe(1);
      } finally {
        for (const socket of sockets) socket.destroy();
        await new Promise<void>((resolve) => server.close(() => resolve()));
      }
    },
    12_000,
  );
});
