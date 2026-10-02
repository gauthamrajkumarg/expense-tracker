import { createServer } from "node:http";
import type { AddressInfo } from "node:net";
import { trace } from "@opentelemetry/api";
import { afterEach, describe, expect, it, vi } from "vitest";

import { register } from "./instrumentation";
import { authEnv } from "./test/auth-env";
import {
  installTelemetryShutdownHandlers,
  resolveServiceName,
  runBoundedShutdown,
  shutdownTelemetry,
  startTelemetry,
} from "./instrumentation.node";
import { APP_INSTRUMENTATION_SCOPE, logServerEvent } from "./lib/server-events";
import type { ServerEvent } from "./lib/server-events";

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllEnvs();
});

describe("register", () => {
  it("leaves the Edge runtime uninstrumented", async () => {
    vi.stubEnv("NEXT_RUNTIME", "edge");
    vi.stubEnv("OTEL_EXPORTER_OTLP_ENDPOINT", "http://127.0.0.1:1");

    await expect(register()).resolves.toBeUndefined();
  });

  it("starts the Node runtime without Collector configuration", async () => {
    for (const [name, value] of Object.entries(authEnv))
      vi.stubEnv(name, value);
    vi.stubEnv("NEXT_RUNTIME", "nodejs");
    vi.stubEnv("API_BASE_URL", "http://api:5000");
    vi.stubEnv("OTEL_EXPORTER_OTLP_ENDPOINT", "");

    await expect(register()).resolves.toBeUndefined();
  });

  it("rejects missing authentication settings before Node startup", async () => {
    for (const [name, value] of Object.entries(authEnv))
      vi.stubEnv(name, value);
    vi.stubEnv("NEXT_RUNTIME", "nodejs");
    vi.stubEnv("API_BASE_URL", "http://api:5000");
    vi.stubEnv("OIDC_CLIENT_SECRET", undefined);
    await expect(register()).rejects.toThrow(/OIDC_CLIENT_SECRET/);
  });

  it.each([undefined, "", " ", "http://user:private-password@api:5000"])(
    "rejects missing or unsafe API configuration before Node startup: %s",
    async (value) => {
      vi.stubEnv("NEXT_RUNTIME", "nodejs");
      vi.stubEnv("API_BASE_URL", value);
      vi.stubEnv("OTEL_EXPORTER_OTLP_ENDPOINT", "");

      await expect(register()).rejects.toThrow(/API_BASE_URL/);
      await expect(register()).rejects.not.toThrow(/private-password/);
    },
  );
});

