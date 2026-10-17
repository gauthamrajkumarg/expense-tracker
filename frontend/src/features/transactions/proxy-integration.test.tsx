import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, expect, it, vi } from "vitest";
import { proxyApiRequest } from "@/lib/api-proxy";
import { authEnv } from "@/test/auth-env";
import { account, category, transaction } from "./test-fixtures";
import { TransactionForm } from "./transaction-form";
import { TransactionWorkspace } from "./transaction-workspace";
vi.mock("server-only", () => ({}));
vi.mock("@/lib/auth/current-session", () => ({
  getValidAccessToken: async () => "synthetic-token",
  consumeSessionUnavailable: () => false,
  applyCurrentSessionCookie: (response: Response) => response,
}));
afterEach(() => {
  vi.unstubAllGlobals();
  window.history.replaceState(null, "", "/");
});
function installProxy(errors: Record<string, string[]>) {
  vi.stubGlobal("fetch", async (input: Request) => {
    const url = new URL(input.url);
    const request = new Request(
      `${authEnv.APP_ORIGIN}${url.pathname}${url.search}`,
      {
        method: input.method,
        headers: {
          origin: authEnv.APP_ORIGIN,
          "content-type": "application/json",
        },
        body: input.method === "GET" ? undefined : await input.text(),
      },
    );
    return proxyApiRequest(
      request,
      { ...process.env, ...authEnv, API_BASE_URL: "http://private-api:8080" },
      async (target) => {
        const path = new URL(String(target)).pathname;
        if (path === "/api/accounts") return Response.json([account]);
        if (path === "/api/categories") return Response.json([category]);
        if (path === "/api/transactions/summary")
          return Response.json({ accounts: [] });
        return Response.json(
          {
            type: "about:blank",
            title: "One or more validation errors occurred.",
            status: 400,
            errors,
            detail: "PrivateMerchant bearer secret",
            traceId: "private-trace",
          },
          {
            status: 400,
            headers: { "content-type": "application/problem+json" },
          },
        );
      },
    );
  });
}
it("preserves public validation from real proxy through generated adapter to form control", async () => {
  installProxy({ amount: ["Amount must be positive."] });
  render(
    <TransactionForm
      mode="create"
      initialDraft={transaction}
      onSaved={() => undefined}
    />,
  );
  await screen.findByRole("combobox", { name: "Account" });
  await userEvent.click(
    screen.getByRole("button", { name: "Save transaction" }),
  );
  await waitFor(() =>
    expect(screen.getByRole("textbox", { name: "Amount" })).toHaveFocus(),
  );
  expect(
    screen.getByRole("textbox", { name: "Amount" }),
  ).toHaveAccessibleDescription(/Amount must be positive\./);
  expect(screen.queryByText(/PrivateMerchant/)).not.toBeInTheDocument();
});
it("associates proxied filter errors with date and search controls and explains recovery", async () => {
  installProxy({
    from: ["The date range is invalid."],
    query: [
      "Search must contain at most 100 characters without control characters.",
    ],
  });
  window.history.replaceState(
    null,
    "",
    "/?from=2026-10-12&to=2026-10-01&query=cafe",
  );
  render(<TransactionWorkspace />);
  await waitFor(() =>
    expect(screen.getByLabelText("From date")).toHaveAttribute(
      "aria-invalid",
      "true",
    ),
  );
  expect(
    screen.getByRole("searchbox", { name: "Search merchant or note" }),
  ).toHaveAccessibleDescription(
    "Search must contain at most 100 characters without control characters.",
  );
  expect(screen.getByText(/Review your filters/)).toBeInTheDocument();
});
