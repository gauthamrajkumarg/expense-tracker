import { describe, expect, it } from "vitest";

import { normalizeServerEvent } from "./server-events";

describe("normalizeServerEvent", () => {
  it("exports only bounded auth operation, category and duration", () => {
    expect(
      normalizeServerEvent({
        type: "auth.operation",
        operation: "refresh",
        category: "success",
        durationMs: 12.5,
        token: "private-token",
        cookie: "private-cookie",
        subject: "private-subject",
        state: "private-state",
        email: "private-email",
      }),
    ).toEqual({
      name: "auth.operation",
      attributes: {
        component: "web",
        operation: "refresh",
        category: "success",
        duration_ms: 12.5,
      },
    });
    for (const durationMs of [-1, Infinity, NaN, 300001]) {
      expect(
        normalizeServerEvent({
          type: "auth.operation",
          operation: "refresh",
          category: "success",
          durationMs,
        }),
      ).toBeUndefined();
    }
    expect(
      normalizeServerEvent({
        type: "auth.operation",
        operation: "private-code",
        category: "success",
        durationMs: 1,
      }),
    ).toBeUndefined();
    expect(
      normalizeServerEvent({
        type: "auth.operation",
        operation: "refresh",
        category: "private-body",
        durationMs: 1,
      }),
    ).toBeUndefined();
  });
  it("keeps only the allowlisted fields for a proxy failure", () => {
    const normalized = normalizeServerEvent({
      type: "api.proxy.failure",
      method: "POST",
      failureKind: "upstream_unavailable",
      amount: 892.15,
      authorization: "private-header",
      body: "private-body",
      API_BASE_URL: "https://private.example",
    });

    expect(normalized).toEqual({
      name: "api.proxy.failure",
      attributes: {
        component: "web",
        method: "POST",
        failure_kind: "upstream_unavailable",
      },
    });
    expect(JSON.stringify(normalized)).not.toMatch(
      /892\.15|private-header|private-body|private\.example/,
    );
  });

  it("rejects unknown event and field values", () => {
    expect(normalizeServerEvent({ type: "anything", secret: "value" })).toBe(
      undefined,
    );
    expect(
      normalizeServerEvent({
        type: "api.proxy.failure",
        method: "CONNECT",
        failureKind: "upstream_unavailable",
      }),
    ).toBeUndefined();
  });

  it("allows only a bounded signal value for shutdown lifecycle events", () => {
    expect(
      normalizeServerEvent({
        type: "server.shutdown",
        signal: "SIGTERM",
        environment: "private-environment-value",
      }),
    ).toEqual({
      name: "server.shutdown",
      attributes: { component: "web", signal: "SIGTERM" },
    });
    expect(
      normalizeServerEvent({ type: "server.shutdown", signal: "SIGHUP" }),
    ).toBeUndefined();
  });
});
