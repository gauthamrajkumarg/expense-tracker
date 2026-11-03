"use client";

import type { ReactNode } from "react";
import Link from "next/link";
import { WalletCards } from "lucide-react";
import { usePathname } from "next/navigation";
import { ThemeToggle } from "@/components/theme/theme-toggle";
import { workspaceRoutes } from "./workspace-routes";

function Navigation({ mobile }: { mobile: boolean }) {
  const pathname = usePathname();
  return (
    <nav
      aria-label={mobile ? "Mobile primary" : "Desktop primary"}
      className={mobile ? "product-bottom-nav" : "product-sidebar-nav"}
    >
      {workspaceRoutes.map(({ path, label, Icon }) => (
        <Link
          key={path}
          href={path}
          aria-current={pathname === path ? "page" : undefined}
          className="min-h-11 min-w-11 rounded-xl p-3 text-sm font-semibold"
        >
          <Icon aria-hidden="true" className="size-5 shrink-0" />
          <span>{label}</span>
        </Link>
      ))}
    </nav>
  );
}
export function ProductShell({
  children,
  accountControls,
  navigationEnabled = true,
}: {
  children: ReactNode;
  accountControls: ReactNode;
  navigationEnabled?: boolean;
}) {
  return (
    <div className="product-shell" data-navigation={navigationEnabled}>
      <a
        href="#main-content"
        className="bg-primary text-primary-foreground sr-only z-50 min-h-11 min-w-11 rounded-xl p-3 focus:not-sr-only focus:fixed focus:top-4 focus:left-4"
      >
        Skip to content
      </a>
      <header className="product-header">
        <Link
          href="/"
          className="flex min-h-11 min-w-11 items-center gap-2 font-bold"
        >
          <WalletCards
            aria-hidden="true"
            className="text-primary size-6 shrink-0"
          />
          <span>Expense Tracker</span>
        </Link>
        <div className="flex min-w-0 flex-wrap items-center gap-1">
          {accountControls}
          <ThemeToggle />
        </div>
      </header>
      {navigationEnabled && (
        <aside className="product-sidebar">
          <Navigation mobile={false} />
          <p className="text-muted-foreground mt-8 text-sm">
            A little clarity for your everyday money.
          </p>
        </aside>
      )}
      <main id="main-content" tabIndex={-1} className="product-main">
        {children}
      </main>
      {navigationEnabled && <Navigation mobile />}
    </div>
  );
}
