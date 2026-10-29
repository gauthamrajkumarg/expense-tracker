import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, expect, it, vi } from "vitest";
import { ExportCard } from "./export-card";
afterEach(() => vi.unstubAllGlobals());
it("downloads the owner archive without browser persistence", async () => {
  const click = vi
    .spyOn(HTMLAnchorElement.prototype, "click")
    .mockImplementation(() => {});
  vi.stubGlobal(
    "fetch",
    vi.fn(
      async () =>
        new Response(new Blob(["zip"]), {
          status: 200,
          headers: { "content-disposition": "attachment; filename=owner.zip" },
        }),
    ),
  );
  vi.stubGlobal("URL", {
    createObjectURL: vi.fn(() => "blob:test"),
    revokeObjectURL: vi.fn(),
  });
  vi.stubGlobal("localStorage", { setItem: vi.fn() });
  render(<ExportCard />);
  await userEvent.click(
    screen.getByRole("button", { name: "Download my data" }),
  );
  expect(await screen.findByRole("status")).toHaveTextContent(
    "Export downloaded",
  );
  expect(click).toHaveBeenCalledOnce();
  expect(localStorage.setItem).not.toHaveBeenCalled();
});
