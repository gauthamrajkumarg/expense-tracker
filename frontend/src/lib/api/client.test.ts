import { afterEach, expect, it, vi } from "vitest";

import { apiClient } from "./client";

class BrowserRequest extends Request {
  constructor(input: RequestInfo | URL, init?: RequestInit) {
    super(new URL(String(input), "https://web.example"), init);
  }
}

afterEach(() => {
  vi.unstubAllEnvs();
});

it("requests the generated status route through the same-origin proxy", async () => {
  vi.stubEnv("API_BASE_URL", "https://private-api.example/internal");
  let requestedUrl = "";
  const browserFetch: typeof fetch = async (input) => {
    requestedUrl = input instanceof Request ? input.url : String(input);
    return Response.json({ service: "ExpenseTracker.Api", status: "running" });
  };

  const { data, error } = await apiClient.GET("/api/status", {
    Request: BrowserRequest,
    fetch: browserFetch,
  });

  expect(new URL(requestedUrl).origin).toBe("https://web.example");
  expect(new URL(requestedUrl).pathname).toBe("/api/status");
  expect(requestedUrl).not.toContain(process.env.API_BASE_URL);
  expect(error).toBeUndefined();
  expect(data).toEqual({ service: "ExpenseTracker.Api", status: "running" });
});
