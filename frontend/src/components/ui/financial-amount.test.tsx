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
  it("shows a fractional JPY original beyond JavaScript safe integer precision without changing its digits", () => {
    render(
      <FinancialAmount
        amount="9007199254740993.123456789"
        currency="JPY"
        direction="expense"
        label="Original"
      />,
    );
    expect(
      screen.getByLabelText("Original: JPY 9007199254740993.123456789"),
    ).toHaveTextContent("9007199254740993.123456789");
  });
});
