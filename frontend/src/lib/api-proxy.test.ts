import { describe, expect, it, vi } from "vitest";
import { createServer } from "node:http";
import type { AddressInfo } from "node:net";
import { gzipSync } from "node:zlib";

import {
  createUpstreamUrl,
  filterProxyHeaders,
  proxyApiRequest,
} from "./api-proxy";

describe("createUpstreamUrl", () => {
  it("preserves the same-origin API path and query at the configured runtime origin", () => {
    expect(
      createUpstreamUrl(
        new URL("https://api.example/gateway"),
        "https://web.example/api/transactions/a%20b?period=month&tag=x%2Fy",
      ).toString(),
    ).toBe(
      "https://api.example/gateway/api/transactions/a%20b?period=month&tag=x%2Fy",
    );
  });
});

describe("filterProxyHeaders", () => {
  it("filters host, standard hop-by-hop headers, and Connection-nominated headers", () => {
    const headers = filterProxyHeaders(
      new Headers({
        host: "browser.example",
        connection: "keep-alive, x-private-hop",
        "keep-alive": "timeout=5",
        "x-private-hop": "remove-me",
        authorization: "forward-for-api",
        "content-type": "application/json",
      }),
    );

    expect([...headers.keys()]).toEqual(["authorization", "content-type"]);
    expect(headers.get("authorization")).toBe("forward-for-api");
  });
});

describe("proxyApiRequest", () => {
  it("forwards decompressed upstream bytes without stale representation headers", async () => {
    const originalBody = Buffer.from("decompressed API response");
    const compressedBody = gzipSync(originalBody);
    const upstream = createServer((_request, response) => {
      response.writeHead(200, {
        "content-type": "text/plain",
        "content-encoding": "gzip",
        "content-length": String(compressedBody.length),
        "content-md5": "stale-md5",
        digest: "md5=stale-digest",
      });
      response.end(compressedBody);
    });
    const port = await new Promise<number>((resolve) => {
      upstream.listen(0, "127.0.0.1", () =>
        resolve((upstream.address() as AddressInfo).port),
      );
    });

    try {
      const response = await proxyApiRequest(
        new Request("http://web.example/api/transactions"),
        { ...process.env, API_BASE_URL: `http://127.0.0.1:${port}` },
      );

      expect(response.status).toBe(200);
      expect(await response.text()).toBe(originalBody.toString());
      expect(response.headers.get("content-encoding")).toBeNull();
      expect(response.headers.get("content-length")).toBeNull();
      expect(response.headers.get("content-md5")).toBeNull();
      expect(response.headers.get("digest")).toBeNull();
    } finally {
      await new Promise<void>((resolve) => upstream.close(() => resolve()));
    }
  });

  it("forwards method, body, path, query, and filtered headers", async () => {
    let upstreamInput = "";
    let upstreamInit: RequestInit | undefined;
    const fetcher = vi.fn(
      async (input: RequestInfo | URL, init?: RequestInit) => {
        upstreamInput = String(input);
        upstreamInit = init;
        return new Response("created", {
          status: 201,
          headers: {
            connection: "x-private-response",
            "x-private-response": "remove-me",
            "content-type": "text/plain",
          },
        });
      },
    );
    const request = new Request(
      "https://web.example/api/transactions/42?month=2026-09",
      {
        method: "POST",
        headers: {
          connection: "x-private-request",
          "x-private-request": "remove-me",
          host: "spoofed.example",
          authorization: "token-for-api",
          "content-type": "application/json",
        },
        body: JSON.stringify({ amount: 42 }),
      },
    );

    const response = await proxyApiRequest(
      request,
      { ...process.env, API_BASE_URL: "http://api:8080/gateway/" },
      fetcher,
    );

    expect(upstreamInput).toBe(
      "http://api:8080/gateway/api/transactions/42?month=2026-09",
    );
    expect(upstreamInit?.method).toBe("POST");
    expect(upstreamInit?.body).toBeInstanceOf(ReadableStream);
    expect(new Headers(upstreamInit?.headers).get("host")).toBeNull();
    expect(
      new Headers(upstreamInit?.headers).get("x-private-request"),
    ).toBeNull();
    expect(new Headers(upstreamInit?.headers).get("authorization")).toBe(
      "token-for-api",
    );
    expect(response.status).toBe(201);
    expect(response.headers.get("x-private-response")).toBeNull();
    expect(await response.text()).toBe("created");
  });

  it("returns a safe configuration error at runtime when API_BASE_URL is missing", async () => {
    const fetcher = vi.fn();
    const response = await proxyApiRequest(
      new Request("https://web.example/api/status"),
      { ...process.env, API_BASE_URL: undefined },
      fetcher,
    );

    expect(response.status).toBe(503);
    expect(await response.json()).toEqual({
      error: "API proxy is not configured",
    });
    expect(fetcher).not.toHaveBeenCalled();
  });

  it("does not expose upstream failure details to the browser", async () => {
    const response = await proxyApiRequest(
      new Request("https://web.example/api/status"),
      { ...process.env, API_BASE_URL: "http://private-api:8080" },
      vi.fn(async () => {
        throw new Error("private-host and upstream-token");
      }),
    );

    expect(response.status).toBe(502);
    const errorBody = await response.text();
    expect(JSON.parse(errorBody)).toEqual({
      error: "Upstream API unavailable",
    });
    expect(errorBody).not.toMatch(/private-host|upstream-token/);
  });

  it("does not expose a private upstream redirect or its response body", async () => {
    const cancelBody = vi.fn();
    const response = await proxyApiRequest(
      new Request("https://web.example/api/status"),
      { ...process.env, API_BASE_URL: "http://private-api:8080" },
      vi.fn(async () => {
        const body = new ReadableStream({ cancel: cancelBody });
        return new Response(body, {
          status: 302,
          headers: { location: "http://private-api:8080/internal" },
        });
      }),
    );

    expect(response.status).toBe(502);
    const errorBody = await response.text();
    expect(errorBody).toBe(
      JSON.stringify({ error: "Upstream API unavailable" }),
    );
    expect(errorBody).not.toMatch(/private-api|private redirect/);
    expect(cancelBody).toHaveBeenCalledOnce();
  });
});

