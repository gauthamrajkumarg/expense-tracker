import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import Home from "./page";
import { ThemeProvider } from "@/components/theme/theme-provider";

describe("Home", () => {
  it("identifies the product and its cross-border purpose", () => {
    render(
      <ThemeProvider>
        <Home />
      </ThemeProvider>,
    );

    expect(
      screen.getByRole("heading", { name: /expense tracker/i }),
    ).toBeInTheDocument();
    expect(
      screen.getByText(/cross-border personal finance/i),
    ).toBeInTheDocument();
  });
});
