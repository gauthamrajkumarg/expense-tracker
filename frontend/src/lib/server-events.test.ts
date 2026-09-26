import { describe, expect, it } from "vitest";

import { normalizeServerEvent } from "./server-events";

describe("normalizeServerEvent", () => {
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

