import { render, screen, within } from "@testing-library/react";
import { axe } from "vitest-axe";
import { expect, it } from "vitest";
import { ThemeProvider } from "@/components/theme/theme-provider";
import { ProductShell } from "./product-shell";
import { vi } from "vitest";

vi.mock("next/navigation", () => ({
  usePathname: () => "/transactions",
}));

it("offers equivalent phone bottom and desktop sidebar navigation with a focusable skip destination", async () => {
  const { container } = render(
    <ThemeProvider>
      <ProductShell accountControls={<button>Account</button>}>
        <h1>Transactions</h1>
        <section id="workspace" />
        <section id="accounts" />
        <section id="categories" />
      </ProductShell>
    </ThemeProvider>,
  );
  const mobile = screen.getByRole("navigation", { name: "Mobile primary" });
  const desktop = screen.getByRole("navigation", { name: "Desktop primary" });
  const expected = [
    ["Dashboard", "/dashboard"],
    ["Transactions", "/transactions"],
    ["Imports", "/imports"],
    ["Accounts", "/accounts"],
    ["Categories", "/categories"],
    ["Rules", "/rules"],
    ["Exports", "/exports"],
    ["Profile", "/settings/profile"],
  ] as const;
  for (const [name, href] of expected) {
    expect(within(mobile).getByRole("link", { name })).toHaveAttribute(
      "href",
      href,
    );
    expect(within(desktop).getByRole("link", { name })).toHaveAttribute(
      "href",
      href,
    );
  }
  expect(
    within(mobile).getByRole("link", { name: "Transactions" }),
  ).toHaveAttribute("aria-current", "page");
  expect(
    within(desktop).getByRole("link", { name: "Transactions" }),
  ).toHaveAttribute("aria-current", "page");
  expect(
    within(desktop).getByRole("link", { name: "Dashboard" }),
  ).not.toHaveAttribute("aria-current");
  expect(screen.getByRole("link", { name: "Skip to content" })).toHaveAttribute(
    "href",
    "#main-content",
  );
  expect(screen.getByRole("main")).toHaveAttribute("tabindex", "-1");
  expect((await axe(container)).violations).toEqual([]);
});
