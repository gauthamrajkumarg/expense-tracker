import { test, expect } from "@playwright/test";
import {
  installLedger,
  openLedger,
  noOverflow,
  reachable,
  tabTo,
  categoryId,
} from "./ledger-fixture";
import { installImportFixture, sourceId, incomeId } from "./import-fixture";
test.setTimeout(60_000);
async function map(page: import("@playwright/test").Page) {
  const section = page.getByRole("region", {
    name: "Import a statement",
    exact: true,
  });
  await section.getByLabel("Import source").selectOption(sourceId);
  await section.getByLabel("CSV statement").setInputFiles({
    name: "synthetic.csv",
    mimeType: "text/csv",
    buffer: Buffer.from(
      "Value,Value,Merchant\n11/10/2026,-12.50,Synthetic café ☕",
    ),
  });
  await section
    .getByRole("button", { name: "Upload statement", exact: true })
    .click();
  const mapping = page.getByRole("region", { name: "Map your columns" });
  await expect(
    mapping.getByRole("heading", { name: "Map your columns" }),
  ).toBeFocused();
  await mapping.getByLabel("Date column", { exact: true }).selectOption("0");
  await mapping.getByLabel("Amount column", { exact: true }).selectOption("1");
  await mapping
    .getByLabel("Date format", { exact: true })
    .selectOption("dd/MM/yyyy");
  await mapping
    .getByLabel("Number convention", { exact: true })
    .selectOption("deDeGrouping");
  await mapping
    .getByLabel("Amount mode", { exact: true })
    .selectOption("signedPositiveIncome");
  await mapping
    .getByLabel("Default income category", { exact: true })
    .selectOption(incomeId);
  await mapping
    .getByLabel("Default expense category", { exact: true })
    .selectOption(categoryId);
  await noOverflow(page);
  await mapping.getByRole("button", { name: "Prepare preview" }).click();
  await expect(
    page.getByRole("heading", { name: "Review statement", exact: true }),
  ).toBeFocused();
}
for (const width of [320, 390, 768, 1024, 1440, 1920]) {
  test(`import correction, exclusion, duplicate review and durable retry at ${width}px`, async ({
    page,
  }) => {
    await page.setViewportSize({ width, height: 900 });
    const ledger = await installLedger(page);
    const fixture = await installImportFixture(page);
    await openLedger(page);
    await map(page);
    if (
      process.env.IMPORT_VISUAL_CHECK === "1" &&
      [320, 1920].includes(width)
    ) {
      await page
        .getByRole("heading", { name: "Review statement", exact: true })
        .scrollIntoViewIfNeeded();
      await page.screenshot({
        path: `../.superpowers/sdd/2026-10-24-statement-import/import-review-${width}.png`,
      });
    }
    expect(
      ledger.writes.filter((w) => w.path === "/api/transactions"),
    ).toHaveLength(0);
    const review = page.getByRole("region", {
      name: "Review statement",
      exact: true,
    });
    await expect(review.getByText("-12,50", { exact: true })).toBeVisible();
    await expect(review.getByText("THB 12.50", { exact: true })).toBeVisible();
    await expect(review.getByText(/Automatically skipped/)).toBeVisible();
    await expect(review.getByText(/Source identity conflict:/)).toBeVisible();
    await expect(
      review.getByRole("button", { name: "Confirm import", exact: true }),
    ).toBeDisabled();
    await review.getByText("Correct or review row 1", { exact: true }).click();
    await review
      .getByLabel("Corrected amount", { exact: true })
      .first()
      .fill("12345678901234567890.1234");
    await review
      .getByRole("button", { name: "Save row review", exact: true })
      .first()
      .click();
    await expect(
      review.getByText("THB 12345678901234567890.1234", { exact: true }),
    ).toBeVisible();
    await expect(
      review.getByRole("heading", { name: "Review statement", exact: true }),
    ).toBeFocused();
    await review.getByText("Correct or review row 1", { exact: true }).click();
    await review.getByLabel("Duplicate decision").selectOption("keep");
    await review
      .getByRole("button", { name: "Save row review", exact: true })
      .first()
      .click();
    for (const row of [2, 4]) {
      await review
        .getByText(`Correct or review row ${row}`, { exact: true })
        .click();
      const group = review.getByRole("group", {
        name: `Row ${row} correction`,
        exact: true,
      });
      await group.getByLabel("Exclude this row from the import").check();
      await group.getByRole("button", { name: "Save row review" }).click();
      await expect(
        review.getByRole("heading", { name: "Review statement", exact: true }),
      ).toBeFocused();
    }
    await noOverflow(page);
    const consent = review.getByLabel(/I understand confirmed imports/);
    await reachable(consent.locator(".."), page);
    await consent.check();
    const confirm = review.getByRole("button", {
      name: "Confirm import",
      exact: true,
    });
    await tabTo(page, confirm);
    await page.keyboard.press("Enter");
    const progress = page.getByRole("heading", {
      name: "Import progress",
      exact: true,
    });
    await expect(progress).toBeFocused();
    await page
      .getByRole("button", { name: "Add transaction", exact: true })
      .focus();
    await expect(
      page.getByText("Import failed · Partial success"),
    ).toBeVisible();
    await expect(
      page.getByRole("button", { name: "Add transaction", exact: true }),
    ).toBeFocused();
    const retry = page.getByRole("button", {
      name: "Retry unfinished rows",
      exact: true,
    });
    await reachable(retry, page);
    await retry.click();
    await expect(
      page.getByRole("heading", { name: "Import results", exact: true }),
    ).toBeFocused();
    await expect(
      page.getByText(/New possible match appeared after your review/),
    ).toBeVisible();
    await noOverflow(page);
    if (process.env.IMPORT_VISUAL_CHECK === "1" && [320, 1920].includes(width))
      await page.screenshot({
        path: `../.superpowers/sdd/2026-10-24-statement-import/import-results-${width}.png`,
      });
    await expect(
      page.getByRole("button", { name: "Add transaction", exact: true }),
    ).toBeEnabled();
    expect(
      fixture.writes.filter((w) => w.path.endsWith("/confirm")),
    ).toHaveLength(1);
    expect(fixture.unexpected).toEqual([]);
    expect(ledger.unexpected).toEqual([]);
  });
}
test("same-file duplicates remain skipped with keyboard and 200% root font", async ({
  page,
}) => {
  await page.setViewportSize({ width: 390, height: 900 });
  const ledger = await installLedger(page);
  const fixture = await installImportFixture(page, "same-file");
  await openLedger(page);
  await page.addStyleTag({ content: "html { font-size: 200% !important; }" });
  await map(page);
  const review = page.getByRole("region", {
    name: "Review statement",
    exact: true,
  });
  await expect(review.getByText(/Automatically skipped/)).toHaveCount(5);
  await review.getByLabel(/I understand confirmed imports/).focus();
  await page.keyboard.press("Space");
  const confirm = review.getByRole("button", {
    name: "Confirm import",
    exact: true,
  });
  await tabTo(page, confirm);
  await page.keyboard.press("Enter");
  await expect(
    page.getByRole("heading", { name: "Import results", exact: true }),
  ).toBeFocused();
  await expect(
    page.getByText("Row 1 · duplicate", { exact: true }),
  ).toBeVisible();
  await noOverflow(page);
  if (process.env.IMPORT_VISUAL_CHECK === "1") {
    await page
      .getByRole("heading", { name: "Import results", exact: true })
      .scrollIntoViewIfNeeded();
    await page.screenshot({
      path: "../.superpowers/sdd/2026-10-24-statement-import/import-200-percent.png",
    });
  }
  expect(fixture.unexpected).toEqual([]);
  expect(ledger.unexpected).toEqual([]);
});
