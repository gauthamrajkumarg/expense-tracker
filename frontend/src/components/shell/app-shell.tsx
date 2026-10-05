import { Globe2, ShieldCheck, WalletCards } from "lucide-react";
import { ThemeToggle } from "@/components/theme/theme-toggle";
import { Badge } from "@/components/ui/badge";
import { Card } from "@/components/ui/card";
import { FinancialAmount } from "@/components/ui/financial-amount";
import { Skeleton } from "@/components/ui/skeleton";
import { demoOverview } from "@/features/overview/demo-overview";
import { MobileNavigation } from "./mobile-navigation";
import type { ReactNode } from "react";
export function AppShell({ accountControls }: { accountControls: ReactNode }) {
  return (
    <div className="bg-background text-foreground min-h-screen">
      <a
        href="#main-content"
        className="bg-primary text-primary-foreground sr-only z-50 rounded px-4 py-2 focus:not-sr-only focus:fixed focus:top-4 focus:left-4"
      >
        Skip to content
      </a>
      <header className="border-border bg-card/90 border-b">
        <div className="mx-auto flex max-w-6xl flex-wrap items-center justify-between gap-3 px-4 py-4">
          <a href="#" className="flex items-center gap-2 font-bold">
            <WalletCards className="text-primary" aria-hidden="true" />
            Expense Tracker
          </a>
          <nav
            aria-label="Primary"
            className="hidden gap-6 text-sm font-medium md:flex"
          >
            <a href="#overview">Overview</a>
            <a href="#states">Experience states</a>
          </nav>
          <div className="flex items-center gap-1">
            {accountControls}
            <ThemeToggle />
            <div className="md:hidden">
              <MobileNavigation />
            </div>
          </div>
        </div>
      </header>
      <main id="main-content" className="mx-auto max-w-6xl px-4 py-12">
        <section className="grid gap-8 lg:grid-cols-[1.4fr_1fr] lg:items-end">
          <div>
            <Badge>Demo data</Badge>
            <h1 className="mt-4 max-w-3xl text-4xl font-bold tracking-tight sm:text-6xl">
              Expense Tracker
            </h1>
            <p className="text-muted-foreground mt-4 max-w-2xl text-lg">
              Cross-border personal finance for independent lives—clear cash
              flow, currencies, and runway without the accounting clutter.
            </p>
          </div>
          <Card className="bg-primary text-primary-foreground">
            <Globe2 aria-hidden="true" />
            <p className="mt-5 text-sm opacity-80">Available balance</p>
            <FinancialAmount
              direction="neutral"
              currency={demoOverview.balance.currency}
              amount={demoOverview.balance.amount}
              className="mt-1 block text-3xl text-inherit"
            />
            <p className="mt-4 text-sm">Across USD and EUR activity</p>
          </Card>
        </section>
        <section
          id="overview"
          aria-labelledby="overview-title"
          className="mt-12"
        >
          <div className="flex items-center justify-between">
            <h2 id="overview-title" className="text-2xl font-bold">
              This month
            </h2>
            <span className="text-muted-foreground text-sm">
              {demoOverview.runwayMonths} months runway
            </span>
          </div>
          <div className="mt-4 grid min-w-0 gap-4 sm:grid-cols-2 lg:grid-cols-3">
            <Card>
              <p className="text-muted-foreground text-sm">Income</p>
              <FinancialAmount direction="income" {...demoOverview.income} />
            </Card>
            <Card>
              <p className="text-muted-foreground text-sm">Expenses</p>
              <FinancialAmount direction="expense" {...demoOverview.expenses} />
            </Card>
            <Card>
              <p className="text-muted-foreground text-sm">
                International expense
              </p>
              <FinancialAmount
                direction="expense"
                {...demoOverview.internationalExpense}
              />
            </Card>
          </div>
        </section>
        <section id="states" aria-labelledby="states-title" className="mt-12">
          <h2 id="states-title" className="text-2xl font-bold">
            Designed for every state
          </h2>
          <div className="mt-4 grid gap-4 md:grid-cols-3">
            <Card>
              <h3 className="font-bold">Loading</h3>
              <Skeleton className="mt-4 h-4 w-2/3" />
              <Skeleton className="mt-2 h-8 w-full" />
            </Card>
            <Card>
              <h3 className="font-bold">Nothing imported yet</h3>
              <p className="text-muted-foreground mt-2 text-sm">
                Your first statement will appear here with its original
                currency.
              </p>
            </Card>
            <Card>
              <h3 className="font-bold">Connection interrupted</h3>
              <p className="text-muted-foreground mt-2 text-sm">
                Your data is safe. We will make retrying explicit.
              </p>
            </Card>
          </div>
        </section>
        <footer className="border-border text-muted-foreground mt-12 flex items-center gap-2 border-t pt-6 text-sm">
          <ShieldCheck aria-hidden="true" />
          Privacy-first by design
        </footer>
      </main>
    </div>
  );
}
