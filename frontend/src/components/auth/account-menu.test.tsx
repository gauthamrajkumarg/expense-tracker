import {
  act,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AccountMenu } from "./account-menu";
import { StrictMode } from "react";

const fetcher = vi.fn<typeof fetch>();
const session = (authenticated: boolean) => Response.json({ authenticated });
beforeEach(() => {
  fetcher.mockReset();
  vi.stubGlobal("fetch", fetcher);
});
afterEach(() => vi.unstubAllGlobals());
const openAccount = async () => {
  const summary = await screen.findByText("Account", { selector: "summary" });
  await userEvent.click(summary);
  return screen.getByRole("navigation", { name: "Account" });
};

describe("private account controls", () => {
  it("ignores a canceled first mount in React StrictMode", async () => {
    let firstFailure!: (error: Error) => void;
    let secondSuccess!: (response: Response) => void;
    fetcher
      .mockImplementationOnce(
        () =>
          new Promise((_resolve, reject) => {
            firstFailure = reject;
          }),
      )
      .mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            secondSuccess = resolve;
          }),
      );
    render(
      <StrictMode>
        <AccountMenu />
      </StrictMode>,
    );
    await act(async () => firstFailure(new Error("canceled-private-detail")));
    await act(async () => secondSuccess(session(false)));
    expect(
      await screen.findByRole("link", { name: "Sign in" }),
    ).toBeInTheDocument();
    expect(screen.queryByRole("alert")).toBeNull();
  });
  it("announces loading then provides a keyboard accessible login link using only boolean session data", async () => {
    let complete!: (response: Response) => void;
    fetcher.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          complete = resolve;
        }),
    );
    const { container } = render(<AccountMenu />);
    expect(screen.getByRole("status")).toHaveTextContent("Checking account");
    await act(async () => complete(session(false)));
    const login = await screen.findByRole("link", { name: "Sign in" });
    expect(login).toHaveAttribute("href", "/auth/login");
    await userEvent.tab();
    expect(login).toHaveFocus();
    expect(login.className).toMatch(/focus-visible/);
    expect(fetcher).toHaveBeenCalledWith(
      "/auth/session",
      expect.objectContaining({
        credentials: "same-origin",
        cache: "no-store",
        redirect: "error",
        signal: expect.any(AbortSignal),
      }),
    );
    expect(container.querySelector("input")).toBeNull();
    expect((await axe(container)).violations).toEqual([]);
  });
  it("exposes both labeled POST forms in an accessible account disclosure without hidden credentials", async () => {
    fetcher.mockResolvedValueOnce(session(true));
    const { container } = render(<AccountMenu />);
    const account = await openAccount();
    expect(within(account).getByText("Signed in")).toBeInTheDocument();
    for (const [label, action] of [
      ["Sign out this device", "/auth/logout"],
      ["Sign out all devices", "/auth/logout-all"],
    ]) {
      const button = within(account).getByRole("button", { name: label });
      expect(button.closest("form")).toHaveAttribute("method", "post");
      expect(button.closest("form")).toHaveAttribute("action", action);
      expect(button).toHaveAttribute("type", "submit");
      expect(button.className).toMatch(/focus-visible/);
    }
    expect(container.innerHTML).not.toMatch(
      /et_session|accessToken|refreshToken|idToken|csrf|keycloak|user-a/i,
    );
    expect(container.querySelector("input")).toBeNull();
    expect((await axe(container)).violations).toEqual([]);
  });
  it.each(["Sign out this device", "Sign out all devices"])(
    "prevents duplicate submissions and announces pending %s",
    async (label) => {
      let complete!: (response: Response) => void;
      fetcher.mockResolvedValueOnce(session(true)).mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            complete = resolve;
          }),
      );
      render(<AccountMenu />);
      await openAccount();
      const button = screen.getByRole("button", { name: label });
      const form = button.closest("form")!;
      await userEvent.click(button);
      expect(screen.getByRole("status")).toHaveTextContent("Signing out");
      expect(
        screen.getByRole("button", { name: "Sign out this device" }),
      ).toBeDisabled();
      expect(
        screen.getByRole("button", { name: "Sign out all devices" }),
      ).toBeDisabled();
      await act(async () => {
        fireEvent.submit(form);
        await Promise.resolve();
      });
      expect(fetcher).toHaveBeenCalledTimes(2);
      expect(
        screen.getByRole("button", { name: "Sign out all devices" }),
      ).toBeDisabled();
      expect(fetcher).toHaveBeenLastCalledWith(
        label === "Sign out this device" ? "/auth/logout" : "/auth/logout-all",
        expect.objectContaining({
          method: "POST",
          redirect: "manual",
          credentials: "same-origin",
        }),
      );
      await act(async () =>
        complete(
          new Response(null, { status: 303, headers: { location: "/" } }),
        ),
      );
      expect(
        await screen.findByRole("link", { name: "Sign in" }),
      ).toHaveFocus();
      expect(screen.getByRole("status")).toHaveTextContent("Signed out");
    },
  );
  it("handles the browser's opaque manual redirect as logout success", async () => {
    fetcher.mockResolvedValueOnce(session(true)).mockResolvedValueOnce({
      type: "opaqueredirect",
      body: null,
    } as Response);
    render(<AccountMenu />);
    await openAccount();
    await userEvent.click(
      screen.getByRole("button", { name: "Sign out this device" }),
    );
    expect(
      await screen.findByRole("link", { name: "Sign in" }),
    ).toBeInTheDocument();
  });
  it.each([429, 503])(
    "shows safe retry guidance and keeps signed-in controls after logout-all %s",
    async (status) => {
      fetcher
        .mockResolvedValueOnce(session(true))
        .mockResolvedValueOnce(
          new Response("private-host private-token", { status }),
        )
        .mockResolvedValueOnce(session(true))
        .mockResolvedValueOnce(new Response(null, { status: 303 }));
      const { container } = render(<AccountMenu />);
      await openAccount();
      await userEvent.click(
        screen.getByRole("button", { name: "Sign out all devices" }),
      );
      const alert = await screen.findByRole("alert");
      expect(alert).toHaveTextContent(/could not complete.*try again/i);
      expect(alert).toHaveFocus();
      expect(container.textContent).not.toMatch(/private-host|private-token/);
      const retry = screen.getByRole("button", {
        name: "Sign out all devices",
      });
      expect(retry).toBeEnabled();
      expect((await axe(container)).violations).toEqual([]);
      await userEvent.click(retry);
      expect(
        await screen.findByRole("link", { name: "Sign in" }),
      ).toBeInTheDocument();
    },
  );
  it("reflects local sign-out after a partial current-device failure without claiming remote success", async () => {
    fetcher
      .mockResolvedValueOnce(session(true))
      .mockResolvedValueOnce(
        new Response("private-provider-detail", { status: 503 }),
      )
      .mockResolvedValueOnce(session(false));
    render(<AccountMenu />);
    await openAccount();
    await userEvent.click(
      screen.getByRole("button", { name: "Sign out this device" }),
    );
    expect(
      await screen.findByRole("link", { name: "Sign in" }),
    ).toBeInTheDocument();
    expect(screen.getByRole("alert")).toHaveTextContent(
      /signed out here.*could not confirm.*other sessions/i,
    );
  });
  it("shows sign-in guidance when a session expires during logout-all", async () => {
    fetcher
      .mockResolvedValueOnce(session(true))
      .mockResolvedValueOnce(new Response("private-expiry", { status: 401 }))
      .mockResolvedValueOnce(session(false));
    render(<AccountMenu />);
    await openAccount();
    await userEvent.click(
      screen.getByRole("button", { name: "Sign out all devices" }),
    );
    expect(
      await screen.findByRole("link", { name: "Sign in" }),
    ).toBeInTheDocument();
    expect(screen.getByRole("alert")).toHaveTextContent(
      /session ended.*sign in/i,
    );
  });
  it.each(["network", "bad-json", "missing-boolean", "503"])(
    "offers an explicit retry after unavailable session status: %s",
    async (failure) => {
      if (failure === "network")
        fetcher.mockRejectedValueOnce(new Error("private-network-token"));
      else
        fetcher.mockResolvedValueOnce(
          failure === "bad-json"
            ? new Response("private-json")
            : failure === "503"
              ? new Response("private-outage", { status: 503 })
              : Response.json({ accessToken: "private-token" }),
        );
      fetcher.mockResolvedValueOnce(session(false));
      const { container } = render(<AccountMenu />);
      expect(await screen.findByRole("alert")).toHaveTextContent(
        "Account unavailable. Try again.",
      );
      expect(container.textContent).not.toMatch(/private/);
      await userEvent.click(
        screen.getByRole("button", { name: "Retry account status" }),
      );
      expect(
        await screen.findByRole("link", { name: "Sign in" }),
      ).toBeInTheDocument();
    },
  );
  it("reconciles session status after an uncertain logout network failure without automatically retrying the POST", async () => {
    fetcher
      .mockResolvedValueOnce(session(true))
      .mockRejectedValueOnce(new Error("private-detail"))
      .mockResolvedValueOnce(session(true));
    render(<AccountMenu />);
    await openAccount();
    await userEvent.click(
      screen.getByRole("button", { name: "Sign out all devices" }),
    );
    expect(await screen.findByRole("alert")).toHaveTextContent(
      /could not complete.*try again/i,
    );
    expect(
      fetcher.mock.calls.filter(([, init]) => init?.method === "POST"),
    ).toHaveLength(1);
  });
  it("cancels an in-flight account check when unmounted", async () => {
    fetcher.mockImplementationOnce(() => new Promise(() => {}));
    const { unmount } = render(<AccountMenu />);
    const signal = fetcher.mock.calls[0][1]?.signal;
    unmount();
    expect(signal?.aborted).toBe(true);
    await waitFor(() => expect(fetcher).toHaveBeenCalledOnce());
  });
});
