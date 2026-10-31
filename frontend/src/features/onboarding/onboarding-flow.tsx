"use client";
import { useEffect, useId, useRef, useState, type FormEvent } from "react";
import { Button } from "@/components/ui/button";
import { Field, FormSummary } from "@/components/ui/field";
import { Input } from "@/components/ui/input";
import { Card } from "@/components/ui/card";
import { AccountFields, AccountForm } from "@/features/accounts/account-form";
import { CategoryManager } from "@/features/categories/category-manager";
import { TransactionWorkspace } from "@/features/transactions/transaction-workspace";
import { ImportWorkspace } from "@/features/imports/import-workspace";
import { RuleManager } from "@/features/organization/rule-manager";
import { InsightDashboard } from "@/features/insights/insight-dashboard";
import { ExportCard } from "@/features/exports/export-card";
import { ProfileMaintenance } from "./profile-maintenance";
import { AccountMaintenance } from "@/features/accounts/account-maintenance";
import {
  LedgerError,
  ledgerApi,
  type Account,
  type Category,
  type NewAccount,
  type Profile,
} from "./adapter";
import { focusFeedback, requiredErrors } from "./form-feedback";

type Bootstrap = {
  profile: Profile;
  accounts: Account[];
  categories: Category[];
};
export function OnboardingFlow({
  onReadyChange,
}: { onReadyChange?: (ready: boolean) => void } = {}) {
  const [data, setData] = useState<Bootstrap | null>(null);
  const [error, setError] = useState<LedgerError | null>(null);
  const [pending, setPending] = useState(false);
  const [failedStep, setFailedStep] = useState<"profile" | "account">(
    "profile",
  );
  const [notice, setNotice] = useState("");
  const feedback = useRef<HTMLParagraphElement>(null);
  const [attempt, setAttempt] = useState(0);
  const [revision, setRevision] = useState(0);
  const [displayName, setDisplayName] = useState("");
  const [homeCurrency, setHomeCurrency] = useState("");
  const [account, setAccount] = useState<NewAccount>({
    name: "",
    type: "bank",
    currency: "",
    openingBalance: "0",
  });
  const form = useRef<HTMLFormElement>(null);
  const workspaceHeading = useRef<HTMLHeadingElement>(null);
  const completed = useRef(false);
  const mounted = useRef(false);
  const id = useId();
  const ready = Boolean(
    data?.profile.displayName &&
    data.profile.homeCurrency &&
    data.accounts.length,
  );
  useEffect(() => {
    onReadyChange?.(ready);
  }, [ready, onReadyChange]);
  useEffect(() => {
    let live = true;
    mounted.current = true;
    Promise.all([
      ledgerApi.profile(),
      ledgerApi.accounts(true),
      ledgerApi.categories(),
    ])
      .then(([profile, accounts, categories]) => {
        if (!live) return;
        setData({ profile, accounts, categories });
        setDisplayName(profile.displayName ?? "");
        setHomeCurrency(profile.homeCurrency ?? "");
      })
      .catch((error) => {
        if (live) setError(error as LedgerError);
      });
    return () => {
      live = false;
      mounted.current = false;
    };
  }, [attempt]);
  useEffect(() => {
    if (error && form.current) focusFeedback(form.current, error.fields);
  }, [error]);
  useEffect(() => {
    if (notice) feedback.current?.focus();
  }, [notice]);
  useEffect(() => {
    if (ready && completed.current) {
      workspaceHeading.current?.focus();
      completed.current = false;
    }
  }, [ready]);
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending || !data) return;
    const fields = requiredErrors(event.currentTarget);
    if (Object.keys(fields).length) {
      setError(new LedgerError(400, fields));
      return;
    }
    setPending(true);
    setError(null);
    setNotice("");
    let step: "profile" | "account" = "profile";
    try {
      let profile = data.profile;
      if (
        profile.displayName !== displayName ||
        profile.homeCurrency !== homeCurrency
      ) {
        profile = await ledgerApi.updateProfile({
          displayName,
          homeCurrency,
          version: profile.version,
        });
        if (!mounted.current) return;
        setData((current) => (current ? { ...current, profile } : current));
      }
      const accounts = [...data.accounts];
      if (!accounts.some((item) => item.status === "active")) {
        step = "account";
        accounts.push(await ledgerApi.createAccount(account));
      }
      if (!mounted.current) return;
      completed.current = true;
      setData({ ...data, profile, accounts });
    } catch (error) {
      if (mounted.current) {
        setFailedStep(step);
        setError(error as LedgerError);
      }
    } finally {
      if (mounted.current) setPending(false);
    }
  }
  async function reloadProfile() {
    if (pending) return;
    setPending(true);
    setNotice("");
    try {
      const [profile, accounts] = await Promise.all([
        ledgerApi.profile(),
        ledgerApi.accounts(true),
      ]);
      if (mounted.current) {
        completed.current = true;
        setData((current) =>
          current ? { ...current, profile, accounts } : current,
        );
        setError(null);
        setNotice(
          "Latest information loaded. Review your values before saving again.",
        );
      }
    } catch (error) {
      if (mounted.current) setError(error as LedgerError);
    } finally {
      if (mounted.current) setPending(false);
    }
  }
  if (!data)
    return (
      <section
        id="workspace"
        aria-labelledby={`${id}-loading`}
        className="max-w-2xl space-y-4"
      >
        <h1 id={`${id}-loading`} className="text-3xl font-bold">
          Your ledger
        </h1>
        {error ? (
          <>
            <FormSummary>{error.message}</FormSummary>
            {error.status === 401 ? (
              <Button asChild>
                <a href="/auth/login">Sign in again</a>
              </Button>
            ) : (
              <Button
                onClick={() => {
                  setError(null);
                  setAttempt((value) => value + 1);
                }}
              >
                Retry ledger
              </Button>
            )}
          </>
        ) : (
          <p role="status">Getting your ledger ready…</p>
        )}
      </section>
    );
  if (ready)
    return (
      <div className="space-y-10">
        <section id="workspace" className="space-y-4">
          <h1
            ref={workspaceHeading}
            tabIndex={-1}
            className="text-3xl font-bold tracking-tight sm:text-4xl"
          >
            Your ledger, {data.profile.displayName}
          </h1>
          <p className="text-muted-foreground">
            A little clarity, one account at a time. Your home currency is{" "}
            {data.profile.homeCurrency}.
          </p>
          <section aria-labelledby={`${id}-monthly`} className="space-y-5">
            <h2 id={`${id}-monthly`} className="text-2xl font-bold">
              Monthly view
            </h2>
            <InsightDashboard revision={revision} />
          </section>
          <ProfileMaintenance
            profile={data.profile}
            onChanged={(profile) => {
              setData((current) =>
                current ? { ...current, profile } : current,
              );
              setRevision((value) => value + 1);
            }}
          />
          <div id="transactions">
            <TransactionWorkspace
              key={data.profile.id}
              ownerId={data.profile.id}
              homeCurrency={data.profile.homeCurrency ?? ""}
              revision={revision}
              onLedgerChanged={() => setRevision((value) => value + 1)}
            />
          </div>
          <ImportWorkspace
            ownerId={data.profile.id}
            accounts={data.accounts}
            categories={data.categories}
            onLedgerChanged={() => setRevision((value) => value + 1)}
          />
        </section>
        <section
          id="accounts"
          aria-labelledby={`${id}-accounts`}
          className="space-y-5"
        >
          <h2 id={`${id}-accounts`} className="text-2xl font-bold">
            Accounts
          </h2>
          <p className="text-muted-foreground text-sm">
            Opening balances, shown separately in each account’s currency.
          </p>
          <ul className="grid min-w-0 gap-4 sm:grid-cols-2">
            {data.accounts.map((item) => (
              <li key={item.id}>
                <Card>
                  <h3 className="font-bold">{item.name}</h3>
                  <p className="text-muted-foreground text-sm">
                    {item.type === "bank" ? "Bank" : "Cash"}
                  </p>
                  <p className="financial-number mt-3 text-xl">
                    {item.currency} {item.openingBalance}
                  </p>
                  <AccountMaintenance
                    account={item}
                    onChanged={(account) => {
                      setData((current) =>
                        current
                          ? {
                              ...current,
                              accounts: current.accounts.map((item) =>
                                item.id === account.id ? account : item,
                              ),
                            }
                          : current,
                      );
                      setRevision((value) => value + 1);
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
              initialCurrency={data.profile.homeCurrency ?? ""}
              onReloaded={(accounts) => {
                setData((current) =>
                  current ? { ...current, accounts } : current,
                );
                setRevision((value) => value + 1);
              }}
              onCreated={(account) => {
                setRevision((value) => value + 1);
                setData((current) =>
                  current
                    ? { ...current, accounts: [...current.accounts, account] }
                    : current,
                );
              }}
            />
          </details>
        </section>
        <section
          id="categories"
          aria-labelledby={`${id}-categories`}
          className="space-y-5"
        >
          <h2 id={`${id}-categories`} className="text-2xl font-bold">
            Categories
          </h2>
          <p className="text-muted-foreground">
            Start with the defaults, or make room for your own routines.
          </p>
          <CategoryManager
            initialCategories={data.categories}
            onChanged={() => {
              setRevision((value) => value + 1);
              void ledgerApi
                .categories()
                .then((categories) => {
                  if (mounted.current)
                    setData((current) =>
                      current ? { ...current, categories } : current,
                    );
                })
                .catch(() => {
                  // Existing values remain visible; the server validates imports.
                });
            }}
          />
        </section>
        <section
          id="organization"
          aria-labelledby={`${id}-organization`}
          className="space-y-5"
        >
          <h2 id={`${id}-organization`} className="text-2xl font-bold">
            Organization
          </h2>
          <p className="text-muted-foreground">
            Create explainable rules, preview their reach, then choose when to
            apply them.
          </p>
          <RuleManager
            categories={data.categories}
            onApplied={() => setRevision((value) => value + 1)}
          />
        </section>
        <ExportCard />
      </div>
    );
  const needsAccount = !data.accounts.some((item) => item.status === "active");
  return (
    <section id="workspace" className="mx-auto max-w-2xl space-y-6">
      <div>
        <p className="text-primary font-semibold">A fresh start</p>
        <h1 className="mt-2 text-3xl font-bold tracking-tight sm:text-4xl">
          Make yourself at home
        </h1>
        <p className="text-muted-foreground mt-3">
          A name, a home currency, and an account. Let’s give your everyday
          money a place to land.
        </p>
      </div>
      <form
        ref={form}
        noValidate
        onSubmit={(event) => void submit(event)}
        aria-busy={pending}
        className="bg-card space-y-6 rounded-3xl border p-4 sm:p-6"
      >
        {error && (
          <FormSummary>
            {error.message}
            {error.status === 409 && (
              <Button
                type="button"
                variant="ghost"
                disabled={pending}
                onClick={() => void reloadProfile()}
              >
                {failedStep === "profile"
                  ? "Reload latest profile"
                  : "Reload accounts"}
              </Button>
            )}
            {error.status === 401 && (
              <a href="/auth/login" className="block min-h-11 p-3">
                Sign in again
              </a>
            )}
          </FormSummary>
        )}
        <fieldset disabled={pending} className="min-w-0 space-y-6">
          <div className="grid min-w-0 gap-5 sm:grid-cols-2">
            <Field
              id={`${id}-display-name`}
              label="Display name"
              error={error?.fields.displayName?.join(" ")}
            >
              <Input
                name="displayName"
                autoComplete="nickname"
                required
                value={displayName}
                onChange={(event) => setDisplayName(event.target.value)}
              />
            </Field>
            <Field
              id={`${id}-home-currency`}
              label="Home currency"
              hint="Enter an ISO currency code, such as THB, USD, or EUR. This preference does not convert your balances."
              error={error?.fields.homeCurrency?.join(" ")}
            >
              <Input
                name="homeCurrency"
                autoCapitalize="characters"
                autoComplete="off"
                required
                value={homeCurrency}
                onChange={(event) => setHomeCurrency(event.target.value)}
              />
            </Field>
          </div>
          {needsAccount && (
            <div id="accounts">
              <AccountFields
                value={account}
                onChange={setAccount}
                errors={error?.fields}
              />
            </div>
          )}
        </fieldset>
        <Button type="submit" disabled={pending} className="w-full">
          {pending ? "Setting up your ledger…" : "Start my ledger"}
        </Button>
        <p role="status" ref={feedback} tabIndex={-1}>
          {notice}
        </p>
      </form>
      <p className="text-muted-foreground text-sm">
        Bank and a zero opening balance are starting suggestions. Choose the
        values that fit your account before saving.
      </p>
    </section>
  );
}
