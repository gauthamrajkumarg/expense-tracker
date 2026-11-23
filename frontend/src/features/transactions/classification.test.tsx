import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, expect, it, vi } from "vitest";
import { installLedgerApi } from "@/test/ledger-api";
import { category, transaction } from "./test-fixtures";
import { ClassificationEditor } from "./classification-editor";
import { CorrectionHistory } from "./correction-history";

afterEach(() => vi.unstubAllGlobals());
const travel = { ...category, id: "travel", name: "Travel" };
const correction = {
  id: "correction-1",
  previousCategoryId: category.id,
  newCategoryId: travel.id,
  previousIsTaxDeductible: false,
  newIsTaxDeductible: true,
  previousIsReimbursable: false,
  newIsReimbursable: true,
  previousAssignmentSource: "manual",
  newAssignmentSource: "manual",
  previousAppliedRuleId: null,
  newAppliedRuleId: null,
  reasonCode: "user_correction",
  note: "Client trip",
  createdAt: "2026-11-21T10:00:00Z",
  previousVersion: 1,
  newVersion: 2,
  reversesCorrectionId: null,
};

it("saves personal category and tags with accessible wording", async () => {
  const requests: Request[] = [];
  const saved = {
    ...transaction,
    categoryId: travel.id,
    isTaxDeductible: true,
    isReimbursable: true,
    version: 2,
    correctionCount: 1,
  };
  installLedgerApi(async (request) => {
    requests.push(request);
    return Response.json(saved);
  });
  const onSaved = vi.fn();
  const { container } = render(
    <ClassificationEditor
      transaction={transaction}
      categories={[category, travel]}
      onSaved={onSaved}
    />,
  );
  expect(screen.getByText(/not tax advice/i)).toBeInTheDocument();
  await userEvent.selectOptions(screen.getByLabelText("Category"), travel.id);
  await userEvent.click(
    screen.getByRole("checkbox", { name: /tax-deductible marker/i }),
  );
  await userEvent.click(
    screen.getByRole("checkbox", { name: /reimbursable marker/i }),
  );
  await userEvent.type(
    screen.getByLabelText("Reason (optional)"),
    "Client trip",
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Save classification" }),
  );
  expect(onSaved).toHaveBeenCalledWith(
    saved,
    expect.stringContaining("Personal classification saved"),
  );
  expect(await requests[0].json()).toMatchObject({
    categoryId: travel.id,
    isTaxDeductible: true,
    isReimbursable: true,
  });
  expect((await axe(container)).violations).toEqual([]);
});

it("loads before-and-after history and reverses only the latest safe correction", async () => {
  const reversed = { ...transaction, version: 3, correctionCount: 2 };
  installLedgerApi(async (request) =>
    request.method === "GET"
      ? Response.json({ items: [correction], nextCursor: null })
      : Response.json(reversed),
  );
  const onReversed = vi.fn();
  render(
    <CorrectionHistory
      transaction={{ ...transaction, version: 2, correctionCount: 1 }}
      categories={[category, travel]}
      onReversed={onReversed}
    />,
  );
  expect(screen.getByRole("status")).toHaveTextContent(
    "Loading correction history",
  );
  expect(await screen.findByText(/Food.*Travel/)).toBeInTheDocument();
  expect(screen.getByText(/Tax marker: off/)).toBeInTheDocument();
  await userEvent.click(
    screen.getByRole("button", { name: "Reverse this correction" }),
  );
  expect(onReversed).toHaveBeenCalledWith(
    reversed,
    "Latest classification correction reversed.",
  );
});
