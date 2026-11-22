import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, expect, it, vi } from "vitest";
import { category, installLedgerApi } from "@/test/ledger-api";
import { RuleManager } from "./rule-manager";

afterEach(() => vi.unstubAllGlobals());

it("previews, saves, explicitly applies, edits, and disables a rule", async () => {
  const requests: Request[] = [];
  installLedgerApi(async (request) => {
    requests.push(request);
    const path = new URL(request.url).pathname;
    if (request.method === "GET") return Response.json([]);
    const body =
      request.method === "DELETE"
        ? null
        : await request
            .clone()
            .json()
            .catch(() => null);
    const rule = {
      ...body,
      id: "rule-1",
      isEnabled: request.method !== "DELETE",
      createdAt: "2026-10-01T00:00:00Z",
      updatedAt: "2026-10-01T00:00:00Z",
      version: request.method === "PATCH" ? 2 : 1,
    };
    if (path.endsWith("/preview"))
      return Response.json({
        rule,
        totalMatches: 2,
        winningMatches: 1,
        shadowedMatches: 0,
        protectedMatches: 1,
        sample: [
          {
            transactionId: "tx-1",
            occurredOn: "2026-10-01",
            merchant: "Moon Cafe",
            description: "Lunch",
            currentCategoryId: "category-1",
            version: 1,
            categoryAssignmentSource: "manual",
          },
        ],
      });
    if (path.endsWith("/apply"))
      return Response.json({
        ruleId: "rule-1",
        matchedCount: 2,
        appliedCount: 1,
        protectedCount: 1,
        shadowedCount: 0,
        correctionCount: 1,
      });
    return Response.json(rule, {
      status: request.method === "POST" ? 201 : 200,
    });
  });
  const { container } = render(<RuleManager categories={[category]} />);
  await screen.findByText("No rules yet.");
  await userEvent.type(
    screen.getByRole("textbox", { name: "Rule name" }),
    "Coffee",
  );
  await userEvent.type(
    screen.getByRole("textbox", { name: "Matching text" }),
    "Cafe",
  );
  expect(screen.getByRole("button", { name: "Apply rule" })).toBeDisabled();
  await userEvent.click(
    screen.getByRole("button", { name: "Preview matches" }),
  );
  expect(
    await screen.findByText("2 matching transactions"),
  ).toBeInTheDocument();
  expect(screen.getByText(/Moon Cafe/)).toBeInTheDocument();
  expect(screen.getByText(/1 winning.*1 protected/i)).toBeInTheDocument();
  await userEvent.click(screen.getByRole("button", { name: "Save rule" }));
  await userEvent.click(screen.getByRole("button", { name: "Apply rule" }));
  expect(await screen.findByRole("status")).toHaveTextContent(
    "1 updated · 1 protected · 0 shadowed",
  );
  await userEvent.click(screen.getByRole("button", { name: "Edit Coffee" }));
  await userEvent.click(screen.getByRole("button", { name: "Disable Coffee" }));
  expect(
    screen.queryByRole("button", { name: "Edit Coffee" }),
  ).not.toBeInTheDocument();
  expect(requests.some((request) => request.method === "PATCH")).toBe(false);
  expect((await axe(container)).violations).toEqual([]);
});

it("shows loading and focuses the rejected field while preserving its value", async () => {
  let resolve!: (value: Response) => void;
  installLedgerApi(async (request) => {
    if (request.method === "GET")
      return new Promise<Response>((done) => (resolve = done));
    return Response.json(
      { errors: { matchText: ["Enter matching text."] } },
      { status: 400 },
    );
  });
  render(<RuleManager categories={[category]} />);
  expect(screen.getByRole("status")).toHaveTextContent("Loading rules");
  resolve(Response.json([]));
  await screen.findByText("No rules yet.");
  const matchText = screen.getByRole("textbox", { name: "Matching text" });
  await userEvent.type(matchText, "Cafe");
  await userEvent.click(
    screen.getByRole("button", { name: "Preview matches" }),
  );
  await waitFor(() => expect(matchText).toHaveFocus());
  expect(matchText).toHaveValue("Cafe");
});
