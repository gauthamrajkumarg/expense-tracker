import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, expect, it, vi } from "vitest";
import { installLedgerApi } from "@/test/ledger-api";
import { RecalculationPanel } from "./recalculation-panel";

afterEach(() => vi.unstubAllGlobals());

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
    screen.getByRole("button", { name: "Recalculate values" }),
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
    screen.getByRole("button", { name: "Recalculate values" }),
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
    screen.getByRole("button", { name: "Recalculate values" }),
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
