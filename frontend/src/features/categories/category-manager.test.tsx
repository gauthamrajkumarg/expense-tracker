import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, expect, it, vi } from "vitest";
import { category, installLedgerApi } from "@/test/ledger-api";
import { CategoryManager } from "./category-manager";
afterEach(() => vi.unstubAllGlobals());
it("labels system defaults without mutation controls and creates personal categories", async () => {
  installLedgerApi(async (request) =>
    request.method === "POST"
      ? Response.json(
          {
            ...category,
            id: "personal",
            name: "Travel",
            isSystemDefault: false,
          },
          { status: 201 },
        )
      : undefined,
  );
  const { container } = render(
    <CategoryManager initialCategories={[category]} />,
  );
  expect(
    screen.queryByRole("button", { name: "Edit Food" }),
  ).not.toBeInTheDocument();
  expect(screen.getByText("System default · Expense")).toBeInTheDocument();
  await userEvent.type(
    screen.getByRole("textbox", { name: "Category name" }),
    "Travel",
  );
  await userEvent.click(screen.getByRole("button", { name: "Add category" }));
  expect(
    await screen.findByRole("button", { name: "Edit Travel" }),
  ).toBeInTheDocument();
  expect((await axe(container)).violations).toEqual([]);
});
it("edits and archives personal categories using their current version", async () => {
  const personal = { ...category, name: "Travel", isSystemDefault: false };
  installLedgerApi(async (request) => {
    if (request.method === "PATCH") {
      expect(await request.json()).toEqual({
        name: "Trips",
        transactionType: "expense",
        icon: "utensils",
        colorToken: "orange",
        version: 1,
      });
      return Response.json({ ...personal, name: "Trips", version: 2 });
    }
    if (request.method === "DELETE") {
      expect(new URL(request.url).searchParams.get("version")).toBe("2");
      return Response.json({
        ...personal,
        name: "Trips",
        version: 3,
        status: "archived",
      });
    }
  });
  render(<CategoryManager initialCategories={[personal]} />);
  await userEvent.click(screen.getByRole("button", { name: "Edit Travel" }));
  const field = screen.getByRole("textbox", { name: "Category name" });
  await userEvent.clear(field);
  await userEvent.type(field, "Trips");
  await userEvent.click(screen.getByRole("button", { name: "Save category" }));
  await userEvent.click(
    await screen.findByRole("button", { name: "Archive Trips" }),
  );
  expect(await screen.findByRole("status")).toHaveTextContent(
    "Category archived.",
  );
  expect(
    screen.queryByRole("button", { name: "Edit Trips" }),
  ).not.toBeInTheDocument();
});
it("preserves rejected values, focuses name, and reloads conflicts without silently retrying writes", async () => {
  let status = 400;
  const onChanged = vi.fn();
  installLedgerApi(async (request) =>
    request.method === "POST"
      ? Response.json(
          { errors: { name: ["A category with this name already exists."] } },
          { status },
        )
      : undefined,
  );
  render(
    <CategoryManager initialCategories={[category]} onChanged={onChanged} />,
  );
  await userEvent.type(
    screen.getByRole("textbox", { name: "Category name" }),
    "Travel",
  );
  await userEvent.click(screen.getByRole("button", { name: "Add category" }));
  await waitFor(() =>
    expect(
      screen.getByRole("textbox", { name: "Category name" }),
    ).toHaveFocus(),
  );
  expect(screen.getByRole("textbox", { name: "Category name" })).toHaveValue(
    "Travel",
  );
  status = 409;
  await userEvent.click(screen.getByRole("button", { name: "Add category" }));
  await userEvent.click(
    await screen.findByRole("button", { name: "Reload categories" }),
  );
  expect(screen.getByRole("textbox", { name: "Category name" })).toHaveValue(
    "Travel",
  );
  expect(screen.getByRole("status")).toHaveTextContent(/review/i);
  expect(onChanged).toHaveBeenCalledOnce();
});
