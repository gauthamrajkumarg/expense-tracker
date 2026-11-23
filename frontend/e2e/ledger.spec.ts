import { test, expect } from "@playwright/test";
import { createRequire } from "node:module";
import { readFileSync } from "node:fs";
import type { AxeResults } from "axe-core";
import {
  installLedger,
  openLedger,
  noOverflow,
  reachable,
  fillTransaction,
  tabTo,
  accountName,
  categoryName,
  longNote,
  accountId,
  categoryId,
  transactionId,
  ruleId,
} from "./ledger-fixture";

const axeSource = readFileSync(
  createRequire(import.meta.url).resolve("axe-core/axe.min.js"),
  "utf8",
);
for (const width of [320, 1440]) {
  test(`profile/account maintenance and archived historical labels at ${width}px`, async ({
    page,
  }) => {
    await page.setViewportSize({ width, height: 900 });
    const api = await installLedger(page);
    await openLedger(page);
    await page
      .getByRole("button", { name: "Add transaction", exact: true })
      .click();
    const create = page.getByRole("dialog", {
      name: "Add transaction",
      exact: true,
    });
    await fillTransaction(create);
    await create
      .getByRole("button", { name: "Save transaction", exact: true })
      .click();
    await expect(create).toBeHidden();
    await page.goto("/settings/profile");
    await page.getByText("Edit profile", { exact: true }).click();
    await page
      .getByLabel("Display name", { exact: true })
      .fill("Synthetic Updated");
    await page.getByLabel("Home currency", { exact: true }).fill("USD");
    await page.getByRole("button", { name: "Save profile" }).click();
    await expect(
      page.getByRole("heading", { level: 1, name: "Profile" }),
    ).toBeVisible();
    await page.goto("/accounts");
    await page
      .getByRole("button", { name: `Manage ${accountName}`, exact: true })
      .click();
    const form = page.getByRole("form", { name: "Account maintenance" });
    await form
      .getByLabel("Account name", { exact: true })
      .fill("Synthetic renamed account");
    await form.getByRole("button", { name: "Save account name" }).click();
    await expect(
      page
        .getByRole("heading", {
          name: "Synthetic renamed account",
          exact: true,
        })
        .last(),
    ).toBeVisible();
    await form.getByRole("button", { name: "Archive account" }).click();
    await accessibility(page);
    await noOverflow(page);
    await page.getByRole("button", { name: "Confirm archive" }).click();
    await page.goto("/categories");
    await page
      .getByRole("button", { name: `Archive ${categoryName}`, exact: true })
      .click();
    await expect(
      page.getByText("Category archived.", { exact: true }),
    ).toBeVisible();
    await page.goto("/transactions");
    const history =
      width < 1024
        ? page.getByRole("list", { name: "Transaction cards" })
        : page.getByRole("table", { name: "Transaction history" });
    await expect(
      history.getByText("Synthetic renamed account", { exact: true }).first(),
    ).toBeVisible();
    await expect(
      history.getByText(categoryName, { exact: true }).first(),
    ).toBeVisible();
    await expect(history).toContainText("Synthetic merchant");
    await expect(history).toContainText("Synthetic corrected merchant");
    await page
      .getByRole("button", { name: "Add transaction", exact: true })
      .click();
    const editor = page.getByRole("dialog", {
      name: "Add transaction",
      exact: true,
    });
    await expect(
      editor
        .getByLabel("Account", { exact: true })
        .locator(`option[value="${accountId}"]`),
    ).toHaveCount(0);
    await expect(
      editor
        .getByLabel("Category", { exact: true })
        .locator(`option[value="${categoryId}"]`),
    ).toHaveCount(0);
    await noOverflow(page);
    expect(api.unexpected).toEqual([]);
  });
}
async function accessibility(page: import("@playwright/test").Page) {
  await page.addScriptTag({ content: axeSource });
  const results = await page.evaluate(async () => {
    const axe = (
      window as unknown as {
        axe: { run: (options: unknown) => Promise<AxeResults> };
      }
    ).axe;
    return axe.run({
      runOnly: {
        type: "tag",
        values: ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"],
      },
    });
  });
  expect(
    results.violations.map((item) => ({
      id: item.id,
      impact: item.impact,
      targets: item.nodes.map((node) => node.target),
      details: item.nodes.map((node) => node.failureSummary),
    })),
  ).toEqual([]);
}

