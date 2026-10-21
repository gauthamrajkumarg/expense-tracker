import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, expect, it, vi } from "vitest";
import { installLedgerApi } from "@/test/ledger-api";
import { RecalculationPanel } from "./recalculation-panel";

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
  sessionStorage.clear();
});

it("requires confirmation, reports a partial page, and retries its incoming cursor before continuing", async () => {
  const bodies: Record<string, unknown>[] = [];
  installLedgerApi(async (request) => {
    bodies.push(await request.json());
    return Response.json({
      available: 2,
      sameCurrency: 1,
      stale: 0,
      unavailable: 1,
      failed: bodies.length === 1 ? 1 : 0,
      nextCursor: "next-page",
      targetCurrency: "USD",
    });
  });
  const refresh = vi.fn();
  render(
    <RecalculationPanel
      homeCurrency="USD"
      ownerId="owner-a"
      onRefresh={refresh}
    />,
  );
  await userEvent.click(
    await screen.findByRole("button", { name: "Recalculate values" }),
  );
  expect(bodies).toHaveLength(0);
  expect(screen.getByText(/all your transactions/)).toBeInTheDocument();
  await userEvent.click(
    screen.getByRole("button", { name: "Confirm recalculation" }),
  );
  const panel = screen.getByRole("region", {
    name: "Recalculate normalized values",
  });
  await waitFor(() =>
    expect(within(panel).getByText(/Failed: 1/)).toBeInTheDocument(),
  );
  expect(within(panel).getByText(/Available: 2/)).toBeInTheDocument();
  expect(within(panel).getByText(/target USD/)).toBeInTheDocument();
  expect(refresh).toHaveBeenCalledTimes(1);
  expect(
    Object.keys(
      JSON.parse(
        sessionStorage.getItem(
          "expense-tracker:pending-recalculation:owner-a",
        )!,
      ),
    ).sort(),
  ).toEqual(["id", "incomingCursor", "target"]);
  await userEvent.click(
    within(panel).getByRole("button", { name: "Retry same page" }),
  );
  await waitFor(() => expect(bodies).toHaveLength(2));
  expect(bodies[1]).toEqual(bodies[0]);
  await userEvent.click(
    within(panel).getByRole("button", { name: "Continue to next page" }),
  );
  await waitFor(() => expect(bodies).toHaveLength(3));
  expect(bodies[2].operationId).toBe(bodies[0].operationId);
  expect(bodies[2].cursor).toBe("next-page");
  expect(bodies[2].limit).toBe(50);
});

it("keeps an ambiguous page recoverable with the same operation and cursor", async () => {
  const bodies: Record<string, unknown>[] = [];
  let lost = true;
  installLedgerApi(async (request) => {
    bodies.push(await request.json());
    if (lost) throw new Error("response lost");
    return Response.json({
      available: 1,
      sameCurrency: 0,
      stale: 0,
      unavailable: 0,
      failed: 0,
      nextCursor: null,
      targetCurrency: "USD",
    });
  });
  render(
    <RecalculationPanel
      homeCurrency="USD"
      ownerId="owner-a"
      onRefresh={() => {}}
    />,
  );
  await userEvent.click(
    await screen.findByRole("button", { name: "Recalculate values" }),
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Confirm recalculation" }),
  );
  await screen.findByText(/could not confirm this page/);
  lost = false;
  await userEvent.click(
    screen.getByRole("button", { name: "Retry same page" }),
  );
  await screen.findByText(/This recalculation is complete/);
  expect(bodies).toHaveLength(2);
  expect(bodies[1]).toEqual(bodies[0]);
});

it("fences an expired authorization and offers sign in instead of another mutation", async () => {
  const bodies: Record<string, unknown>[] = [];
  installLedgerApi(async (request) => {
    bodies.push(await request.json());
    return Response.json(
      { title: "Unauthorized", status: 401 },
      { status: 401 },
    );
  });
  render(
    <RecalculationPanel
      homeCurrency="USD"
      ownerId="owner-a"
      onRefresh={() => {}}
    />,
  );
  await userEvent.click(
    await screen.findByRole("button", { name: "Recalculate values" }),
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Confirm recalculation" }),
  );
  expect(
    await screen.findByRole("link", { name: "Sign in again" }),
  ).toHaveAttribute("href", "/auth/login");
  expect(
    screen.queryByRole("button", { name: "Retry same page" }),
  ).not.toBeInTheDocument();
  expect(bodies).toHaveLength(1);
});

