import { render, screen } from "@testing-library/react";
import { expect, it } from "vitest";
import { NormalizationStatus } from "./normalization-status";
import { transaction } from "./test-fixtures";

const snapshot = {
  id: "snapshot",
  operationId: "operation",
  transactionVersion: 1,
  originalAmount: "9007199254740993.123456789",
  sourceCurrency: "JPY",
  normalizedAmount: "4503599627370496.56",
  targetCurrency: "USD",
  rate: "0.5",
  provider: "Synthetic fixtures",
  dataSetVersion: "v1",
  effectiveDate: "2026-10-11",
  effectiveAt: null,
  retrievedAt: "2026-10-12T00:00:00Z",
  createdAt: "2026-10-12T00:00:00Z",
  roundingRule: "midpoint-to-even",
  scale: 2,
  status: "available",
  reason: null,
  derivation: null,
  basisChanged: false,
  transactionVersionCurrent: true,
} satisfies NonNullable<typeof transaction.normalization>;

it("keeps a large fractional original and an unavailable normalized amount distinct", () => {
  render(
    <NormalizationStatus
      transaction={{
        ...transaction,
        amount: "9007199254740993.123456789",
        currency: "JPY",
      }}
      homeCurrency="USD"
    />,
  );
  expect(screen.getByText(/9007199254740993\.123456789/)).toBeInTheDocument();
  expect(screen.getByText(/Pending normalization/)).toBeInTheDocument();
});

it.each([
  ["available", "Normalized", "USD 4503599627370496.56"],
  ["same_currency", "Same currency", "JPY 9007199254740993"],
  ["stale", "Stale rate", "No normalized amount"],
  ["unavailable", "Unavailable", "No normalized amount"],
  ["failed", "Failed", "No normalized amount"],
])("shows %s status and keeps the original", (status, label, value) => {
  render(
    <NormalizationStatus
      transaction={{
        ...transaction,
        amount: snapshot.originalAmount,
        currency: snapshot.sourceCurrency,
        normalization: {
          ...snapshot,
          status,
          targetCurrency: status === "same_currency" ? "JPY" : "USD",
          rate: status === "same_currency" ? "1" : snapshot.rate,
          scale: status === "same_currency" ? 0 : 2,
          normalizedAmount:
            status === "unavailable" ||
            status === "failed" ||
            status === "stale"
              ? null
              : status === "same_currency"
                ? "9007199254740993"
                : snapshot.normalizedAmount,
        },
      }}
      homeCurrency={status === "same_currency" ? "JPY" : "USD"}
    />,
  );
  expect(screen.getByText(/9007199254740993\.123456789/)).toBeInTheDocument();
  expect(screen.getByText(new RegExp(label))).toBeInTheDocument();
  if (status === "unavailable" || status === "failed" || status === "stale")
    expect(screen.getByText(new RegExp(value))).toBeInTheDocument();
  else
    expect(
      screen.getByLabelText(new RegExp(`${label}: ${value}`)),
    ).toBeInTheDocument();
});

it("labels an old THB snapshot as previous basis after home currency changes to USD", () => {
  render(
    <NormalizationStatus
      transaction={{
        ...transaction,
        amount: "123.45",
        normalization: {
          ...snapshot,
          originalAmount: "123.45",
          sourceCurrency: "THB",
          targetCurrency: "THB",
          normalizedAmount: "123.45",
          rate: "1",
          basisChanged: true,
        },
      }}
      homeCurrency="USD"
    />,
  );
  expect(
    screen.getByLabelText("Previous basis: THB 123.45"),
  ).toBeInTheDocument();
  expect(screen.getByLabelText("Expense: THB 123.45")).toBeInTheDocument();
  expect(screen.getByText(/Current home currency: USD/)).toBeInTheDocument();
  expect(screen.queryByText(/Normalized: THB 123.45/)).not.toBeInTheDocument();
});
