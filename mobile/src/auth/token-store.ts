import * as SecureStore from "expo-secure-store";
import type { AuthConfig } from "../config/auth";
import type { CredentialStore } from "./types";

export function createTokenStore(
  config: AuthConfig,
): CredentialStore & { key: string } {
  // An injective UTF-16 hex encoding keeps SecureStore's restricted key alphabet
  // while isolating development/production authorities and public clients.
  const key =
    "refresh." +
    Array.from(config.issuer + "|" + config.clientId, (char) =>
      char.charCodeAt(0).toString(16).padStart(4, "0"),
    ).join("");
  const options = {
    keychainAccessible: SecureStore.WHEN_UNLOCKED_THIS_DEVICE_ONLY,
    keychainService: "expense-tracker.refresh",
  };
  return {
    key,
    get: () => SecureStore.getItemAsync(key, options),
    set: (value) => SecureStore.setItemAsync(key, value, options),
    remove: () => SecureStore.deleteItemAsync(key, options),
  };
}
