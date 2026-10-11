import { render, screen, within } from "@testing-library/react";
import { axe } from "vitest-axe";
import { expect, it } from "vitest";
import { ThemeProvider } from "@/components/theme/theme-provider";
import { ProductShell } from "./product-shell";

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
  for (const name of ["Transactions", "Accounts", "Categories"]) {
    expect(within(mobile).getByRole("link", { name })).toHaveAttribute(
      "href",
      within(desktop).getByRole("link", { name }).getAttribute("href"),
    );
  }
  expect(screen.getByRole("link", { name: "Skip to content" })).toHaveAttribute(
    "href",
    "#main-content",
  );
  expect(screen.getByRole("main")).toHaveAttribute("tabindex", "-1");
  expect((await axe(container)).violations).toEqual([]);
});
