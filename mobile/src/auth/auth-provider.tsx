import React, {
  createContext,
  useContext,
  useEffect,
  useRef,
  useState,
  useSyncExternalStore,
  type ReactNode,
} from "react";
import type { AuthSession } from "./types";
import { getNativeSession } from "./runtime";
import { LocalCleanupError } from "./auth-session";

type Action = "signIn" | "signOut" | "signOutAll" | "retry";
interface AuthView {
  signedIn: boolean;
  ready: boolean;
  pending: boolean;
  error: string | null;
  signIn(): Promise<void>;
  signOut(): Promise<void>;
  signOutAll(): Promise<void>;
  retry(): Promise<void>;
  getAccessToken(): Promise<string | null>;
  apiFetch(path: string, init?: RequestInit): Promise<Response>;
}
const AuthContext = createContext<AuthView | null>(null);
const errors: Record<Action, string> = {
  signIn: "Sign in could not be completed. Try again.",
  signOut:
    "Signed out on this device. Provider sign out could not be confirmed.",
  signOutAll: "All-device sign out could not be completed. Try again.",
  retry: "Authentication is temporarily unavailable. Try again.",
};
export function AuthProvider({
  children,
  session: supplied,
}: {
  children: ReactNode;
  session?: AuthSession;
}) {
  const [session] = useState(() => supplied ?? getNativeSession());
  const state = useSyncExternalStore(
    session.subscribe,
    session.getSnapshot,
    session.getSnapshot,
  );
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const active = useRef(false);
  const mounted = useRef(true);
  useEffect(() => {
    mounted.current = true;
    let live = true;
    session.initialize().catch(() => {
      if (live) setError(errors.retry);
    });
    return () => {
      live = false;
      mounted.current = false;
    };
  }, [session]);
  async function run(action: Action) {
    if (active.current) return;
    active.current = true;
    setPending(true);
    setError(null);
    try {
      await (action === "retry" ? session.initialize() : session[action]());
    } catch (failure) {
      if (mounted.current)
        setError(
          action === "signOut" && failure instanceof LocalCleanupError
            ? "Local sign out could not be confirmed. Retry account check."
            : errors[action],
        );
    } finally {
      active.current = false;
      if (mounted.current) setPending(false);
    }
  }
  return (
    <AuthContext.Provider
      value={{
        ...state,
        pending,
        error,
        signIn: () => run("signIn"),
        signOut: () => run("signOut"),
        signOutAll: () => run("signOutAll"),
        retry: () => run("retry"),
        getAccessToken: session.getAccessToken,
        apiFetch: session.apiFetch,
      }}
    >
      {children}
    </AuthContext.Provider>
  );
}
export function useAuth(): AuthView {
  const value = useContext(AuthContext);
  if (!value) throw new Error("Authentication is unavailable.");
  return value;
}
