import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { FinancialAmount } from "./financial-amount";

describe("FinancialAmount", () => {
  it("expresses direction with text and sign rather than color alone", () => {
    render(
      <>
        <FinancialAmount amount="2,400.00" currency="USD" direction="income" />
        <FinancialAmount amount="850.00" currency="EUR" direction="expense" />
      </>,
    );
    expect(screen.getByText("+ USD 2,400.00")).toHaveAccessibleName(
      "Income: USD 2,400.00",
    );
    expect(screen.getByText("− EUR 850.00")).toHaveAccessibleName(
      "Expense: EUR 850.00",
    );
  });
});
