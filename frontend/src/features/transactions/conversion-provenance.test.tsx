import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { expect, it } from "vitest";
import { ConversionProvenance } from "./conversion-provenance";
import { transaction } from "./test-fixtures";

const normalization = {
  id: "snapshot",
  operationId: "operation",
  transactionVersion: 1,
  originalAmount: "100.0001",
  sourceCurrency: "JPY",
  normalizedAmount: "0.66",
  targetCurrency: "USD",
  rate: "0.0066",
  provider: "Synthetic historical fixtures",
  dataSetVersion: "2026-test-v1",
  effectiveDate: "2026-10-11",
  effectiveAt: "2026-10-11T23:59:00Z",
  retrievedAt: "2026-10-12T00:00:00Z",
  createdAt: "2026-10-12T00:00:00Z",
  roundingRule: "midpoint-to-even",
  scale: 2,
  status: "available",
  reason: null,
  derivation: "inverse",
  basisChanged: false,
  transactionVersionCurrent: true,
} satisfies NonNullable<typeof transaction.normalization>;

it("discloses reproducible rate direction and exact calendar effective date with a keyboard button", async () => {
  render(<ConversionProvenance normalization={normalization} />);
  const disclosure = screen.getByRole("button", { name: /Conversion details/ });
  disclosure.focus();
  await userEvent.keyboard("{Enter}");
  expect(screen.getByText(/1 JPY = 0.0066 USD/)).toBeInTheDocument();
  expect(screen.getByText("2026-10-11")).toBeInTheDocument();
  expect(screen.getByText(/Synthetic historical fixtures/)).toBeInTheDocument();
  expect(screen.getByText(/2026-test-v1/)).toBeInTheDocument();
  expect(screen.getByText(/midpoint-to-even/)).toBeInTheDocument();
  expect(screen.getByText(/inverse/)).toBeInTheDocument();
});
