import { expect, type Page, type Locator } from "@playwright/test";
import type { components } from "../src/lib/api/generated/schema";

type Schemas = components["schemas"];
const stamp = "2026-10-11T00:00:00Z";
export const accountName = "SyntheticEverydayInternationalAccount".repeat(2);
export const categoryName = "SyntheticTranslatedLikeEverydayExpenses".repeat(2);
export const longNote = "SyntheticMerchantWithoutWhitespace".repeat(8);
const account: Schemas["FinancialAccountResponse"] = {
  id: "synthetic-account",
  name: accountName,
  type: "bank",
  currency: "THB",
  openingBalance: "12345678901234567890.12",
  status: "active",
  createdAt: stamp,
  updatedAt: stamp,
  version: 1,
};
const category: Schemas["CategoryResponse"] = {
  id: "synthetic-category",
  name: categoryName,
  transactionType: "expense",
  icon: "utensils",
  colorToken: "orange",
  isSystemDefault: true,
  status: "active",
  createdAt: stamp,
  updatedAt: stamp,
  version: 1,
};
const transaction: Schemas["TransactionResponse"] = {
  id: "synthetic-transaction",
  accountId: account.id,
  categoryId: category.id,
  transactionType: "expense",
  amount: "12345678901234567890.12",
  currency: "THB",
  occurredOn: "2026-10-11",
  note: longNote,
  createdAt: stamp,
  updatedAt: stamp,
  version: 1,
};
const explicit = (value: string) => ({
  value,
  source: "explicit",
  confidence: "high",
  warning: null,
});
const unresolved = {
  value: null,
  source: "unresolved",
  confidence: "none",
  warning: "Choose a value before saving.",
};
export async function installLedger(
  page: Page,
  options: { signedOut?: boolean; unsupported?: boolean; busy?: boolean } = {},
) {
  await page.clock.setFixedTime("2026-10-11T12:00:00Z");
  const writes: { method: string; path: string; body: unknown }[] = [];
  const reads: string[] = [];
  const unexpected: string[] = [];
  page.on("pageerror", () => unexpected.push("browser runtime error"));
  let rows = [{ ...transaction }];
  let authenticated = !options.signedOut;
  // All application transport remains real, including the generated client.
  // Only external HTTP dependencies are replaced; no cookies or bearer tokens.
  await page.route("**/*", async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    if (url.origin !== "http://127.0.0.1:3100") {
      unexpected.push("external network");
      return route.abort();
    }
    const path = url.pathname;
    const method = request.method();
    const json = (body: unknown, status = 200) =>
      route.fulfill({
        status,
        contentType: "application/json",
        body: JSON.stringify(body),
      });
    if (path === "/auth/session") return json({ authenticated });
    if (path === "/auth/login") {
      authenticated = true;
      return route.fulfill({ status: 302, headers: { location: "/" } });
    }
    if (!path.startsWith("/api/")) return route.continue();
    if (method === "GET") reads.push(url.pathname + url.search);
    else writes.push({ method, path, body: request.postDataJSON() });
    if (method === "GET" && path === "/api/profile")
      return json({
        id: "synthetic-profile",
        displayName: "SyntheticPerson",
        email: "fixture@example.test",
        homeCurrency: "THB",
        createdAt: stamp,
        updatedAt: stamp,
        version: 1,
      } satisfies Schemas["UserProfileResponse"]);
    if (method === "GET" && path === "/api/accounts") return json([account]);
    if (method === "GET" && path === "/api/categories") return json([category]);
    if (path === "/api/transactions/interpret" && method === "POST") {
      if (options.busy) return json({ title: "Busy", status: 429 }, 429);
      const draft: Schemas["TransactionDraft"] = {
        amount: explicit("12.50"),
        currency: explicit("THB"),
        transactionType: explicit("expense"),
        occurredOn: explicit("2026-10-11"),
        accountId: {
          ...explicit(account.id),
          source: "rule",
          confidence: "medium",
          warning: "Verify account.",
        },
        categoryId: {
          ...explicit(category.id),
          source: "history",
          confidence: "medium",
          warning: "Verify category.",
        },
        merchant: explicit("Synthetic Cafe"),
        requiresReview: true,
        unsupported: false,
        warnings: ["Review every field."],
      };
      if (options.unsupported) {
        for (const key of [
          "amount",
          "currency",
          "transactionType",
          "occurredOn",
          "accountId",
          "categoryId",
          "merchant",
        ] as const)
          draft[key] = unresolved;
        draft.unsupported = true;
      }
      return json(draft);
    }
    if (path === "/api/transactions" && method === "GET")
      return json({
        items: rows,
        nextCursor: null,
      } satisfies Schemas["TransactionPageResponse"]);
    if (path === "/api/transactions" && method === "POST") {
      const body =
        request.postDataJSON() as Schemas["CreateTransactionRequest"];
      if (body.amount === "0")
        return json(
          {
            title: "Validation",
            status: 400,
            errors: {
              amount: [
                "Synthetic validation: enter a positive decimal amount and review the account currency before saving this transaction.",
              ],
            },
          },
          400,
        );
      const saved = {
        ...transaction,
        ...body,
        id: "synthetic-created",
        currency: "THB",
        version: 1,
      };
      rows = [saved, ...rows];
      return json(saved, 201);
    }
    if (
      path === "/api/transactions/synthetic-transaction" &&
      method === "PATCH"
    ) {
      const body =
        request.postDataJSON() as Schemas["UpdateTransactionRequest"];
      const saved = { ...transaction, ...body, currency: "THB", version: 2 };
      rows = rows.map((row) => (row.id === saved.id ? saved : row));
      return json(saved);
    }
    if (
      path === "/api/transactions/synthetic-transaction" &&
      method === "DELETE"
    ) {
      rows = rows.filter((row) => row.id !== transaction.id);
      return route.fulfill({ status: 204 });
    }
    unexpected.push(`${method} ${path}`);
    return json({ title: "Unexpected synthetic request", status: 500 }, 500);
  });
  return { writes, reads, unexpected };
}
export async function openLedger(page: Page) {
  await page.goto("/");
  await expect(
    page.getByRole("button", { name: "Add transaction", exact: true }),
  ).toBeEnabled();
  await expect(
    page.getByText(longNote).filter({ visible: true }),
  ).toBeVisible();
}
export async function noOverflow(page: Page) {
  const size = await page.evaluate(() => ({
    scroll: document.documentElement.scrollWidth,
    client: document.documentElement.clientWidth,
  }));
  expect(
    size.scroll,
    `document horizontal overflow: ${JSON.stringify(size)}`,
  ).toBeLessThanOrEqual(size.client);
}
export async function reachable(control: Locator, page: Page) {
  await control.focus();
  await control.scrollIntoViewIfNeeded();
  await expect(control).toBeVisible();
  const box = await control.boundingBox();
  expect(box).not.toBeNull();
  expect(box!.width).toBeGreaterThanOrEqual(44);
  expect(box!.height).toBeGreaterThanOrEqual(44);
  expect(box!.x).toBeGreaterThanOrEqual(0);
  expect(box!.x + box!.width).toBeLessThanOrEqual(
    page.viewportSize()!.width + 1,
  );
  const hit = await control.evaluate((el) => {
    const rect = el.getBoundingClientRect();
    const top = document.elementFromPoint(
      rect.x + rect.width / 2,
      rect.y + rect.height / 2,
    );
    return {
      reachable: el.contains(top),
      control: el.getAttribute("id") ?? el.textContent,
      top: top?.tagName,
      topText: top?.textContent?.slice(0, 80),
      x: rect.x,
      y: rect.y,
    };
  });
  expect(hit.reachable, JSON.stringify(hit)).toBe(true);
}
export async function tabTo(page: Page, target: Locator, reverse = false) {
  for (let i = 0; i < 80; i++) {
    if (await target.evaluate((el) => el === document.activeElement)) return;
    await page.keyboard.press(reverse ? "Shift+Tab" : "Tab");
  }
  throw new Error("Control is not keyboard reachable within 80 tabs");
}
export async function fillTransaction(dialog: Locator, amount = "18.75") {
  await dialog.getByLabel("Type", { exact: true }).selectOption("expense");
  await dialog.getByLabel("Amount", { exact: true }).fill(amount);
  await dialog
    .getByLabel("Account", { exact: true })
    .selectOption("synthetic-account");
  await dialog
    .getByLabel("Category", { exact: true })
    .selectOption("synthetic-category");
  await dialog.getByLabel("Date", { exact: true }).fill("2026-10-11");
  await dialog
    .getByLabel("Note (optional)")
    .fill("Synthetic corrected merchant");
}
