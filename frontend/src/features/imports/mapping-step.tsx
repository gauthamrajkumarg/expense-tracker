import { useState } from "react";
import { Button } from "@/components/ui/button";
import type { Category } from "@/features/onboarding/adapter";
import { ImportInput, ImportSelect } from "./import-field";
import type { Draft, Mapping, PreviewRequest, Profile } from "./types";
const empty: Mapping = {
  dateColumn: "",
  dateFormat: "",
  numberConvention: "",
  amountMode: "",
  amountColumn: null,
  debitColumn: null,
  creditColumn: null,
  currencyColumn: null,
  merchantColumn: null,
  categoryColumn: null,
  externalIdColumn: null,
  noteColumn: null,
};
export function MappingStep({
  draft,
  categories,
  profiles,
  busy,
  onPreview,
  onSaveProfile,
  onDeleteProfile,
}: {
  draft: Draft;
  categories: Category[];
  profiles: Profile[];
  busy: boolean;
  onPreview: (request: PreviewRequest) => void;
  onSaveProfile: (label: string, mapping: Mapping, existing?: Profile) => void;
  onDeleteProfile: (profile: Profile) => void;
}) {
  const [mapping, setMapping] = useState<Mapping>(empty);
  const [profileId, setProfileId] = useState("");
  const [mappingChanged, setMappingChanged] = useState(false);
  const [label, setLabel] = useState("");
  const [income, setIncome] = useState("");
  const [expense, setExpense] = useState("");
  const [acknowledge, setAcknowledge] = useState(false);
  const selected = profiles.find((p) => p.id === profileId);
  const valid =
    mapping.dateColumn != null &&
    mapping.dateColumn !== "" &&
    mapping.dateFormat &&
    mapping.numberConvention &&
    mapping.amountMode &&
    (mapping.amountMode === "debitCredit"
      ? mapping.debitColumn != null && mapping.creditColumn != null
      : mapping.amountColumn != null);
  function change(key: keyof Mapping, value: string | null) {
    setMapping((current) => ({
      ...current,
      [key]: value,
      ...(key === "amountMode"
        ? value === "debitCredit"
          ? { amountColumn: null }
          : { debitColumn: null, creditColumn: null }
        : {}),
    }));
    setMappingChanged(true);
  }
  function column(key: keyof Mapping, label: string) {
    return (
      <ImportSelect
        key={key}
        label={label}
        value={mapping[key] ?? ""}
        onChange={(e) =>
          change(key, e.target.value === "" ? null : e.target.value)
        }
      >
        <option value="">
          Choose a column{key !== "dateColumn" ? " (or leave unused)" : ""}
        </option>
        {draft.columns.map((c) => (
          <option key={String(c.index)} value={c.index}>
            {c.label}
          </option>
        ))}
      </ImportSelect>
    );
  }
  return (
    <fieldset disabled={busy} className="min-w-0 space-y-5">
      <p>
        Choose formats explicitly. The server interprets dates, exact decimals
        and duplicate identities. Drafts expire after 24 hours; expires{" "}
        {draft.expiresAt}.
      </p>
      <ImportSelect
        label="Saved mapping profile"
        value={profileId}
        onChange={(e) => {
          const profile = profiles.find((p) => p.id === e.target.value);
          setProfileId(profile?.id ?? "");
          setMapping(profile?.mapping ?? empty);
          setMappingChanged(false);
          setLabel(profile?.label ?? "");
          setIncome("");
          setExpense("");
          setAcknowledge(false);
        }}
      >
        <option value="">Map this file</option>
        {profiles.map((p) => (
          <option key={p.id} value={p.id}>
            {p.label}
          </option>
        ))}
      </ImportSelect>
      <div className="grid min-w-0 gap-5 sm:grid-cols-2">
        {column("dateColumn", "Date column")}
        <ImportSelect
          label="Date format"
          value={mapping.dateFormat}
          onChange={(e) => change("dateFormat", e.target.value)}
        >
          <option value="">Choose a date format</option>
          {["yyyy-MM-dd", "dd/MM/yyyy", "MM/dd/yyyy"].map((v) => (
            <option key={v}>{v}</option>
          ))}
        </ImportSelect>
        <ImportSelect
          label="Number convention"
          value={mapping.numberConvention}
          onChange={(e) => change("numberConvention", e.target.value)}
        >
          <option value="">Choose a number convention</option>
          <option value="invariantDecimal">Invariant decimal (1234.56)</option>
          <option value="enUsGrouping">US grouping (1,234.56)</option>
          <option value="enGbGrouping">UK grouping (1,234.56)</option>
          <option value="deDeGrouping">German grouping (1.234,56)</option>
        </ImportSelect>
        <ImportSelect
          label="Amount mode"
          value={mapping.amountMode}
          onChange={(e) => change("amountMode", e.target.value)}
        >
          <option value="">Choose an amount mode</option>
          <option value="signedPositiveIncome">
            Signed column: positive means income
          </option>
          <option value="signedPositiveExpense">
            Signed column: positive means expense
          </option>
          <option value="debitCredit">Separate debit and credit columns</option>
        </ImportSelect>
        {mapping.amountMode === "debitCredit" ? (
          <>
            {column("debitColumn", "Debit column")}
            {column("creditColumn", "Credit column")}
          </>
        ) : (
          column("amountColumn", "Amount column")
        )}
        {column("currencyColumn", "Currency column")}
        {column("merchantColumn", "Merchant column")}
        {column("categoryColumn", "Category column")}
        {column("externalIdColumn", "External identifier column")}
        {column("noteColumn", "Note column")}
        <ImportSelect
          label="Default income category"
          value={income}
          onChange={(e) => setIncome(e.target.value)}
        >
          <option value="">Choose income default</option>
          {categories
            .filter(
              (c) => c.status === "active" && c.transactionType === "income",
            )
            .map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
        </ImportSelect>
        <ImportSelect
          label="Default expense category"
          value={expense}
          onChange={(e) => setExpense(e.target.value)}
        >
          <option value="">Choose expense default</option>
          {categories
            .filter(
              (c) => c.status === "active" && c.transactionType === "expense",
            )
            .map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
        </ImportSelect>
      </div>
      <label className="flex min-h-11 items-start gap-3 py-3">
        <input
          type="checkbox"
          className="mt-1 size-5 shrink-0"
          checked={acknowledge}
          onChange={(e) => setAcknowledge(e.target.checked)}
        />
        Use these defaults for unknown or ambiguous category labels in this
        file.
      </label>
      <Button
        disabled={!valid || !income || !expense}
        onClick={() =>
          onPreview({
            version: draft.version,
            mapping,
            incomeCategoryId: income,
            expenseCategoryId: expense,
            acknowledgeDefaultCategory: acknowledge,
            profileId: !mappingChanged ? selected?.id : undefined,
            profileVersion: !mappingChanged ? selected?.version : undefined,
          })
        }
      >
        Prepare preview
      </Button>
      <details className="rounded-xl border p-3">
        <summary className="min-h-11 cursor-pointer p-2 font-semibold">
          Manage mapping profiles
        </summary>
        <p className="my-3">
          Profiles save column mapping only. Choose category defaults for every
          file.
        </p>
        <ImportInput
          label="Mapping profile label"
          value={label}
          maxLength={120}
          onChange={(e) => setLabel(e.target.value)}
        />
        <div className="mt-3 flex flex-wrap gap-3">
          <Button
            disabled={!valid || !label.trim()}
            onClick={() => onSaveProfile(label, mapping)}
          >
            Save new mapping profile
          </Button>
          <Button
            variant="ghost"
            disabled={!valid || !label.trim() || !selected}
            onClick={() => onSaveProfile(label, mapping, selected)}
          >
            Update selected profile
          </Button>
          <Button
            variant="ghost"
            disabled={!selected}
            onClick={() => selected && onDeleteProfile(selected)}
          >
            Delete selected profile
          </Button>
        </div>
      </details>
    </fieldset>
  );
}