for (const width of [320, 390, 768, 1024, 1440, 1920]) {
  test(`normalization provenance, confirmed partial resume, and 200% text at ${width}px`, async ({
    page,
  }) => {
    await page.setViewportSize({ width, height: 900 });
    await page.emulateMedia({ reducedMotion: "reduce" });
    const api = await installLedger(page, {
      normalization: "basis-changed",
      recalculation: "partial",
    });
    await openLedger(page);
    const ledger =
      width < 1024
        ? page.getByRole("list", { name: "Transaction cards" })
        : page.getByRole("table", { name: "Transaction history" });
    const unavailable = ledger
      .locator(width < 1024 ? "li" : "tr")
      .filter({ hasText: "Synthetic unavailable rate" });
    await expect(unavailable.getByLabel("Expense: JPY 12.345")).toBeVisible();
    await expect(
      unavailable.getByText("Unavailable", { exact: true }),
    ).toBeVisible();
    await expect(unavailable.getByText("No normalized amount")).toBeVisible();
    await expect(ledger.getByLabel("Previous basis: THB 123.45")).toBeVisible();
    await expect(ledger.getByText(/Current home currency: USD/)).toBeVisible();
    const disclosure = ledger
      .getByRole("button", { name: "Conversion details" })
      .first();
    await tabTo(page, disclosure);
    await page.keyboard.press("Enter");
    const details = disclosure.locator("..");
    await expect(details).toHaveAttribute("open", "");
    await expect(
      details.getByText("2026-10-11", { exact: true }),
    ).toBeVisible();
    await expect(details.getByText("1 THB = 1 THB")).toBeVisible();
    await page.evaluate(() => {
      document.documentElement.style.fontSize = "200%";
    });
    await noOverflow(page);
    const panel = page.getByRole("region", {
      name: "Recalculate normalized values",
    });
    await reachable(
      panel.getByRole("button", { name: "Recalculate values" }),
      page,
    );
    const panelHeading = panel.getByRole("heading", {
      name: "Recalculate normalized values",
    });
    await tabTo(
      page,
      panel.getByRole("button", { name: "Recalculate values" }),
    );
    await page.keyboard.press("Enter");
    await expect(panelHeading).toBeFocused();
    await tabTo(
      page,
      panel.getByRole("button", { name: "Cancel", exact: true }),
    );
    await page.keyboard.press("Enter");
    await expect(panelHeading).toBeFocused();
    await page.keyboard.press("Tab");
    await expect(
      panel.getByRole("button", { name: "Recalculate values" }),
    ).toBeFocused();
    await page.keyboard.press("Enter");
    await expect(panelHeading).toBeFocused();
    expect(
      api.writes.filter(
        (write) =>
          write.path === "/api/transactions/normalizations/recalculate",
      ),
    ).toHaveLength(0);
    await expect(panel).toContainText("all your transactions");
    await reachable(
      panel.getByRole("button", { name: "Confirm recalculation" }),
      page,
    );
    await tabTo(
      page,
      panel.getByRole("button", { name: "Confirm recalculation" }),
    );
    await page.keyboard.press("Enter");
    await expect(panelHeading).toBeFocused();
    await expect(panel.getByText("Failed: 1")).toBeVisible();
    await expect(panel.getByText("Available: 1")).toBeVisible();
    await expect(panelHeading).toBeFocused();
    await tabTo(page, panel.getByRole("button", { name: "Retry same page" }));
    await page.keyboard.press("Enter");
    await expect(panelHeading).toBeFocused();
    await expect(panel.getByText("Failed: 0")).toBeVisible();
    await tabTo(
      page,
      panel.getByRole("button", { name: "Continue to next page" }),
    );
    await page.keyboard.press("Enter");
    await expect(panelHeading).toBeFocused();
    await expect(
      panel.getByText("This recalculation is complete."),
    ).toBeVisible();
    await expect(panelHeading).toBeFocused();
    await expect(ledger.getByLabel("Normalized: USD 12.34")).toBeVisible();
    const recalculations = api.writes.filter(
      (write) => write.path === "/api/transactions/normalizations/recalculate",
    );
    expect(recalculations).toHaveLength(3);
    expect(recalculations[1].body).toEqual(recalculations[0].body);
    expect(recalculations[2].body).toMatchObject({
      operationId: (recalculations[0].body as { operationId: string })
        .operationId,
      cursor: "next-page",
      limit: 50,
    });
    expect(api.unexpected).toEqual([]);
    await noOverflow(page);
  });
  test.describe(`${width}px product`, () => {
    test.use({ viewport: { width, height: 900 }, reducedMotion: "reduce" });
    test("WCAG automated checks cover light/dark workspace and editor", async ({
      page,
    }) => {
      const api = await installLedger(page);
      await openLedger(page);
      expect(
        await page
          .getByRole("button", { name: "Add transaction", exact: true })
          .evaluate((el) => getComputedStyle(el).transitionDuration),
      ).toBe("0s");
      await expect(page.getByRole("main")).toHaveCount(1);
      await expect(page.getByRole("banner")).toHaveCount(1);
      await accessibility(page);
      await page.evaluate(() => {
        document.documentElement.classList.remove("light");
        document.documentElement.classList.add("dark");
      });
      await accessibility(page);
      await page
        .getByRole("button", { name: "Add transaction", exact: true })
        .click();
      await expect(
        page.getByRole("dialog", { name: "Add transaction", exact: true }),
      ).toBeVisible();
      await accessibility(page);
      expect(api.unexpected).toEqual([]);
    });
    test("long content, filters, nav, validation and adaptive add/edit/delete remain reachable", async ({
      page,
    }) => {
      const api = await installLedger(page);
      await openLedger(page);
      await noOverflow(page);
      const nav = page.getByRole("navigation", {
        name: width < 1024 ? "Mobile primary" : "Desktop primary",
      });
      for (const name of ["Transactions", "Accounts", "Categories"]) {
        const link = nav.getByRole("link", { name });
        await reachable(link, page);
        await link.click();
        await expect(page).toHaveURL(new RegExp(`/${name.toLowerCase()}$`));
      }
      await nav.getByRole("link", { name: "Transactions" }).click();
      const list =
        width < 1024
          ? page.getByRole("list", { name: "Transaction cards" })
          : page.getByRole("table", { name: "Transaction history" });
      await expect(list).toBeVisible();
      await expect(list.getByText(accountName, { exact: true })).toBeVisible();
      await expect(list.getByText(categoryName, { exact: true })).toBeVisible();
      await expect(list.getByText(longNote, { exact: true })).toBeVisible();
      await expect(list).toContainText("THB");
      await expect(list).toContainText("Expense");
      await expect(
        list.getByLabel("Expense: THB 12345678901234567890.12"),
      ).toBeVisible();
      await expect(list.getByText("2026-10-11", { exact: true })).toBeVisible();
      await reachable(page.getByLabel("Quick Entry", { exact: true }), page);
      if (width < 768) {
        await page.getByRole("button", { name: "Open filters" }).click();
        await expect(
          page.getByRole("dialog", { name: "Filter transactions" }),
        ).toBeVisible();
        await accessibility(page);
      }
      for (const label of [
        "Filter account",
        "Filter type",
        "Filter category",
        "Filter currency",
        "From date",
        "To date",
        "Search merchant or note",
      ]) {
        await reachable(page.getByLabel(label), page);
      }
      await page.getByLabel("Filter account").selectOption(accountId);
      await expect(page).toHaveURL(new RegExp(`accountId=${accountId}`));
      await expect
        .poll(() =>
          api.reads.some((url) => url.includes(`accountId=${accountId}`)),
        )
        .toBe(true);
      await page.getByRole("button", { name: "Clear filters" }).click();
      if (width < 768) {
        await page.keyboard.press("Escape");
        await expect(
          page.getByRole("button", { name: "Open filters" }),
        ).toBeFocused();
      }
      const add = page.getByRole("button", {
        name: "Add transaction",
        exact: true,
      });
      await reachable(add, page);
      await add.click();
      const dialog = page.getByRole("dialog", {
        name: "Add transaction",
        exact: true,
      });
      await expect(dialog).toBeVisible();
      const box = await dialog.boundingBox();
      expect(box!.width).toBe(width < 1024 ? width : 576);
      expect(box!.x).toBe(width < 1024 ? 0 : width - 576);
      await dialog
        .getByRole("button", { name: "Save transaction", exact: true })
        .click();
      await expect(dialog.getByLabel("Amount", { exact: true })).toBeFocused();
      expect(api.writes).toHaveLength(0);
      await fillTransaction(dialog, "0");
      await dialog
        .getByRole("button", { name: "Save transaction", exact: true })
        .click();
      await expect(dialog.getByRole("alert")).toBeVisible();
      await expect(dialog.getByText(/Synthetic validation/)).toBeVisible();
      await noOverflow(page);
      await reachable(
        dialog.getByRole("button", { name: "Close editor" }),
        page,
      );
      await page.keyboard.press("Escape");
      await expect(add).toBeFocused();
      const edit = list.getByRole("button", { name: /^Edit / }).first();
      await reachable(edit, page);
      await edit.click();
      const editing = page.getByRole("dialog", { name: "Edit transaction" });
      await expect(editing.getByLabel("Amount", { exact: true })).toHaveValue(
        "12345678901234567890.12",
      );
      await editing
        .getByLabel("Note (optional)")
        .fill("Synthetic edited merchant");
      await reachable(
        editing.getByRole("button", { name: "Save changes" }),
        page,
      );
      await editing.getByRole("button", { name: "Save changes" }).click();
      await expect(editing).toBeHidden();
      await expect(list).toContainText("Synthetic edited merchant");
      await list
        .getByRole("button", { name: /^Delete / })
        .first()
        .click();
      const deleting = page.getByRole("dialog", {
        name: "Delete this transaction?",
      });
      await noOverflow(page);
      await reachable(
        deleting.getByRole("button", {
          name: "Delete transaction",
          exact: true,
        }),
        page,
      );
      await deleting
        .getByRole("button", { name: "Delete transaction", exact: true })
        .click();
      await expect(page.getByText("No transactions here yet.")).toBeVisible();
      await expect(add).toBeFocused();
      expect(api.writes.map((write) => write.method)).toEqual([
        "POST",
        "PATCH",
        "DELETE",
      ]);
      expect(api.unexpected).toEqual([]);
      await noOverflow(page);
    });
    test("Quick Entry preview, edit and explicit confirm use the ordinary write path once", async ({
      page,
    }) => {
      const api = await installLedger(page);
      await openLedger(page);
      await page.keyboard.press("Alt+q");
      const input = page.getByLabel("Quick Entry", { exact: true });
      await expect(input).toBeFocused();
      await input.fill("spent 12.50 THB at Synthetic Cafe on 2026-10-11");
      await page.keyboard.press("Tab");
      await page.keyboard.press("Enter");
      const preview = page.getByRole("dialog", { name: "Review Quick Entry" });
      await expect(preview).toBeVisible();
      await expect(preview).toContainText("Nothing is saved until you confirm");
      expect(
        await page.evaluate(() =>
          [localStorage, sessionStorage].some((storage) =>
            Object.values(storage).some((value) =>
              value.includes("spent 12.50 THB at Synthetic Cafe on 2026-10-11"),
            ),
          ),
        ),
      ).toBe(false);
      await noOverflow(page);
      expect(
        api.writes.filter((write) => write.path === "/api/transactions"),
      ).toHaveLength(0);
      await preview.getByLabel("Amount", { exact: true }).fill("18.75");
      await page.keyboard.press("Enter");
      expect(
        api.writes.filter((write) => write.path === "/api/transactions"),
      ).toHaveLength(0);
      await page.keyboard.press("Escape");
      await expect(input).toBeFocused();
      await expect(input).toHaveValue(
        "spent 12.50 THB at Synthetic Cafe on 2026-10-11",
      );
      await page.keyboard.press("Tab");
      await page.keyboard.press("Enter");
      await expect(preview).toBeVisible();
      await fillTransaction(preview);
      const confirm = preview.getByRole("button", {
        name: "Confirm and save transaction",
      });
      await reachable(confirm, page);
      await tabTo(page, confirm);
      await page.keyboard.press("Enter");
      await expect(preview).toBeHidden();
      await expect(input).toHaveValue("");
      await expect
        .poll(
          () =>
            api.writes.filter((write) => write.path === "/api/transactions")
              .length,
        )
        .toBe(1);
      expect(
        api.writes.find((write) => write.path === "/api/transactions")!.body,
      ).toEqual({
        operationId: expect.stringMatching(
          /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i,
        ),
        accountId,
        categoryId,
        transactionType: "expense",
        amount: "18.75",
        currency: "THB",
        occurredOn: "2026-10-11",
        note: "Synthetic corrected merchant",
        merchant: "Synthetic merchant",
      });
      expect(api.unexpected).toEqual([]);
      await noOverflow(page);
    });
    test("unsupported Quick Entry preserves unresolved fields for manual completion", async ({
      page,
    }) => {
      const api = await installLedger(page, { unsupported: true });
      await openLedger(page);
      await page
        .getByLabel("Quick Entry", { exact: true })
        .fill("synthetic ambiguous entry");
      await page.getByRole("button", { name: "Review entry" }).click();
      const preview = page.getByRole("dialog", { name: "Review Quick Entry" });
      await expect(preview).toContainText("Unsupported or ambiguous");
      await preview
        .getByRole("button", { name: "Confirm and save transaction" })
        .click();
      await expect(preview.getByLabel("Type", { exact: true })).toBeFocused();
      expect(
        api.writes.filter((write) => write.path === "/api/transactions"),
      ).toHaveLength(0);
      await noOverflow(page);
      await fillTransaction(preview);
      await preview
        .getByRole("button", { name: "Confirm and save transaction" })
        .click();
      await expect(preview).toBeHidden();
      expect(
        api.writes.filter((write) => write.path === "/api/transactions"),
      ).toHaveLength(1);
      expect(api.unexpected).toEqual([]);
    });
  });
}