it("restores an expired operation after sign-in and explicitly retries the same page", async () => {
  const bodies: Record<string, unknown>[] = [];
  let authorized = false;
  installLedgerApi(async (request) => {
    bodies.push(await request.json());
    return bodies.length === 1
      ? Response.json({
          available: 1,
          sameCurrency: 0,
          stale: 0,
          unavailable: 0,
          failed: 0,
          nextCursor: "next-page",
          targetCurrency: "USD",
        })
      : authorized
        ? Response.json({
            available: 1,
            sameCurrency: 0,
            stale: 0,
            unavailable: 0,
            failed: 0,
            nextCursor: null,
            targetCurrency: "USD",
          })
        : Response.json(
            { title: "Unauthorized", status: 401 },
            { status: 401 },
          );
  });
  const first = render(
    <RecalculationPanel
      homeCurrency="USD"
      ownerId="owner-a"
      onRefresh={() => {}}
    />,
  );
  await userEvent.click(
    await screen.findByRole("button", { name: "Recalculate values" }),
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Confirm recalculation" }),
  );
  await userEvent.click(
    await screen.findByRole("button", { name: "Continue to next page" }),
  );
  await screen.findByRole("link", { name: "Sign in again" });
  first.unmount();
  authorized = true;
  render(
    <RecalculationPanel
      homeCurrency="USD"
      ownerId="owner-a"
      onRefresh={() => {}}
    />,
  );
  expect(
    await screen.findByRole("button", { name: "Retry same page" }),
  ).toBeVisible();
  expect(bodies).toHaveLength(2);
  await userEvent.click(
    screen.getByRole("button", { name: "Retry same page" }),
  );
  await screen.findByText("This recalculation is complete.");
  expect(bodies).toHaveLength(3);
  expect(bodies[2]).toEqual(bodies[1]);
  expect(bodies[2].operationId).toBe(bodies[0].operationId);
  expect(bodies[2].cursor).toBe("next-page");
  expect(
    sessionStorage.getItem("expense-tracker:pending-recalculation:owner-a"),
  ).toBeNull();
});

it("does not expose another owner's retained recalculation", async () => {
  const bodies: Record<string, unknown>[] = [];
  installLedgerApi(async (request) => {
    bodies.push(await request.json());
    return Response.json(
      { title: "Unauthorized", status: 401 },
      { status: 401 },
    );
  });
  const first = render(
    <RecalculationPanel
      homeCurrency="USD"
      ownerId="owner-a"
      onRefresh={() => {}}
    />,
  );
  await userEvent.click(
    await screen.findByRole("button", { name: "Recalculate values" }),
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Confirm recalculation" }),
  );
  await screen.findByRole("link", { name: "Sign in again" });
  first.unmount();
  render(
    <RecalculationPanel
      homeCurrency="THB"
      ownerId="owner-b"
      onRefresh={() => {}}
    />,
  );
  expect(
    await screen.findByRole("button", { name: "Recalculate values" }),
  ).toBeVisible();
  expect(
    screen.queryByRole("button", { name: "Retry same page" }),
  ).not.toBeInTheDocument();
  expect(bodies).toHaveLength(1);
});

it("does not send a recalculation when recovery metadata cannot be retained", async () => {
  const bodies: Record<string, unknown>[] = [];
  installLedgerApi(async (request) => {
    bodies.push(await request.json());
    return Response.json({});
  });
  render(
    <RecalculationPanel
      homeCurrency="USD"
      ownerId="owner-a"
      onRefresh={() => {}}
    />,
  );
  await userEvent.click(
    await screen.findByRole("button", { name: "Recalculate values" }),
  );
  vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
    throw new Error("Storage unavailable");
  });
  await userEvent.click(
    screen.getByRole("button", { name: "Confirm recalculation" }),
  );
  expect(await screen.findByRole("alert")).toHaveTextContent(
    "no new request was sent",
  );
  expect(bodies).toHaveLength(0);
});

it("blocks a fresh operation when retained metadata is invalid", async () => {
  sessionStorage.setItem(
    "expense-tracker:pending-recalculation:owner-a",
    JSON.stringify({
      id: "invalid",
      incomingCursor: "next-page",
      target: "USD",
    }),
  );
  render(
    <RecalculationPanel
      homeCurrency="USD"
      ownerId="owner-a"
      onRefresh={() => {}}
    />,
  );
  expect(await screen.findByRole("alert")).toHaveTextContent(
    "Restore session storage",
  );
  expect(
    screen.queryByRole("button", { name: "Recalculate values" }),
  ).not.toBeInTheDocument();
});
