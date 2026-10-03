import { expect, it, vi } from "vitest";
vi.mock("expo/fetch", () => ({
  fetch: vi.fn(async () => new Response(null, { status: 204 })),
}));
import { fetch as expoFetch } from "expo/fetch";
import { nativeNetwork } from "./native-network";
it("enforces native manual redirects and cookie omission even for Request inputs", async () => {
  const request = new Request("https://example.test/api/status");
  await nativeNetwork(request);
  expect(expoFetch).toHaveBeenCalledWith(request, {
    redirect: "manual",
    credentials: "omit",
  });
});
