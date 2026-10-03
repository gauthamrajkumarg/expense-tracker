import { expect, it, vi } from "vitest";
import { createApiClient } from "./client";
import { config } from "../test/fixtures";
it("sanitizes local cleanup errors when the API returns terminal authentication failure", async () => {
  const api = createApiClient(
    config,
    async () => "valid",
    async () => new Response(null, { status: 401 }),
    async () => {
      throw new Error("private cleanup details");
    },
  );
  await expect(api.apiFetch("/api/status")).rejects.toThrow(
    "API request could not be completed.",
  );
});
it("uses a single validated bearer and strips caller identity/cookie/forwarding/token headers", async () => {
  let request!: Request;
  const api = createApiClient(
    config,
    async () => "valid.access",
    async (input) => {
      request = input as Request;
      return Response.json({ ok: true });
    },
  );
  await api.apiFetch("/api/status", {
    headers: {
      Authorization: "evil",
      Cookie: "private",
      "X-User-Id": "evil",
      "X-Forwarded-Host": "evil",
      "X-Access-Token": "evil",
      Forwarded: "evil",
      Accept: "application/json",
    },
  });
  expect(Object.fromEntries(request.headers)).toEqual({
    authorization: "Bearer valid.access",
    accept: "application/json",
  });
  expect(request.redirect).toBe("manual");
});
it.each([
  "https://evil/api/status",
  "//evil/api/status",
  "/api/../private",
  "/api/%2e%2e/private",
  "/api/status?access_token=secret",
  "/api/status#private",
  "/other",
  "/api\\status",
  "/api/%252e%252e/private",
])("rejects unsafe API path %s before transport", async (path) => {
  const network = vi.fn();
  await expect(
    createApiClient(config, async () => "valid", network).apiFetch(path),
  ).rejects.toThrow("API request could not be completed.");
  expect(network).not.toHaveBeenCalled();
});
it("rejects missing/malformed access token without a request", async () => {
  for (const token of [null, "", "evil\r\nCookie:secret"]) {
    const network = vi.fn();
    await expect(
      createApiClient(config, async () => token, network).apiFetch(
        "/api/status",
      ),
    ).rejects.toThrow();
    expect(network).not.toHaveBeenCalled();
  }
});
it("sanitizes redirects and API errors without retrying a mutation", async () => {
  for (const status of [302, 401, 403, 503]) {
    const network = vi.fn(
      async () =>
        new Response("private-token", {
          status,
          headers: { Location: "https://evil", "Set-Cookie": "secret" },
        }),
    );
    await expect(
      createApiClient(config, async () => "valid", network).apiFetch(
        "/api/status",
        { method: "POST" },
      ),
    ).rejects.toThrow("API request could not be completed.");
    expect(network).toHaveBeenCalledOnce();
  }
});
it("bounds and cancels stalled API calls", async () => {
  let request!: Request;
  const api = createApiClient(
    config,
    async () => "valid",
    async (input) => {
      request = input as Request;
      return new Promise(() => {});
    },
  );
  await expect(api.apiFetch("/api/status")).rejects.toThrow();
  expect(request.signal.aborted).toBe(true);
});