test("rule preview and explicit apply preserve a manually categorized transaction", async ({
  page,
}) => {
  await page.setViewportSize({ width: 320, height: 700 });
  const api = await installLedger(page);
  await openLedger(page, "/rules");
  await page.getByRole("textbox", { name: "Rule name" }).fill("Cafe rule");
  await page
    .getByRole("textbox", { name: "Matching text" })
    .fill("Synthetic Cafe");
  await page.getByRole("button", { name: "Preview matches" }).click();
  await expect(page.getByText("1 matching transactions")).toBeVisible();
  await expect(page.getByText(/0 winning.*1 protected/i)).toBeVisible();
  await page.getByRole("button", { name: "Save rule" }).click();
  await page.getByRole("button", { name: "Apply rule" }).click();
  await expect(
    page.getByRole("status").filter({ hasText: "0 updated · 1 protected" }),
  ).toBeVisible();
  expect(
    api.writes.some(
      (write) => write.path === `/api/categorization-rules/${ruleId}/apply`,
    ),
  ).toBe(true);
  expect(
    api.writes.some(
      (write) => write.path === `/api/transactions/${transactionId}`,
    ),
  ).toBe(false);
  expect(api.unexpected).toEqual([]);
  await noOverflow(page);
});

test("personal classification history reverses cleanly at 320px and 200% text", async ({
  page,
}) => {
  await page.setViewportSize({ width: 320, height: 700 });
  const api = await installLedger(page);
  await openLedger(page);
  const trigger = page.getByRole("button", { name: /^Classify / }).last();
  await trigger.click();
  const panel = page.getByRole("dialog", { name: "Classify transaction" });
  await expect(panel.getByText(/not tax advice/i)).toBeVisible();
  await panel.getByRole("checkbox", { name: /tax-deductible marker/i }).check();
  await panel.getByRole("checkbox", { name: /reimbursable marker/i }).check();
  await panel.getByLabel("Reason (optional)").fill("Client trip");
  await panel.getByRole("button", { name: "Save classification" }).click();
  await expect(panel.getByText(/→/).first()).toBeVisible();
  await page.evaluate(() => {
    document.documentElement.style.fontSize = "200%";
  });
  await noOverflow(page);
  await accessibility(page);
  await panel.getByRole("button", { name: "Reverse this correction" }).click();
  await expect(panel.getByText("Reversal")).toBeVisible();
  await panel.getByRole("button", { name: "Close editor" }).click();
  await expect(trigger).toBeFocused();
  expect(
    api.writes.some((write) => write.path.endsWith("/classification")),
  ).toBe(true);
  expect(api.writes.some((write) => write.path.endsWith("/reverse"))).toBe(
    true,
  );
  expect(api.unexpected).toEqual([]);
});

