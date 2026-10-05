import { expect, it, vi } from "vitest";
vi.mock("expo-secure-store", () => ({
  WHEN_UNLOCKED_THIS_DEVICE_ONLY: 7,
  getItemAsync: vi.fn(async () => "refresh.test"),
  setItemAsync: vi.fn(async () => {}),
  deleteItemAsync: vi.fn(async () => {}),
}));
import * as SecureStore from "expo-secure-store";
import { createTokenStore } from "./token-store";
import { config } from "../test/fixtures";
it("stores refresh only in an issuer-scoped device-only secure credential slot", async () => {
  const store = createTokenStore(config);
  expect(await store.get()).toBe("refresh.test");
  await store.set("rotated.refresh");
  await store.remove();
  expect(SecureStore.setItemAsync).toHaveBeenCalledWith(
    expect.any(String),
    "rotated.refresh",
    { keychainAccessible: 7, keychainService: "expense-tracker.refresh" },
  );
  const get = vi.mocked(SecureStore.getItemAsync).mock.calls[0];
  const set = vi.mocked(SecureStore.setItemAsync).mock.calls[0];
  const remove = vi.mocked(SecureStore.deleteItemAsync).mock.calls[0];
  expect(get[0]).toBe(set[0]);
  expect(remove[0]).toBe(set[0]);
  expect(
    createTokenStore({
      ...config,
      issuer: "https://other/realms/expense-tracker",
    }).key,
  ).not.toBe(store.key);
});
