"use client";

import { Card } from "@/components/ui/card";
import { AccountForm } from "@/features/accounts/account-form";
import { AccountMaintenance } from "@/features/accounts/account-maintenance";
import { CategoryManager } from "@/features/categories/category-manager";
import { ExportCard } from "@/features/exports/export-card";
import { ImportWorkspace } from "@/features/imports/import-workspace";
import { InsightDashboard } from "@/features/insights/insight-dashboard";
import { ProfileMaintenance } from "@/features/onboarding/profile-maintenance";
import { RuleManager } from "@/features/organization/rule-manager";
import { TransactionWorkspace } from "@/features/transactions/transaction-workspace";
import { RecurringWorkspace } from "@/features/recurring/recurring-workspace";
import { useWorkspace } from "./workspace-context";

function PageHeader({
  title,
  description,
}: {
  title: string;
  description: string;
}) {
  return (
    <header className="space-y-2">
      <h1 className="text-3xl font-bold tracking-tight sm:text-4xl">{title}</h1>
      <p className="text-muted-foreground">{description}</p>
    </header>
  );
}

export function DashboardPage() {
  const { profile, revision } = useWorkspace();
  return (
    <section className="space-y-5">
      <PageHeader
        title="Dashboard"
        description={`Your ledger at a glance, ${profile.displayName}. Values are shown in ${profile.homeCurrency}.`}
      />
      <InsightDashboard revision={revision} />
    </section>
  );
}

export function TransactionsPage() {
  const { profile, revision, incrementRevision } = useWorkspace();
  return (
    <section className="space-y-5">
      <PageHeader
        title="Transactions"
        description="Add, review, and understand the entries in your ledger."
      />
      <TransactionWorkspace
        ownerId={profile.id}
        homeCurrency={profile.homeCurrency ?? ""}
        revision={revision}
        onLedgerChanged={incrementRevision}
      />
    </section>
  );
}

export function ImportsPage() {
  const { profile, accounts, categories, incrementRevision } = useWorkspace();
  return (
    <section className="space-y-5">
      <PageHeader
        title="Imports"
        description="Upload a statement, review its mapping, and safely add new entries."
      />
      <ImportWorkspace
        ownerId={profile.id}
        accounts={accounts}
        categories={categories}
        onLedgerChanged={incrementRevision}
      />
    </section>
  );
}

export function AccountsPage() {
  const {
    profile,
    accounts,
    setAccounts,
    addAccount,
    updateAccount,
    incrementRevision,
  } = useWorkspace();
  return (
    <section className="space-y-5">
      <PageHeader
        title="Accounts"
        description="Opening balances are shown separately in each account’s currency."
      />
      <ul className="grid min-w-0 gap-4 sm:grid-cols-2">
        {accounts.map((account) => (
          <li key={account.id}>
            <Card>
              <h2 className="font-bold">{account.name}</h2>
              <p className="text-muted-foreground text-sm">
                {account.type === "bank" ? "Bank" : "Cash"}
              </p>
              <p className="financial-number mt-3 text-xl">
                {account.currency} {account.openingBalance}
              </p>
              <AccountMaintenance
                account={account}
                onChanged={(changed) => {
                  updateAccount(changed);
                  incrementRevision();
                }}
              />
            </Card>
          </li>
        ))}
      </ul>
      <details className="bg-card rounded-2xl border p-4">
        <summary className="min-h-11 min-w-11 cursor-pointer p-3 font-bold">
          Add another account
        </summary>
        <AccountForm
          initialCurrency={profile.homeCurrency ?? ""}
          onReloaded={(reloaded) => {
            setAccounts(reloaded);
            incrementRevision();
          }}
          onCreated={(account) => {
            addAccount(account);
            incrementRevision();
          }}
        />
      </details>
    </section>
  );
}

export function CategoriesPage() {
  const { categories, incrementRevision, refreshCategories } = useWorkspace();
  return (
    <section className="space-y-5">
      <PageHeader
        title="Categories"
        description="Start with the defaults, or make room for your own routines."
      />
      <CategoryManager
        initialCategories={categories}
        onChanged={() => {
          incrementRevision();
          void refreshCategories().catch(() => {
            // Existing values remain visible; the server validates later writes.
          });
        }}
      />
    </section>
  );
}

export function RulesPage() {
  const { categories, incrementRevision } = useWorkspace();
  return (
    <section className="space-y-5">
      <PageHeader
        title="Rules"
        description="Create explainable rules, preview their reach, then choose when to apply them."
      />
      <RuleManager categories={categories} onApplied={incrementRevision} />
    </section>
  );
}

export function RecurringPage() {
  return (
    <section className="space-y-5">
      <PageHeader
        title="Recurring"
        description="Review likely recurring expenses and decide which are ongoing obligations."
      />
      <RecurringWorkspace />
    </section>
  );
}

export function ExportsPage() {
  return (
    <section className="space-y-5">
      <PageHeader
        title="Exports"
        description="Download a portable copy of your transaction data."
      />
      <ExportCard />
    </section>
  );
}

export function ProfilePage() {
  const { profile, setProfile, incrementRevision } = useWorkspace();
  return (
    <section className="space-y-5">
      <PageHeader
        title="Profile"
        description="Maintain your display name, home currency, and personal preferences."
      />
      <ProfileMaintenance
        profile={profile}
        onChanged={(changed) => {
          setProfile(changed);
          incrementRevision();
        }}
      />
    </section>
  );
}
