import { expect, type Page, type Locator } from "@playwright/test";
import type { components } from "../src/lib/api/generated/schema";

type Schemas = components["schemas"];
const stamp = "2026-10-11T00:00:00Z";
export const accountId = "10000000-0000-4000-8000-000000000001";
export const categoryId = "20000000-0000-4000-8000-000000000001";
export const transactionId = "30000000-0000-4000-8000-000000000001";
export const ruleId = "70000000-0000-4000-8000-000000000001";
export const accountName = "SyntheticEverydayInternationalAccount".repeat(2);
export const categoryName = "SyntheticTranslatedLikeEverydayExpenses".repeat(2);
export const longNote = "SyntheticMerchantWithoutWhitespace".repeat(8);
const account: Schemas["FinancialAccountResponse"] = {
  id: accountId,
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
  id: categoryId,
  name: categoryName,
  transactionType: "expense",
  icon: "utensils",
  colorToken: "orange",
  isSystemDefault: false,
  status: "active",
  createdAt: stamp,
  updatedAt: stamp,
  version: 1,
};
const transaction: Schemas["TransactionResponse"] = {
  id: transactionId,
  accountId: account.id,
  categoryId: category.id,
  transactionType: "expense",
  amount: "12345678901234567890.12",
  currency: "THB",
  occurredOn: "2026-10-11",
  note: longNote,
  merchant: "Synthetic Cafe",
  normalization: null,
  createdAt: stamp,
  updatedAt: stamp,
  version: 1,
  isTaxDeductible: false,
  isReimbursable: false,
  categoryAssignmentSource: "manual",
  appliedRuleId: null,
  correctionCount: 0,
};
const historicalSnapshot: Schemas["TransactionNormalizationResponse"] = {
  id: "50000000-0000-4000-8000-000000000001",
  operationId: "60000000-0000-4000-8000-000000000001",
  transactionVersion: 1,
  originalAmount: "123.45",
  sourceCurrency: "THB",
  normalizedAmount: "123.45",
  targetCurrency: "THB",
  rate: "1",
  provider: "Synthetic historical fixtures",
  dataSetVersion: "2026-test-v1",
  effectiveDate: "2026-10-11",
  effectiveAt: null,
  retrievedAt: stamp,
  createdAt: stamp,
  roundingRule: "midpoint-to-even",
  scale: 2,
  status: "same_currency",
  reason: null,
  derivation: null,
  basisChanged: true,
  transactionVersionCurrent: true,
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
  options: {
    signedOut?: boolean;
    unsupported?: boolean;
    busy?: boolean;
    normalization?: "basis-changed";
    recalculation?: "partial" | "unauthorized" | "ambiguous";
  } = {},
) {
  await page.clock.setFixedTime("2026-10-11T12:00:00Z");
  const writes: { method: string; path: string; body: unknown }[] = [];
  const reads: string[] = [];
  const unexpected: string[] = [];
  page.on("pageerror", () => unexpected.push("browser runtime error"));
  let rows: Schemas["TransactionResponse"][] =
    options.normalization === "basis-changed"
      ? [
          {
            ...transaction,
            amount: "123.45",
            normalization: historicalSnapshot,
          },
          {
            ...transaction,
            id: "30000000-0000-4000-8000-000000000003",
            amount: "12.345",
            currency: "JPY",
            note: "Synthetic unavailable rate",
            normalization: {
              ...historicalSnapshot,
              id: "50000000-0000-4000-8000-000000000002",
              originalAmount: "12.345",
              sourceCurrency: "JPY",
              normalizedAmount: null,
              targetCurrency: "USD",
              rate: null,
              status: "unavailable",
              reason: "missing_rate",
              basisChanged: false,
            },
          },
        ]
      : [{ ...transaction }];
  let rules: Schemas["CategorizationRuleResponse"][] = [];
  let corrections: Schemas["ClassificationCorrectionResponse"][] = [];
  const recurringBase: Schemas["RecurringCandidateResponse"][] = ["a", "b"].map(
    (suffix, index) => ({
      fingerprint: `v1_${suffix.repeat(64)}`,
      displayName:
        index === 0 ? "Synthetic Coffee Membership" : "Synthetic Cloud Plan",
      normalizedMerchant: index === 0 ? "SYNTHETIC COFFEE" : "SYNTHETIC CLOUD",
      currency: "THB",
      cadence: "monthly",
      occurrenceCount: 3,
      gapCount: 2,
      matchingGapCount: 2,
      lastOccurrence: "2026-03-01",
      nextExpectedDate: "2026-04-01",
      medianAmount: index === 0 ? "100" : "200",
      minimumAmount: index === 0 ? "90" : "200",
      maximumAmount: index === 0 ? "110" : "200",
      isVariableAmount: index === 0,
      confidenceExplanation: "2 of 2 calendar gaps fit monthly.",
      evidence: [
        {
          transactionId,
          occurredOn: "2026-03-01",
          amount: index === 0 ? "100" : "200",
          currency: "THB",
        },
      ],
      decisionState: "undecided",
      decisionVersion: null,
    }),
  );
  const recurringDecisions = new Map<
    string,
    {
      state: string;
      displayName?: string | null;
      cadence?: string | null;
      version: number;
    }
  >();
  let monthlyBudget: Schemas["MonthlyBudgetResponse"] | null = null;
  let recalculationId: string | null = null;
  let firstPageAttempts = 0;
  let currentAccount = { ...account };
  let currentCategory = { ...category };
  let currentProfile: Schemas["UserProfileResponse"] = {
    id: "40000000-0000-4000-8000-000000000001",
    displayName: "SyntheticPerson",
    email: "fixture@example.test",
    homeCurrency: options.normalization === "basis-changed" ? "USD" : "THB",
    createdAt: stamp,
    updatedAt: stamp,
    version: 1,
  };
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
      return route.fulfill({
        status: 302,
        headers: { location: url.searchParams.get("returnTo") ?? "/" },
      });
    }
    if (!path.startsWith("/api/")) return route.continue();
    if (method === "GET") reads.push(url.pathname + url.search);
    else
      writes.push({
        method,
        path,
        body: method === "DELETE" ? null : request.postDataJSON(),
      });
    if (method === "GET" && path === "/api/profile")
      return json(currentProfile);
    if (method === "GET" && path === "/api/imports/sources") return json([]);
    if (method === "PUT" && path === "/api/profile") {
      currentProfile = {
        ...currentProfile,
        ...request.postDataJSON(),
        version: Number(currentProfile.version) + 1,
      };
      return json(currentProfile);
    }
    if (method === "GET" && path === "/api/accounts")
      return json(
        currentAccount.status === "active" ||
          url.searchParams.get("includeArchived") === "true"
          ? [currentAccount]
          : [],
      );
    if (method === "GET" && path === "/api/categories")
      return json(
        currentCategory.status === "active" ||
          url.searchParams.get("includeArchived") === "true"
          ? [currentCategory]
          : [],
      );
    if (method === "GET" && path === "/api/categorization-rules")
      return json(rules);
    if (method === "GET" && path === "/api/recurring-candidates") {
      const views = recurringBase.map((candidate) => {
        const decision = recurringDecisions.get(candidate.fingerprint);
        return decision
          ? {
              ...candidate,
              displayName: decision.displayName ?? candidate.displayName,
              cadence: decision.cadence ?? candidate.cadence,
              decisionState: decision.state,
              decisionVersion: decision.version,
            }
          : candidate;
      });
      const includeDismissed =
        url.searchParams.get("includeDismissed") === "true";
      return json({
        confirmed: views.filter((item) => item.decisionState === "confirmed"),
        likely: views.filter((item) => item.decisionState === "undecided"),
        dismissed: includeDismissed
          ? views.filter((item) => item.decisionState === "dismissed")
          : [],
      } satisfies Schemas["RecurringOverviewResponse"]);
    }
    const recurringMatch = path.match(
      /^\/api\/recurring-candidates\/(v1_[0-9a-f]{64})\/decision$/,
    );
    if (recurringMatch && method === "PUT") {
      const fingerprint = recurringMatch[1];
      const body =
        request.postDataJSON() as Schemas["PutRecurringDecisionRequest"];
      const current = recurringDecisions.get(fingerprint);
      const version = (current?.version ?? 0) + 1;
      recurringDecisions.set(fingerprint, {
        state: body.state,
        displayName: body.displayName,
        cadence: body.correctedCadence,
        version,
      });
      return json({
        fingerprint,
        state: body.state,
        displayName: body.displayName ?? null,
        correctedCadence: body.correctedCadence ?? null,
        isActive: true,
        version,
        eventCount: version,
      } satisfies Schemas["RecurringDecisionResponse"]);
    }
    if (recurringMatch && method === "DELETE") {
      const fingerprint = recurringMatch[1];
      const current = recurringDecisions.get(fingerprint)!;
      recurringDecisions.delete(fingerprint);
      return json({
        fingerprint,
        state: current.state,
        displayName: current.displayName ?? null,
        correctedCadence: current.cadence ?? null,
        isActive: false,
        version: current.version + 1,
        eventCount: current.version + 1,
      } satisfies Schemas["RecurringDecisionResponse"]);
    }
    if (method === "GET" && path === "/api/insights/monthly")
      return json({
        month: url.searchParams.get("month") ?? "2026-10",
        homeCurrency: currentProfile.homeCurrency ?? "THB",
        income: "0",
        expense: "0",
        net: "0",
        categoryTotals: [],
        originalCurrencyTotals: [],
        isPartial: false,
        excludedCount: 0,
        runway: {
          liquidBalance: currentAccount.openingBalance,
          monthlyExpense: null,
          months: null,
          sampleMonthCount: 0,
          requiresManualExpense: true,
        },
      } satisfies Schemas["MonthlyInsightResponse"]);
    if (method === "GET" && path.startsWith("/api/budgets/"))
      return monthlyBudget ? json(monthlyBudget) : json({}, 404);
    if (method === "PUT" && path.startsWith("/api/budgets/")) {
      const body = request.postDataJSON() as Schemas["PutMonthlyBudgetRequest"];
      monthlyBudget = {
        id: "80000000-0000-4000-8000-000000000001",
        month: path.split("/").at(-1)!,
        amount: body.amount,
        currency: currentProfile.homeCurrency ?? "THB",
        updatedAt: stamp,
        version: monthlyBudget ? Number(monthlyBudget.version) + 1 : 1,
      };
      return json(monthlyBudget);
    }
    if (method === "POST" && path === "/api/categorization-rules/preview") {
      const draft =
        request.postDataJSON() as Schemas["CategorizationRuleDraftRequest"];
      return json({
        rule: {
          ...draft,
          id: ruleId,
          isEnabled: true,
          createdAt: stamp,
          updatedAt: stamp,
          version: 1,
        },
        totalMatches: 1,
        winningMatches: 0,
        shadowedMatches: 0,
        protectedMatches: 1,
        sample: [
          {
            transactionId,
            occurredOn: transaction.occurredOn,
            merchant: transaction.merchant,
            description: transaction.note,
            currentCategoryId: transaction.categoryId,
            version: transaction.version,
            categoryAssignmentSource: "manual",
          },
        ],
      } satisfies Schemas["CategorizationPreviewResponse"]);
    }
    if (method === "POST" && path === "/api/categorization-rules") {
      const draft =
        request.postDataJSON() as Schemas["CategorizationRuleDraftRequest"];
      const rule = {
        ...draft,
        id: ruleId,
        isEnabled: true,
        createdAt: stamp,
        updatedAt: stamp,
        version: 1,
      } satisfies Schemas["CategorizationRuleResponse"];
      rules = [rule];
      return json(rule, 201);
    }
    if (
      method === "POST" &&
      path === `/api/categorization-rules/${ruleId}/apply`
    )
      return json({
        ruleId,
        matchedCount: 1,
        appliedCount: 0,
        protectedCount: 1,
        shadowedCount: 0,
        correctionCount: 0,
      } satisfies Schemas["CategorizationApplyResponse"]);
    if (path === `/api/accounts/${accountId}` && method === "PATCH") {
      currentAccount = {
        ...currentAccount,
        ...request.postDataJSON(),
        version: Number(currentAccount.version) + 1,
      };
      return json(currentAccount);
    }
    if (path === `/api/accounts/${accountId}` && method === "DELETE") {
      currentAccount = {
        ...currentAccount,
        status: "archived",
        version: Number(currentAccount.version) + 1,
      };
      return json(currentAccount);
    }
    if (path === `/api/categories/${categoryId}` && method === "DELETE") {
      currentCategory = {
        ...currentCategory,
        status: "archived",
        version: Number(currentCategory.version) + 1,
      };
      return json(currentCategory);
    }
    if (path === "/api/transactions/summary" && method === "GET")
      return json({
        accounts: [
          {
            accountId,
            name: currentAccount.name,
            status: currentAccount.status,
            currency: "THB",
            income: "0",
            expense: rows.length ? transaction.amount : "0",
            available: rows.length ? "0" : account.openingBalance,
          },
        ],
      } satisfies Schemas["LedgerSummary"]);
    if (
      path === "/api/transactions/normalizations/recalculate" &&
      method === "POST" &&
      options.recalculation
    ) {
      const body =
        request.postDataJSON() as Schemas["RecalculateTransactionNormalizationsRequest"];
      if (
        !body.operationId ||
        body.limit !== 50 ||
        (body.cursor !== null && body.cursor !== "next-page") ||
        (recalculationId && body.operationId !== recalculationId)
      ) {
        unexpected.push("invalid recalculation request");
        return json(
          { title: "Invalid synthetic recalculation", status: 400 },
          400,
        );
      }
      recalculationId = body.operationId;
      if (options.recalculation === "unauthorized")
        return json({ title: "Unauthorized", status: 401 }, 401);
      if (options.recalculation === "ambiguous" && firstPageAttempts++ === 0)
        return route.abort();
      if (body.cursor === null) {
        firstPageAttempts += options.recalculation === "partial" ? 1 : 0;
        return json({
          available: 1,
          sameCurrency: 0,
          stale: 0,
          unavailable: 0,
          failed:
            options.recalculation === "partial" && firstPageAttempts === 1
              ? 1
              : 0,
          nextCursor: "next-page",
          targetCurrency: "USD",
        } satisfies Schemas["RecalculateTransactionNormalizationsResponse"]);
      }
      rows = rows.map((row) =>
        row.id === transactionId
          ? {
              ...row,
              normalization: {
                ...historicalSnapshot,
                operationId: body.operationId,
                normalizedAmount: "12.34",
                targetCurrency: "USD",
                rate: "0.1",
                status: "available",
                basisChanged: false,
              },
            }
          : row,
      );
      return json({
        available: 1,
        sameCurrency: 0,
        stale: 0,
        unavailable: 1,
        failed: 0,
        nextCursor: null,
        targetCurrency: "USD",
      } satisfies Schemas["RecalculateTransactionNormalizationsResponse"]);
    }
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
        id: "30000000-0000-4000-8000-000000000002",
        currency: "THB",
        version: 1,
      };
      rows = [saved, ...rows];
      return json(saved, 201);
    }
    if (
      path === `/api/transactions/${transactionId}/corrections` &&
      method === "GET"
    )
      return json({
        items: corrections,
        nextCursor: null,
      } satisfies Schemas["ClassificationCorrectionPageResponse"]);
    if (
      path === `/api/transactions/${transactionId}/classification` &&
      method === "PATCH"
    ) {
      const body =
        request.postDataJSON() as Schemas["UpdateClassificationRequest"];
      const current = rows.find((row) => row.id === transactionId)!;
      const nextVersion = Number(current.version) + 1;
      const correction: Schemas["ClassificationCorrectionResponse"] = {
        id: "80000000-0000-4000-8000-000000000001",
        previousCategoryId: current.categoryId,
        newCategoryId: body.categoryId,
        previousIsTaxDeductible: current.isTaxDeductible,
        newIsTaxDeductible: body.isTaxDeductible,
        previousIsReimbursable: current.isReimbursable,
        newIsReimbursable: body.isReimbursable,
        previousAssignmentSource: current.categoryAssignmentSource,
        newAssignmentSource: "manual",
        previousAppliedRuleId: current.appliedRuleId,
        newAppliedRuleId: null,
        reasonCode: "user_correction",
        note: body.note ?? null,
        createdAt: stamp,
        previousVersion: current.version,
        newVersion: nextVersion,
        reversesCorrectionId: null,
      };
      corrections = [correction, ...corrections];
      const saved = {
        ...current,
        ...body,
        version: nextVersion,
        categoryAssignmentSource: "manual",
        appliedRuleId: null,
        correctionCount: corrections.length,
      };
      rows = rows.map((row) => (row.id === transactionId ? saved : row));
      return json(saved);
    }
    if (
      path ===
        `/api/transactions/${transactionId}/corrections/80000000-0000-4000-8000-000000000001/reverse` &&
      method === "POST"
    ) {
      const current = rows.find((row) => row.id === transactionId)!;
      const source = corrections.find((item) => !item.reversesCorrectionId)!;
      const reversal: Schemas["ClassificationCorrectionResponse"] = {
        ...source,
        id: "80000000-0000-4000-8000-000000000002",
        previousCategoryId: current.categoryId,
        newCategoryId: source.previousCategoryId,
        previousIsTaxDeductible: current.isTaxDeductible,
        newIsTaxDeductible: source.previousIsTaxDeductible,
        previousIsReimbursable: current.isReimbursable,
        newIsReimbursable: source.previousIsReimbursable,
        reasonCode: "correction_reversed",
        previousVersion: current.version,
        newVersion: Number(current.version) + 1,
        reversesCorrectionId: source.id,
      };
      corrections = [reversal, ...corrections];
      const saved = {
        ...current,
        categoryId: source.previousCategoryId,
        isTaxDeductible: source.previousIsTaxDeductible,
        isReimbursable: source.previousIsReimbursable,
        version: Number(current.version) + 1,
        correctionCount: corrections.length,
      };
      rows = rows.map((row) => (row.id === transactionId ? saved : row));
      return json(saved);
    }
    if (path === `/api/transactions/${transactionId}` && method === "PATCH") {
      const body =
        request.postDataJSON() as Schemas["UpdateTransactionRequest"];
      const saved = { ...transaction, ...body, currency: "THB", version: 2 };
      rows = rows.map((row) => (row.id === saved.id ? saved : row));
      return json(saved);
    }
    if (path === `/api/transactions/${transactionId}` && method === "DELETE") {
      rows = rows.filter((row) => row.id !== transaction.id);
      return route.fulfill({ status: 204 });
    }
    unexpected.push(`${method} ${path}`);
    return json({ title: "Unexpected synthetic request", status: 500 }, 500);
  });
  return { writes, reads, unexpected };
}
export async function openLedger(page: Page, path = "/transactions") {
  await page.goto(path);
  if (path === "/transactions") {
    await expect(
      page.getByRole("button", { name: "Add transaction", exact: true }),
    ).toBeEnabled();
    await expect(
      page.getByText(longNote).filter({ visible: true }),
    ).toBeVisible();
    return;
  }
  const heading =
    path === "/settings/profile"
      ? "Profile"
      : path
          .slice(path.lastIndexOf("/") + 1)
          .replace(/^./, (value) => value.toUpperCase());
  await expect(
    page.getByRole("heading", { level: 1, name: heading }),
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
  await dialog.getByLabel("Account", { exact: true }).selectOption(accountId);
  await dialog.getByLabel("Category", { exact: true }).selectOption(categoryId);
  await dialog.getByLabel("Date", { exact: true }).fill("2026-10-11");
  await dialog
    .getByLabel("Note (optional)")
    .fill("Synthetic corrected merchant");
  await dialog.getByLabel("Merchant (optional)").fill("Synthetic merchant");
}
