"use client";

import { useEffect, useRef, useState, type ReactNode } from "react";
import { usePathname, useRouter } from "next/navigation";
import { AccountMenu, type AccountState } from "@/components/auth/account-menu";
import { Breadcrumbs } from "@/components/shell/breadcrumbs";
import { ProductShell } from "@/components/shell/product-shell";
import { findWorkspaceRoute } from "@/components/shell/workspace-routes";
import { Button } from "@/components/ui/button";
import { FormSummary } from "@/components/ui/field";
import { OnboardingFlow } from "@/features/onboarding/onboarding-flow";
import { WorkspaceProvider, useWorkspaceBoundary } from "./workspace-context";

function returnTo(pathname: string) {
  return findWorkspaceRoute(pathname)?.path ?? "/dashboard";
}

function WorkspaceBoundary({ children }: { children: ReactNode }) {
  const pathname = usePathname();
  const router = useRouter();
  const { data, error, loading, refresh } = useWorkspaceBoundary();
  const ready = Boolean(
    data?.profile.displayName &&
    data.profile.homeCurrency &&
    data.accounts.length,
  );

  if (loading) return <p role="status">Getting your workspace ready…</p>;

  if (error)
    return (
      <section className="max-w-2xl space-y-4">
        <FormSummary>{error.message}</FormSummary>
        {error.status === 401 ? (
          <Button asChild>
            <a
              href={`/auth/login?returnTo=${encodeURIComponent(returnTo(pathname))}`}
            >
              Sign in again
            </a>
          </Button>
        ) : (
          <Button onClick={() => void refresh()}>Retry workspace</Button>
        )}
      </section>
    );

  if (!ready)
    return (
      <OnboardingFlow
        onReadyChange={(completed) => {
          if (!completed) return;
          void refresh().then(() => router.replace("/dashboard"));
        }}
      />
    );

  return <>{children}</>;
}

export function WorkspaceLayout({ children }: { children: ReactNode }) {
  const pathname = usePathname();
  const router = useRouter();
  const [account, setAccount] = useState<AccountState>("checking");
  const explicitSignOut = useRef(false);

  useEffect(() => {
    if (account !== "signed-out") return;
    if (explicitSignOut.current) {
      router.replace("/");
      return;
    }
    router.replace(
      `/auth/login?returnTo=${encodeURIComponent(returnTo(pathname))}`,
    );
  }, [account, pathname, router]);

  const signedIn = account === "signed-in";
  return (
    <ProductShell
      accountControls={
        <AccountMenu
          onStateChange={setAccount}
          onSignedOut={() => {
            explicitSignOut.current = true;
          }}
        />
      }
      navigationEnabled={signedIn}
    >
      {signedIn && <Breadcrumbs pathname={pathname} />}
      <div className={signedIn ? "mt-4" : ""}>
        {account === "checking" && <p role="status">Checking account…</p>}
        {account === "unavailable" && (
          <p>Account status is unavailable. Retry from the account controls.</p>
        )}
        {account === "signed-out" && (
          <p role="status">Taking you to sign in…</p>
        )}
        {signedIn && (
          <WorkspaceProvider>
            <WorkspaceBoundary>{children}</WorkspaceBoundary>
          </WorkspaceProvider>
        )}
      </div>
    </ProductShell>
  );
}
