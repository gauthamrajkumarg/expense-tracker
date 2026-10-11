"use client";
import { useEffect, useId, useRef, useState, type FormEvent } from "react";
import { Button } from "@/components/ui/button";
import { Field, FormSummary } from "@/components/ui/field";
import { Input } from "@/components/ui/input";
import { ledgerApi, LedgerError, type Profile } from "./adapter";
import { focusFeedback, requiredErrors } from "./form-feedback";
export function ProfileMaintenance({
  profile,
  onChanged,
}: {
  profile: Profile;
  onChanged: (profile: Profile) => void;
}) {
  const [baseline, setBaseline] = useState(profile);
  const [displayName, setDisplayName] = useState(profile.displayName ?? "");
  const [homeCurrency, setHomeCurrency] = useState(profile.homeCurrency ?? "");
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<LedgerError | null>(null);
  const [notice, setNotice] = useState("");
  const form = useRef<HTMLFormElement>(null);
  const busy = useRef(false);
  const id = useId();
  useEffect(() => {
    if (error && form.current) focusFeedback(form.current, error.fields);
  }, [error]);
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy.current) return;
    const fields = requiredErrors(event.currentTarget);
    if (Object.keys(fields).length) {
      setError(new LedgerError(400, fields));
      return;
    }
    busy.current = true;
    setPending(true);
    setError(null);
    setNotice("");
    try {
      const saved = await ledgerApi.updateProfile({
        displayName,
        homeCurrency,
        version: baseline.version,
      });
      setBaseline(saved);
      onChanged(saved);
      setNotice("Profile saved.");
    } catch (error) {
      setError(error as LedgerError);
    } finally {
      busy.current = false;
      setPending(false);
    }
  }
  async function reload() {
    if (busy.current) return;
    busy.current = true;
    setPending(true);
    try {
      const latest = await ledgerApi.profile();
      if (displayName === baseline.displayName)
        setDisplayName(latest.displayName ?? "");
      if (homeCurrency === baseline.homeCurrency)
        setHomeCurrency(latest.homeCurrency ?? "");
      setBaseline(latest);
      onChanged(latest);
      setError(null);
      setNotice(
        `Latest profile: ${latest.displayName}, ${latest.homeCurrency}. Your edited fields are preserved. Review before saving again.`,
      );
    } catch (error) {
      setError(error as LedgerError);
    } finally {
      busy.current = false;
      setPending(false);
    }
  }
  return (
    <details className="bg-card rounded-2xl border p-4">
      <summary className="min-h-11 min-w-11 cursor-pointer p-3 font-bold">
        Edit profile
      </summary>
      <form
        ref={form}
        noValidate
        onSubmit={(event) => void save(event)}
        aria-busy={pending}
        className="max-w-2xl space-y-4"
      >
        {error && (
          <FormSummary>
            {error.message}
            {error.status === 409 && (
              <Button
                type="button"
                disabled={pending}
                onClick={() => void reload()}
              >
                Reload latest profile
              </Button>
            )}
            {error.status === 401 && (
              <a className="block min-h-11 p-3" href="/auth/login">
                Sign in again
              </a>
            )}
          </FormSummary>
        )}
        <fieldset disabled={pending} className="grid gap-4 sm:grid-cols-2">
          <legend className="sr-only">Profile preferences</legend>
          <Field
            id={`${id}-name`}
            label="Display name"
            error={error?.fields.displayName?.join(" ")}
          >
            <Input
              name="displayName"
              required
              maxLength={100}
              value={displayName}
              onChange={(event) => setDisplayName(event.target.value)}
            />
          </Field>
          <Field
            id={`${id}-currency`}
            label="Home currency"
            error={error?.fields.homeCurrency?.join(" ")}
            hint="This preference does not convert account balances."
          >
            <Input
              name="homeCurrency"
              required
              value={homeCurrency}
              onChange={(event) => setHomeCurrency(event.target.value)}
            />
          </Field>
        </fieldset>
        <Button disabled={pending} type="submit">
          Save profile
        </Button>
        <p role="status">{notice}</p>
      </form>
    </details>
  );
}