test("recurring obligations can be confirmed, corrected, dismissed, revealed, and reset", async ({
  page,
}) => {
  await page.setViewportSize({ width: 320, height: 700 });
  const api = await installLedger(page);
  await page.goto("/recurring");
  await expect(page.getByText("Synthetic Coffee Membership")).toBeVisible();
  await page
    .getByText("Synthetic Coffee Membership")
    .locator("xpath=ancestor::li")
    .getByRole("button", { name: "Confirm" })
    .click();
  await expect(page.getByRole("status")).toContainText("confirmed");
  const cloud = page
    .getByText("Synthetic Cloud Plan")
    .locator("xpath=ancestor::li");
  await cloud.getByText("Correct name or cadence").click();
  await cloud.getByLabel("Display name").fill("Corrected Cloud Obligation");
  await cloud.getByLabel("Cadence").selectOption("yearly");
  await cloud.getByRole("button", { name: "Save correction" }).click();
  await expect(page.getByText("Corrected Cloud Obligation")).toBeVisible();
  await page
    .getByText("Corrected Cloud Obligation")
    .locator("xpath=ancestor::li")
    .getByRole("button", { name: "Reset to undecided" })
    .click();
  await expect(page.getByText("Synthetic Cloud Plan")).toBeVisible();
  await page
    .getByText("Synthetic Cloud Plan")
    .locator("xpath=ancestor::li")
    .getByRole("button", { name: "Dismiss" })
    .click();
  await page
    .getByRole("checkbox", { name: "Show dismissed candidates" })
    .check();
  await expect(
    page.getByRole("heading", { name: "Dismissed candidates" }),
  ).toBeVisible();
  await expect(page.getByText("Synthetic Cloud Plan")).toBeVisible();
  await page.evaluate(() => {
    document.documentElement.style.fontSize = "200%";
  });
  await noOverflow(page);
  await accessibility(page);
  expect(api.unexpected).toEqual([]);
});

