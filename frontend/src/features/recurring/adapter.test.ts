import { afterEach, expect, it, vi } from "vitest";
import { installLedgerApi } from "@/test/ledger-api";
import { recurringApi } from "./adapter";
afterEach(() => vi.unstubAllGlobals());
it("uses generated recurring list, decision and reset routes with versions", async () => {
  const requests: Request[] = [];
  installLedgerApi(async (request) => {
    requests.push(request);
    return request.method === "GET"
      ? Response.json({ confirmed: [], likely: [], dismissed: [] })
      : Response.json({
          fingerprint: "f",
          state: "confirmed",
          displayName: null,
          correctedCadence: null,
          isActive: true,
          version: 1,
          eventCount: 1,
        });
  });
  await recurringApi.list(true);
  await recurringApi.put("v1_" + "a".repeat(64), { state: "confirmed" });
  await recurringApi.put("v1_" + "a".repeat(64), {
    state: "confirmed",
    expectedVersion: 1,
    displayName: "Plan",
    correctedCadence: "monthly",
  });
  await recurringApi.reset("v1_" + "a".repeat(64), 2);
  expect(new URL(requests[0].url).searchParams.get("includeDismissed")).toBe(
    "true",
  );
  expect(await requests[1].json()).toEqual({ state: "confirmed" });
  expect(await requests[2].json()).toMatchObject({
    expectedVersion: 1,
    displayName: "Plan",
  });
  expect(new URL(requests[3].url).searchParams.get("version")).toBe("2");
});
