"use client";
import { useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { AccountMenu } from "@/components/auth/account-menu";
import { ProductShell } from "@/components/shell/product-shell";
import { OnboardingFlow } from "./onboarding-flow";
export function LedgerEntry() {
  const router = useRouter();
  const [authenticated, setAuthenticated] = useState(false);
  const [ready, setReady] = useState(false);
  useEffect(() => {
    if (authenticated && ready) router.replace("/dashboard");
  }, [authenticated, ready, router]);
  return (
    <ProductShell
      accountControls={
        <AccountMenu onAuthenticationChange={setAuthenticated} />
      }
      navigationEnabled={authenticated && ready}
    >
      {authenticated ? (
        <OnboardingFlow onReadyChange={setReady} />
      ) : (
        <section className="max-w-2xl py-8">
          <p className="text-primary font-semibold">
            A little clarity for your everyday money
          </p>
          <h1 className="mt-4 text-4xl font-bold tracking-tight sm:text-6xl">
            Expense Tracker
          </h1>
          <p className="text-muted-foreground mt-5 text-lg">
            Cross-border personal finance for independent lives—clear accounts
            and currencies, one entry at a time.
          </p>
          <p className="mt-6">Sign in to give your money a place to land.</p>
        </section>
      )}
    </ProductShell>
  );
}