for (const viewport of [
  { width: 320, height: 256 },
  { width: 640, height: 512 },
]) {
  test(`keyboard-only sign in, manual fallback, trap and focus return at ${viewport.width}px reflow`, async ({
    page,
  }) => {
    await page.setViewportSize(viewport);
    await page.emulateMedia({ reducedMotion: "reduce" });
    const fixtureOptions = { signedOut: true, busy: true };
    const api = await installLedger(page, fixtureOptions);
    await page.goto("/");
    const signIn = page.getByRole("link", { name: "Sign in", exact: true });
    await expect(signIn).toBeVisible();
    await page.keyboard.press("Tab");
    await expect(
      page.getByRole("link", { name: "Skip to content" }),
    ).toBeFocused();
    await tabTo(page, signIn);
    await page.keyboard.press("Enter");
    await expect(page).toHaveURL(/\/dashboard$/);
    await page
      .getByRole("navigation", { name: "Mobile primary" })
      .getByRole("link", { name: "Transactions" })
      .click();
    await expect(
      page.getByRole("button", { name: "Add transaction", exact: true }),
    ).toBeEnabled();
    await page.evaluate(() => {
      document.documentElement.style.fontSize = "200%";
    });
    await noOverflow(page);
    const nav = page.getByRole("navigation", { name: "Mobile primary" });
    for (const name of ["Accounts", "Categories", "Transactions"]) {
      await tabTo(page, nav.getByRole("link", { name }));
      await page.keyboard.press("Enter");
      await expect(page).toHaveURL(new RegExp(`/${name.toLowerCase()}$`));
    }
    expect(
      await page.evaluate(
        () => getComputedStyle(document.documentElement).scrollBehavior,
      ),
    ).toBe("auto");
    await page.keyboard.press("Alt+q");
    await reachable(page.getByLabel("Quick Entry", { exact: true }), page);
    await page.keyboard.type("synthetic service unavailable entry");
    await page.keyboard.press("Tab");
    await page.keyboard.press("Enter");
    await expect(
      page
        .getByRole("region", { name: "Quick Entry capture" })
        .getByRole("alert"),
    ).toContainText("Quick Entry is busy");
    const add = page.getByRole("button", {
      name: "Add transaction",
      exact: true,
    });
    await tabTo(page, add, true);
    await page.keyboard.press("Enter");
    const dialog = page.getByRole("dialog", {
      name: "Add transaction",
      exact: true,
    });
    const close = dialog.getByRole("button", { name: "Close editor" });
    await expect(close).toBeFocused();
    await page.keyboard.press("Shift+Tab");
    await expect(
      dialog.getByRole("button", { name: "Save transaction", exact: true }),
    ).toBeFocused();
    await page.keyboard.press("Tab");
    await expect(close).toBeFocused();
    await noOverflow(page);
    await page.keyboard.press("Escape");
    await expect(add).toBeFocused();
    await page.keyboard.press("Enter");
    await page.keyboard.press("Tab");
    await page.keyboard.press("Tab");
    await page.keyboard.type("19.25");
    await page.keyboard.press("Tab");
    await page.keyboard.press("ArrowDown");
    await page.keyboard.press("Tab");
    await page.keyboard.press("ArrowDown");
    await tabTo(
      page,
      dialog.getByRole("button", { name: "Save transaction", exact: true }),
    );
    await page.keyboard.press("Enter");
    await expect(dialog).toBeHidden();
    await expect(add).toBeFocused();
    const list = page.getByRole("list", { name: "Transaction cards" });
    const edit = list.getByRole("button", { name: /^Edit / }).last();
    await tabTo(page, edit);
    await page.keyboard.press("Enter");
    const editing = page.getByRole("dialog", { name: "Edit transaction" });
    await tabTo(page, editing.getByLabel("Note (optional)"));
    await page.keyboard.press("Control+a");
    await page.keyboard.type("Synthetic keyboard edit");
    await tabTo(page, editing.getByRole("button", { name: "Save changes" }));
    await page.keyboard.press("Enter");
    await expect(editing).toBeHidden();
    await tabTo(page, list.getByRole("button", { name: /^Delete / }).last());
    await page.keyboard.press("Enter");
    const deleting = page.getByRole("dialog", {
      name: "Delete this transaction?",
    });
    await tabTo(
      page,
      deleting.getByRole("button", { name: "Delete transaction", exact: true }),
    );
    await page.keyboard.press("Enter");
    await expect(deleting).toBeHidden();
    await expect(add).toBeFocused();
    fixtureOptions.busy = false;
    await page.keyboard.press("Alt+q");
    await page.keyboard.press("Control+a");
    await page.keyboard.type("spent 12.50 THB at Synthetic Cafe on 2026-10-11");
    await page.keyboard.press("Tab");
    await page.keyboard.press("Enter");
    const preview = page.getByRole("dialog", { name: "Review Quick Entry" });
    await expect(preview).toBeVisible();
    expect(
      api.writes.filter((write) => write.path === "/api/transactions"),
    ).toHaveLength(1);
    await tabTo(page, preview.getByLabel("Amount", { exact: true }));
    await page.keyboard.press("Control+a");
    await page.keyboard.type("18.75");
    await page.keyboard.press("Enter");
    expect(
      api.writes.filter((write) => write.path === "/api/transactions"),
    ).toHaveLength(1);
    await tabTo(
      page,
      preview.getByRole("button", { name: "Confirm and save transaction" }),
    );
    await page.keyboard.press("Enter");
    await expect(preview).toBeHidden();
    await expect(page.getByLabel("Quick Entry", { exact: true })).toBeFocused();
    expect(
      api.writes.filter((write) => write.path === "/api/transactions"),
    ).toHaveLength(2);
    expect(api.writes.map((write) => write.method)).toEqual([
      "POST",
      "POST",
      "PATCH",
      "DELETE",
      "POST",
      "POST",
    ]);
    expect(api.unexpected).toEqual([]);
    await noOverflow(page);
  });
}