describe("Node telemetry", () => {
  it.each([
    [undefined, "expense-tracker-web"],
    ["", "expense-tracker-web"],
    ["  ", "expense-tracker-web"],
    ["custom-web", "custom-web"],
  ])("resolves service name %s", (value, expected) => {
    expect(
      resolveServiceName({ ...process.env, OTEL_SERVICE_NAME: value }),
    ).toBe(expected);
  });

  it("runs without a Collector or with an invalid endpoint", () => {
    expect(
      startTelemetry({ ...process.env, OTEL_EXPORTER_OTLP_ENDPOINT: "" }),
    ).toBeUndefined();
    expect(
      startTelemetry({
        ...process.env,
        OTEL_EXPORTER_OTLP_ENDPOINT: "not a URL",
      }),
    ).toBeUndefined();
  });

  it("exports bounded startup traces, metrics, and structured logs without environment data", async () => {
    const received = new Map<string, string[]>();
    const collector = createServer((request, response) => {
      const chunks: Buffer[] = [];
      request.on("data", (chunk: Buffer) => chunks.push(chunk));
      request.on("end", () => {
        const path = request.url ?? "";
        received.set(path, [
          ...(received.get(path) ?? []),
          Buffer.concat(chunks).toString(),
        ]);
        response.writeHead(200, { "content-type": "application/json" });
        response.end("{}");
      });
    });
    const port = await new Promise<number>((resolve) => {
      collector.listen(0, "127.0.0.1", () =>
        resolve((collector.address() as AddressInfo).port),
      );
    });

    try {
      const sdk = startTelemetry({
        ...process.env,
        OTEL_EXPORTER_OTLP_ENDPOINT: `http://127.0.0.1:${port}`,
        OTEL_SERVICE_NAME: "custom-web",
        API_BASE_URL: "https://private.example/financial-secret",
        UNRELATED_TOKEN: "never-export-this-token",
      });

      expect(sdk).toBeDefined();
      const nextSpan = trace
        .getTracer("next-server")
        .startSpan("GET /api/private");
      nextSpan.setAttribute("http.target", "/api/private?amount=942.11");
      nextSpan.end();
      const appSpan = trace
        .getTracer(APP_INSTRUMENTATION_SCOPE)
        .startSpan("api.proxy.failure");
      appSpan.setAttribute("component", "web");
      appSpan.end();
      logServerEvent({
        type: "api.proxy.failure",
        method: "POST",
        failureKind: "upstream_unavailable",
        amount: 942.11,
        authorization: "private-header",
        body: "private-body",
        API_BASE_URL: "https://private.example",
      } as unknown as ServerEvent);

      const shutdown = shutdownTelemetry("SIGTERM");
      expect(shutdownTelemetry()).toBe(shutdown);
      await shutdown;

      expect([...received.keys()].sort()).toEqual([
        "/v1/logs",
        "/v1/metrics",
        "/v1/traces",
      ]);
      for (const bodies of received.values()) {
        expect(bodies.join(" ")).toContain("custom-web");
        expect(bodies.join(" ")).not.toContain("never-export-this-token");
        expect(bodies.join(" ")).not.toContain("financial-secret");
      }
      const traces = received.get("/v1/traces")?.join(" ") ?? "";
      expect(traces).toContain("api.proxy.failure");
      expect(traces).not.toContain("GET /api/private");
      expect(traces).not.toContain("/api/private?amount=942.11");
      expect(received.get("/v1/logs")?.join(" ")).toContain("server.startup");
      const logs = received.get("/v1/logs")?.join(" ") ?? "";
      expect(logs).toContain("api.proxy.failure");
      expect(logs).toContain("server.shutdown");
      expect(logs).toContain("SIGTERM");
      expect(logs).not.toMatch(
        /942\.11|private-header|private-body|private\.example/,
      );
    } finally {
      await new Promise<void>((resolve) => collector.close(() => resolve()));
    }
  });

  it.each([
    ["SIGTERM", 143],
    ["SIGINT", 130],
  ] as const)(
    "waits for %s shutdown before exiting with its conventional code",
    async (signal, exitCode) => {
      const listeners = new Map<string, () => void>();
      const order: string[] = [];
      let finishShutdown!: () => void;
      const target = {
        once: vi.fn((signal: NodeJS.Signals, listener: () => void) => {
          listeners.set(signal, listener);
        }),
        removeListener: vi.fn(),
      };

      installTelemetryShutdownHandlers(
        target as unknown as NodeJS.Process,
        async (handledSignal) => {
          order.push(`shutdown:start:${handledSignal}`);
          await new Promise<void>((resolve) => {
            finishShutdown = resolve;
          });
          order.push(`shutdown:done:${handledSignal}`);
        },
        (code) => order.push(`exit:${code}`),
      );

      expect(listeners.has("SIGTERM")).toBe(true);
      expect(listeners.has("SIGINT")).toBe(true);
      listeners.get(signal)?.();
      listeners.get(signal === "SIGINT" ? "SIGTERM" : "SIGINT")?.();
      await Promise.resolve();
      expect(order).toEqual([`shutdown:start:${signal}`]);
      finishShutdown();
      await new Promise((resolve) => setTimeout(resolve, 0));
      expect(order).toEqual([
        `shutdown:start:${signal}`,
        `shutdown:done:${signal}`,
        `exit:${exitCode}`,
      ]);
    },
  );

  it("bounds shutdown when an SDK flush never settles", async () => {
    vi.useFakeTimers();
    const shutdown = runBoundedShutdown(() => new Promise<void>(() => {}), 25);

    await vi.advanceTimersByTimeAsync(25);
    await expect(shutdown).resolves.toBeUndefined();
  });
});
