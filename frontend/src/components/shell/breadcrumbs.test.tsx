import { render, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { Breadcrumbs } from "./breadcrumbs";

describe("Breadcrumbs", () => {
  it("shows a linked home and unlinked current workspace page", () => {
    render(<Breadcrumbs pathname="/transactions" />);

    const navigation = screen.getByRole("navigation", {
      name: "Breadcrumb",
    });
    const items = within(navigation).getAllByRole("listitem");
    expect(items).toHaveLength(2);
    expect(within(items[0]).getByRole("link", { name: "Home" })).toHaveAttribute(
      "href",
      "/dashboard",
    );
    expect(items[1]).toHaveTextContent("Transactions");
    expect(items[1]).toHaveAttribute("aria-current", "page");
    expect(within(items[1]).queryByRole("link")).not.toBeInTheDocument();
  });

  it("shows every settings segment without linking the current page", () => {
    render(<Breadcrumbs pathname="/settings/profile" />);

    const navigation = screen.getByRole("navigation", {
      name: "Breadcrumb",
    });
    const items = within(navigation).getAllByRole("listitem");
    expect(items.map((item) => item.textContent)).toEqual([
      "Home",
      "Settings",
      "Profile",
    ]);
    expect(items[2]).toHaveAttribute("aria-current", "page");
  });

  it("renders nothing for a path outside the workspace registry", () => {
    const { container } = render(<Breadcrumbs pathname="/not-a-workspace" />);
    expect(container).toBeEmptyDOMElement();
  });
});
