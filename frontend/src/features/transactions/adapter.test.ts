import { afterEach, expect, it, vi } from "vitest";
import { installLedgerApi } from "@/test/ledger-api";
import { transactionApi } from "./adapter";
import { LedgerError } from "@/features/onboarding/adapter";
import { transaction } from "./test-fixtures";
afterEach(() => vi.unstubAllGlobals());
it("sends decimal strings, generated query filters, PATCH versions, and DELETE version query", async () => {
  const requests: Request[] = [];
  installLedgerApi(async (request) => {
    requests.push(request);
    return request.method === "DELETE"
      ? new Response(null, { status: 204 })
      : Response.json(
          request.method === "GET"
            ? { items: [transaction], nextCursor: "next" }
            : transaction,
        );
  });
  expect(
    (
      await transactionApi.list({
        currency: "THB",
        accountId: "a",
        cursor: "next",
        limit: 50,
      })
    ).items[0].amount,
  ).toBe("12345678901234567890.12");
  await transactionApi.create({
    operationId: "b97b5b2e-48c1-4eaa-bcff-50242acfb1bc",
    accountId: "a",
    categoryId: "c",
    transactionType: "expense",
    amount: "0.01",
    occurredOn: "2026-10-11",
    currency: "THB",
  });
  await transactionApi.update(transaction.id, {
    ...transaction,
    version: "9007199254740993",
  });
  await transactionApi.remove({ ...transaction, version: "9007199254740993" });
  expect(new URL(requests[0].url).searchParams.get("currency")).toBe("THB");
  expect(await requests[1].json()).toMatchObject({
    amount: "0.01",
    currency: "THB",
  });
  expect(requests[2].method).toBe("PATCH");
  expect(await requests[2].json()).toMatchObject({
    version: "9007199254740993",
  });
  expect(requests[3].method).toBe("DELETE");
  expect(new URL(requests[3].url).searchParams.get("version")).toBe(
    "9007199254740993",
  );
});
it("preserves server field errors and distinguishes concurrency/network failures", async () => {
  installLedgerApi(async () =>
    Response.json(
      { errors: { amount: ["Must be positive."] } },
      { status: 400 },
    ),
  );
  await expect(transactionApi.list({})).rejects.toMatchObject({
    status: 400,
    fields: { amount: ["Must be positive."] },
  });
  installLedgerApi(async () => Response.json({}, { status: 409 }));
  await expect(transactionApi.get("t")).rejects.toMatchObject({ status: 409 });
  installLedgerApi(async () => {
    throw new Error("offline");
  });
  await expect(transactionApi.list({})).rejects.toBeInstanceOf(LedgerError);
});

it("directs ambiguous creates to retry the same keyed save", async () => {
  installLedgerApi(async () => {
    throw new Error("response lost");
  });

  await expect(
    transactionApi.create({
      operationId: "b97b5b2e-48c1-4eaa-bcff-50242acfb1bc",
      accountId: "a",
      categoryId: "c",
      transactionType: "expense",
      amount: "10",
      occurredOn: "2026-10-13",
    }),
  ).rejects.toMatchObject({
    message:
      "We could not confirm whether this transaction was saved. Retry the same save to recover its result safely.",
  });
});

it.each([null, {}])(
  "keeps a successful status with no authoritative create result ambiguous: %j",
  async (result) => {
    installLedgerApi(async () =>
      result === null
        ? new Response(null, { status: 201 })
        : Response.json(result, { status: 201 }),
    );
    await expect(
      transactionApi.create({
        operationId: "b97b5b2e-48c1-4eaa-bcff-50242acfb1bc",
        accountId: "a",
        categoryId: "c",
        transactionType: "expense",
        amount: "10",
        occurredOn: "2026-10-13",
      }),
    ).rejects.toMatchObject({ ambiguousCreate: true });
  },
);

it("sends a bounded recalculation page through the shared client with its exact operation and incoming cursor", async () => {
  const requests: Request[] = [];
  installLedgerApi(async (request) => {
    requests.push(request);
    return Response.json({
      available: 1,
      sameCurrency: 0,
      stale: 0,
      unavailable: 1,
      failed: 0,
      nextCursor: "next-page",
      targetCurrency: "USD",
    });
  });
  const page = await transactionApi.recalculate({
    operationId: "b97b5b2e-48c1-4eaa-bcff-50242acfb1bc",
    cursor: "incoming-page",
    limit: 50,
  });
  expect(page.targetCurrency).toBe("USD");
  expect(new URL(requests[0].url).pathname).toBe(
    "/api/transactions/normalizations/recalculate",
  );
  expect(await requests[0].json()).toEqual({
    operationId: "b97b5b2e-48c1-4eaa-bcff-50242acfb1bc",
    cursor: "incoming-page",
    limit: 50,
  });
});

it("uses generated classification update, history, and reversal routes", async () => {
  const requests: Request[] = [];
  installLedgerApi(async (request) => {
    requests.push(request);
    if (request.method === "GET")
      return Response.json({ items: [], nextCursor: null });
    return Response.json(transaction);
  });

  await transactionApi.updateClassification(transaction.id, {
    categoryId: "category-2",
    isTaxDeductible: true,
    isReimbursable: false,
    version: transaction.version,
    note: "Personal tax tag",
  });
  await transactionApi.listCorrections(transaction.id, "incoming", 20);
  await transactionApi.reverseCorrection(
    transaction.id,
    "correction-1",
    transaction.version,
    "Undo",
  );

  expect(new URL(requests[0].url).pathname).toBe(
    `/api/transactions/${transaction.id}/classification`,
  );
  expect(await requests[0].json()).toMatchObject({
    isTaxDeductible: true,
    note: "Personal tax tag",
  });
  expect(new URL(requests[1].url).searchParams.get("cursor")).toBe("incoming");
  expect(new URL(requests[1].url).searchParams.get("limit")).toBe("20");
  expect(new URL(requests[2].url).pathname).toContain(
    "/corrections/correction-1/reverse",
  );
  expect(await requests[2].json()).toEqual({
    version: transaction.version,
    note: "Undo",
  });
});
