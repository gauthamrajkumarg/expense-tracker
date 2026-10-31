import { afterEach, expect, it, vi } from "vitest";
import { installLedgerApi } from "@/test/ledger-api";
import {
  OrganizationError,
  applyRule,
  disableRule,
  listRules,
  previewRule,
  saveRule,
} from "./adapter";
import type { RuleDraft } from "./types";

const draft: RuleDraft = {
  name: "Coffee",
  matchField: "merchant",
  matchText: "Cafe",
  transactionType: "expense",
  categoryId: "category-1",
  priority: 10,
};

afterEach(() => vi.unstubAllGlobals());

it("uses only the generated categorization endpoints and never stores rule text", async () => {
  const requests: Request[] = [];
  const storage = { setItem: vi.fn() };
  vi.stubGlobal("localStorage", storage);
  installLedgerApi(async (request) => {
    requests.push(request);
    const path = new URL(request.url).pathname;
    if (request.method === "GET") return Response.json([]);
    if (path.endsWith("/preview"))
      return Response.json({
        rule: {
          ...draft,
          id: "rule-1",
          isEnabled: true,
          createdAt: "2026-10-01T00:00:00Z",
          updatedAt: "2026-10-01T00:00:00Z",
          version: 1,
        },
        totalMatches: 2,
        sample: [],
      });
    if (path.endsWith("/apply"))
      return Response.json({
        ruleId: "rule-1",
        matchedCount: 2,
        appliedCount: 2,
      });
    return Response.json(
      {
        ...draft,
        id: "rule-1",
        isEnabled: request.method !== "DELETE",
        createdAt: "2026-10-01T00:00:00Z",
        updatedAt: "2026-10-01T00:00:00Z",
        version: 1,
      },
      { status: request.method === "POST" ? 201 : 200 },
    );
  });

  await listRules();
  await previewRule(draft);
  const saved = await saveRule(draft);
  await saveRule(draft, saved);
  await applyRule(saved.id);
  await disableRule(saved);

  expect(
    requests.map((request) => [request.method, new URL(request.url).pathname]),
  ).toEqual([
    ["GET", "/api/categorization-rules"],
    ["POST", "/api/categorization-rules/preview"],
    ["POST", "/api/categorization-rules"],
    ["PATCH", "/api/categorization-rules/rule-1"],
    ["POST", "/api/categorization-rules/rule-1/apply"],
    ["DELETE", "/api/categorization-rules/rule-1"],
  ]);
  expect(storage.setItem).not.toHaveBeenCalled();
});

it("maps validation problems and preserves abort errors for stale requests", async () => {
  installLedgerApi(async () =>
    Response.json(
      { errors: { matchText: ["Enter matching text."] } },
      { status: 400 },
    ),
  );
  await expect(previewRule(draft)).rejects.toMatchObject<
    Partial<OrganizationError>
  >({
    status: 400,
    fields: { matchText: ["Enter matching text."] },
  });

  const controller = new AbortController();
  controller.abort();
  await expect(listRules(controller.signal)).rejects.toMatchObject({
    name: "AbortError",
  });
});
