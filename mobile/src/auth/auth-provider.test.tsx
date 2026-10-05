import React from "react";
import { act, create, type ReactTestRenderer } from "react-test-renderer";
import { expect, it, vi } from "vitest";
vi.mock("react-native", () => ({
  View: "View",
  Text: "Text",
  Pressable: "Pressable",
  ScrollView: "ScrollView",
  StyleSheet: { create: (value: unknown) => value },
  AccessibilityInfo: { announceForAccessibility: vi.fn() },
}));
vi.mock("./runtime", () => ({ getNativeSession: vi.fn() }));
import { AuthProvider } from "./auth-provider";
import App, { AccountScreen } from "../../app/index";
import { getNativeSession } from "./runtime";
import { createAuthSession } from "./auth-session";
import { config, fixture, deferred } from "../test/fixtures";
(
  globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }
).IS_REACT_ACT_ENVIRONMENT = true;
it("shows only a fixed accessible alert when native configuration cannot initialize", async () => {
  vi.mocked(getNativeSession).mockImplementation(() => {
    throw new Error("private configuration details");
  });
  let view!: ReactTestRenderer;
  await act(async () => {
    view = create(<App />);
  });
  expect(
    view.root.findByProps({ accessibilityRole: "alert" }).props.children,
  ).toBe("Sign in is unavailable.");
  expect(JSON.stringify(view.toJSON())).not.toContain(
    "private configuration details",
  );
  await act(async () => {
    view.unmount();
  });
});
it("announces uncertain local logout cleanup without claiming provider-only failure", async () => {
  const f = fixture();
  const auth = createAuthSession(config, f);
  await auth.signIn();
  let view!: ReactTestRenderer;
  await act(async () => {
    view = create(
      <AuthProvider session={auth}>
        <AccountScreen />
      </AuthProvider>,
    );
  });
  f.storage.remove.mockRejectedValueOnce(new Error("private storage details"));
  await act(async () => {
    await view.root
      .findByProps({ accessibilityLabel: "Sign out on this device" })
      .props.onPress();
  });
  expect(
    view.root.findByProps({ accessibilityRole: "alert" }).props.children,
  ).toBe("Local sign out could not be confirmed. Retry account check.");
  await act(async () => {
    await view.root
      .findByProps({ accessibilityLabel: "Retry account check" })
      .props.onPress();
  });
  expect(f.readCredential()).toBeNull();
  await act(async () => {
    view.unmount();
  });
});
it("exposes accessible pending sign-in and all/current-device logout controls without credentials", async () => {
  const f = fixture();
  const auth = createAuthSession(config, f);
  let view!: ReactTestRenderer;
  await act(async () => {
    view = create(
      <AuthProvider session={auth}>
        <AccountScreen />
      </AuthProvider>,
    );
  });
  const signIn = view.root.findByProps({ accessibilityLabel: "Sign in" });
  const wait = deferred<{ type: string; url: string }>();
  f.request.prompt.mockImplementation(async () => wait.promise);
  await act(async () => {
    signIn.props.onPress();
    signIn.props.onPress();
  });
  expect(f.request.prompt).toHaveBeenCalledOnce();
  expect(
    view.root.findByProps({ accessibilityLabel: "Sign in" }).props
      .accessibilityState,
  ).toEqual({ disabled: true, busy: true });
  await act(async () => {
    wait.resolve({
      type: "success",
      url: `${config.redirectUri}?code=code&state=random-state`,
    });
  });
  expect(
    view.root.findByProps({ accessibilityLabel: "Sign out on this device" }),
  ).toBeDefined();
  expect(
    view.root.findByProps({ accessibilityLabel: "Sign out on all devices" }),
  ).toBeDefined();
  expect(JSON.stringify(view.toJSON())).not.toContain("access.test");
  await act(async () => {
    await view.root
      .findByProps({ accessibilityLabel: "Sign out on this device" })
      .props.onPress();
  });
  expect(
    view.root.findByProps({ accessibilityLabel: "Sign in" }),
  ).toBeDefined();
  await act(async () => {
    view.unmount();
  });
});
it("shows fixed accessible error, permits retry and blocks duplicate actions", async () => {
  const f = fixture();
  const auth = createAuthSession(config, f);
  let view!: ReactTestRenderer;
  await act(async () => {
    view = create(
      <AuthProvider session={auth}>
        <AccountScreen />
      </AuthProvider>,
    );
  });
  f.request.prompt.mockRejectedValue(new Error("private provider token"));
  await act(async () => {
    await view.root
      .findByProps({ accessibilityLabel: "Sign in" })
      .props.onPress();
  });
  expect(
    view.root.findByProps({ accessibilityRole: "alert" }).props.children,
  ).toBe("Sign in could not be completed. Try again.");
  expect(JSON.stringify(view.toJSON())).not.toContain("private provider token");
  expect(
    view.root.findByProps({ accessibilityLabel: "Sign in" }).props.disabled,
  ).toBe(false);
  await act(async () => {
    view.unmount();
  });
});
