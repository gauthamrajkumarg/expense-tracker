import { expect, test } from "@playwright/test";
import { installLedger } from "./ledger-fixture";

test("workspace routing supports deep links, menus, breadcrumbs, and history", async ({
  page,
}) => {
  await installLedger(page);
  await page.goto("/transactions");

  await expect(
    page.getByRole("heading", { level: 1, name: "Transactions" }),
  ).toBeVisible();
  await expect(page.getByRole("navigation", { name: "Breadcrumb" })).toHaveText(
    "HomeTransactions",
  );
  await expect(
    page
      .getByRole("navigation", { name: "Desktop primary" })
      .getByRole("link", { name: "Transactions" }),
  ).toHaveAttribute("aria-current", "page");

  await page
    .getByRole("navigation", { name: "Desktop primary" })
    .getByRole("link", { name: "Accounts" })
    .click();
  await expect(page).toHaveURL(/\/accounts$/);
  await expect(
    page.getByRole("heading", { level: 1, name: "Accounts" }),
  ).toBeVisible();
  await expect(page.getByRole("navigation", { name: "Breadcrumb" })).toHaveText(
    "HomeAccounts",
  );

  await page.goBack();
  await expect(page).toHaveURL(/\/transactions$/);
  await page.goForward();
  await expect(page).toHaveURL(/\/accounts$/);
});

test("workspace routing opens imports directly", async ({ page }) => {
  await installLedger(page);
  await page.goto("/imports");

  await expect(
    page.getByRole("heading", { level: 1, name: "Imports" }),
  ).toBeVisible();
  await expect(page).toHaveURL(/\/imports$/);
});

test("workspace routing opens recurring directly with menu and breadcrumb", async ({
  page,
}) => {
  await installLedger(page);
  await page.goto("/recurring");
  await expect(
    page.getByRole("heading", { level: 1, name: "Recurring" }),
  ).toBeVisible();
  await expect(page.getByRole("navigation", { name: "Breadcrumb" })).toHaveText(
    "HomeRecurring",
  );
  await expect(
    page
      .getByRole("navigation", { name: "Desktop primary" })
      .getByRole("link", { name: "Recurring" }),
  ).toHaveAttribute("aria-current", "page");
});

test("workspace routing returns an anonymous deep link after sign-in", async ({
  page,
}) => {
  await installLedger(page, { signedOut: true });
  await page.goto("/recurring");

  await expect(page).toHaveURL(/\/recurring$/);
  // The real OIDC callback completes with a document navigation. The HTTP
  // fixture handles the redirect in-process, so reload once to model it.
  await page.reload();
  await expect(
    page.getByRole("heading", { level: 1, name: "Recurring" }),
  ).toBeVisible();
});
