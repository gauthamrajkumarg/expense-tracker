import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, expect, it, vi } from "vitest";
import { installLedgerApi } from "@/test/ledger-api";
import { RecurringWorkspace } from "./recurring-workspace";
afterEach(() => vi.unstubAllGlobals());
const candidate = {
  fingerprint: `v1_${"a".repeat(64)}`,
  displayName: "Very long coffee membership",
  normalizedMerchant: "COFFEE",
  currency: "THB",
  cadence: "monthly",
  occurrenceCount: 3,
  gapCount: 2,
  matchingGapCount: 2,
  lastOccurrence: "2026-03-01",
  nextExpectedDate: "2026-04-01",
  medianAmount: "100",
  minimumAmount: "90",
  maximumAmount: "110",
  isVariableAmount: true,
  confidenceExplanation: "2 of 2 gaps fit monthly; amounts are variable.",
  evidence: [
    {
      transactionId: "t1",
      occurredOn: "2026-01-01",
      amount: "90",
      currency: "THB",
    },
  ],
  decisionState: "undecided",
  decisionVersion: null,
};
it("shows likely evidence and confirms explicitly with accessible controls", async () => {
  let confirmed = false;
  installLedgerApi(async (request) => {
    if (request.method === "GET")
      return Response.json({
        confirmed: confirmed
          ? [{ ...candidate, decisionState: "confirmed", decisionVersion: 1 }]
          : [],
        likely: confirmed ? [] : [candidate],
        dismissed: [],
      });
    confirmed = true;
    return Response.json({
      fingerprint: candidate.fingerprint,
      state: "confirmed",
      displayName: null,
      correctedCadence: null,
      isActive: true,
      version: 1,
      eventCount: 1,
    });
  });
  const { container } = render(<RecurringWorkspace />);
  expect(screen.getByRole("status")).toHaveTextContent("Loading recurring");
  expect(
    await screen.findByText("Very long coffee membership"),
  ).toBeInTheDocument();
  expect(screen.getByText("THB 90–110")).toBeInTheDocument();
  await userEvent.click(screen.getByText("Review evidence"));
  expect(screen.getByText(/2026-01-01/)).toBeInTheDocument();
  await userEvent.click(screen.getByRole("button", { name: "Confirm" }));
  await waitFor(() =>
    expect(screen.getByRole("status")).toHaveTextContent("confirmed"),
  );
  expect(
    await screen.findByText("No likely recurring expenses found."),
  ).toBeInTheDocument();
  expect((await axe(container)).violations).toEqual([]);
});
