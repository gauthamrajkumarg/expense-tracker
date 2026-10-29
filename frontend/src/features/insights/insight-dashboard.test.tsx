import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, expect, it, vi } from "vitest";
import { installLedgerApi } from "@/test/ledger-api";
import { InsightDashboard } from "./insight-dashboard";

afterEach(() => vi.unstubAllGlobals());

it("shows API totals, partial-data basis, saves budget, and changes the runway assumption", async () => {
  let budget: unknown = null;
  installLedgerApi(async (request) => {
    const url = new URL(request.url);
    if (url.pathname.startsWith("/api/insights"))
      return Response.json({
        month: url.searchParams.get("month"),
        homeCurrency: "THB",
        income: "1000",
        expense: "1200",
        net: "-200",
        categoryTotals: [{ key: "Food", income: "0", expense: "700" }],
        originalCurrencyTotals: [
          { currency: "USD", income: "10", expense: "0" },
        ],
        isPartial: true,
        excludedCount: 1,
        runway: {
          liquidBalance: "300",
          monthlyExpense: url.searchParams.get("runwayExpense") ?? "150",
          months: url.searchParams.get("runwayExpense") ? 3 : 2,
          sampleMonthCount: url.searchParams.get("runwayExpense") ? 0 : 2,
          requiresManualExpense: false,
        },
      });
    if (request.method === "GET")
      return budget
        ? Response.json(budget)
        : Response.json({}, { status: 404 });
    budget = {
      id: "budget-1",
      month: "2026-10",
      amount: "900",
      currency: "THB",
      updatedAt: "2026-10-01T00:00:00Z",
      version: 1,
    };
    return Response.json(budget);
  });
  const { container } = render(<InsightDashboard initialMonth="2026-10" />);
  expect(
    await screen.findByLabelText("Income: THB 1,000.00"),
  ).toBeInTheDocument();
  expect(screen.getByText(/1 transaction excluded/i)).toBeInTheDocument();
  expect(screen.getByText(/2 complete months/i)).toBeInTheDocument();
  await userEvent.type(
    screen.getByRole("textbox", { name: "Monthly budget" }),
    "900",
  );
  await userEvent.click(screen.getByRole("button", { name: "Save budget" }));
  expect(await screen.findByText("Budget saved.")).toBeInTheDocument();
  await userEvent.type(
    screen.getByRole("textbox", { name: "Manual monthly expense" }),
    "100",
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Use manual expense" }),
  );
  expect(await screen.findByText("3 months")).toBeInTheDocument();
  expect(screen.getByText(/Over budget by THB 300.00/i)).toBeInTheDocument();
  expect((await axe(container)).violations).toEqual([]);
});
