"use client";

import { useEffect, useRef, useState, type FormEvent } from "react";
import { Button } from "@/components/ui/button";

export type AccountState =
  "checking" | "signed-in" | "signed-out" | "unavailable";
type LogoutAction = "/auth/logout" | "/auth/logout-all";
const RETRY = "We could not complete sign out. Try again.";

async function checkAccount(signal: AbortSignal): Promise<boolean> {
  const response = await fetch("/auth/session", {
    credentials: "same-origin",
    cache: "no-store",
    redirect: "error",
    signal,
  });
  if (!response.ok) {
    void response.body?.cancel().catch(() => undefined);
    throw new Error("Account unavailable");
  }
  const value: unknown = await response.json();
  if (
    !value ||
    typeof value !== "object" ||
    Object.keys(value).length !== 1 ||
    !("authenticated" in value) ||
    typeof value.authenticated !== "boolean"
  )
    throw new Error("Account unavailable");
  return value.authenticated;
}

export function AccountMenu({
  onAuthenticationChange,
  onStateChange,
  onSignedOut,
}: {
  onAuthenticationChange?: (authenticated: boolean) => void;
  onStateChange?: (state: AccountState) => void;
  onSignedOut?: () => void;
} = {}) {
  const [account, setAccount] = useState<AccountState>("checking");
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState("");
  const active = useRef<AbortController | null>(null);
  const mounted = useRef(false);
  const alert = useRef<HTMLParagraphElement>(null);
  const login = useRef<HTMLAnchorElement>(null);
  const summary = useRef<HTMLElement>(null);
  const shouldFocus = useRef(false);

  useEffect(() => {
    onStateChange?.(account);
    if (account !== "checking")
      onAuthenticationChange?.(account === "signed-in");
  }, [account, onAuthenticationChange, onStateChange]);

  useEffect(() => {
    let live = true;
    mounted.current = true;
    const controller = new AbortController();
    active.current = controller;
    const timer = setTimeout(() => controller.abort(), 20_000);
    checkAccount(controller.signal)
      .then((authenticated) => {
        if (live) setAccount(authenticated ? "signed-in" : "signed-out");
      })
      .catch(() => {
        if (live) {
          setAccount("unavailable");
          setError("Account unavailable. Try again.");
        }
      })
      .finally(() => {
        clearTimeout(timer);
        if (active.current === controller) active.current = null;
      });
    return () => {
      live = false;
      mounted.current = false;
      active.current?.abort();
      clearTimeout(timer);
    };
  }, []);

  useEffect(() => {
    if (!shouldFocus.current) return;
    shouldFocus.current = false;
    if (error) alert.current?.focus();
    else if (account === "signed-out") login.current?.focus();
    else summary.current?.focus();
  }, [account, error, pending]);

  async function retryAccount() {
    if (active.current) return;
    const controller = new AbortController();
    active.current = controller;
    const timer = setTimeout(() => controller.abort(), 20_000);
    setPending(true);
    setError(null);
    try {
      const authenticated = await checkAccount(controller.signal);
      if (mounted.current)
        setAccount(authenticated ? "signed-in" : "signed-out");
    } catch {
      if (mounted.current) {
        setAccount("unavailable");
        setError("Account unavailable. Try again.");
      }
    } finally {
      clearTimeout(timer);
      active.current = null;
      if (mounted.current) {
        shouldFocus.current = true;
        setPending(false);
      }
    }
  }

  async function signOut(
    event: FormEvent<HTMLFormElement>,
    action: LogoutAction,
  ) {
    event.preventDefault();
    if (active.current) return;
    const controller = new AbortController();
    active.current = controller;
    const timer = setTimeout(() => controller.abort(), 20_000);
    setPending(true);
    setError(null);
    setNotice("");
    try {
      let failureStatus = 0;
      try {
        // Native POST forms remain the fallback. Manual redirects avoid fetching
        // any provider or private API URL; browsers expose a successful 303 as
        // opaqueredirect. The server alone owns credentials and revocation.
        const response = await fetch(action, {
          method: "POST",
          credentials: "same-origin",
          cache: "no-store",
          redirect: "manual",
          signal: controller.signal,
        });
        void response.body?.cancel().catch(() => undefined);
        if (response.status === 303 || response.type === "opaqueredirect") {
          if (mounted.current) {
            onSignedOut?.();
            setAccount("signed-out");
            setNotice("Signed out.");
          }
          return;
        }
        failureStatus = response.status;
      } catch {
        // A failed transport can still have completed local logout. Reconcile
        // using only the boolean endpoint; never automatically retry POST.
      } finally {
        clearTimeout(timer);
      }
      if (!mounted.current) return;
      // Use a fresh bounded check even if the mutation timed out.
      const check = new AbortController();
      active.current = check;
      const checkTimer = setTimeout(() => check.abort(), 20_000);
      try {
        const authenticated = await checkAccount(check.signal);
        if (mounted.current) {
          setAccount(authenticated ? "signed-in" : "signed-out");
          if (!authenticated) onSignedOut?.();
          setError(
            authenticated
              ? RETRY
              : failureStatus === 401
                ? "Your session ended. Sign in to continue."
                : "Signed out here. We could not confirm sign out of other sessions.",
          );
        }
      } finally {
        clearTimeout(checkTimer);
      }
    } catch {
      if (mounted.current) {
        setAccount("unavailable");
        setError("Sign out could not be confirmed. Retry account status.");
      }
    } finally {
      clearTimeout(timer);
      active.current = null;
      if (mounted.current) {
        shouldFocus.current = true;
        setPending(false);
      }
    }
  }

  const feedback = (
    <>
      <p
        role="status"
        className="text-muted-foreground text-sm"
        aria-live="polite"
      >
        {pending && account !== "unavailable"
          ? "Signing out…"
          : account === "checking" || pending
            ? "Checking account…"
            : notice}
      </p>
      {error && (
        <p
          ref={alert}
          role="alert"
          tabIndex={-1}
          className="focus-visible:ring-ring max-w-64 rounded text-sm focus-visible:ring-2"
        >
          {error}
        </p>
      )}
    </>
  );
  const signIn = (
    <Button asChild>
      <a ref={login} href="/auth/login">
        Sign in
      </a>
    </Button>
  );
  return (
    <nav
      aria-label="Account"
      aria-busy={pending || account === "checking"}
      className="relative"
    >
      {account === "signed-in" ? (
        <details className="group">
          <summary
            ref={summary}
            className="focus-visible:ring-ring hover:bg-muted min-h-11 min-w-11 cursor-pointer rounded-xl px-3 py-3 text-sm font-semibold focus-visible:ring-2"
          >
            Account
          </summary>
          <div className="border-border bg-card absolute right-0 z-40 mt-2 w-64 max-w-[calc(100vw-2rem)] space-y-3 rounded-xl border p-4 shadow-lg">
            <p className="text-sm font-medium">Signed in</p>
            <form
              method="post"
              action="/auth/logout"
              onSubmit={(event) => void signOut(event, "/auth/logout")}
            >
              <Button
                type="submit"
                variant="ghost"
                disabled={pending}
                className="w-full justify-start"
              >
                Sign out this device
              </Button>
            </form>
            <form
              method="post"
              action="/auth/logout-all"
              onSubmit={(event) => void signOut(event, "/auth/logout-all")}
            >
              <Button
                type="submit"
                variant="ghost"
                disabled={pending}
                className="w-full justify-start"
              >
                Sign out all devices
              </Button>
            </form>
            {feedback}
          </div>
        </details>
      ) : (
        <div className="flex max-w-64 flex-col items-start gap-2">
          {account === "signed-out" && signIn}
          {feedback}
          {account === "unavailable" && (
            <Button
              type="button"
              variant="ghost"
              disabled={pending}
              onClick={() => void retryAccount()}
            >
              Retry account status
            </Button>
          )}
        </div>
      )}
    </nav>
  );
}
