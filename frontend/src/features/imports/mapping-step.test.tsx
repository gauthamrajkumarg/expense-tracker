import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { expect, it, vi } from "vitest";
import { MappingStep } from "./mapping-step";
import { draft, category, income, source } from "./test-fixtures";
import type { Profile } from "./types";
const profile: Profile = {
  id: "profile",
  sourceId: source.id,
  accountId: draft.accountId,
  label: "Synthetic profile",
  version: 7,
  mapping: {
    dateColumn: 0,
    dateFormat: "yyyy-MM-dd",
    numberConvention: "invariantDecimal",
    amountMode: "signedPositiveExpense",
    amountColumn: 1,
  },
};
it("updates an existing profile's mapping while requiring explicit per-file defaults", async () => {
  const save = vi.fn();
  const preview = vi.fn();
  render(
    <MappingStep
      draft={draft}
      categories={[category, income]}
      profiles={[profile]}
      busy={false}
      onPreview={preview}
      onSaveProfile={save}
      onDeleteProfile={vi.fn()}
    />,
  );
  await userEvent.selectOptions(
    screen.getByLabelText("Saved mapping profile"),
    profile.id,
  );
  expect(
    screen.getByRole("button", { name: "Prepare preview" }),
  ).toBeDisabled();
  await userEvent.selectOptions(
    screen.getByLabelText("Date format"),
    "dd/MM/yyyy",
  );
  await userEvent.click(screen.getByText("Manage mapping profiles"));
  expect(
    screen.getByRole("button", { name: "Update selected profile" }),
  ).toBeEnabled();
  await userEvent.click(
    screen.getByRole("button", { name: "Update selected profile" }),
  );
  expect(save.mock.calls[0]).toEqual([
    profile.label,
    { ...profile.mapping, dateFormat: "dd/MM/yyyy" },
    profile,
  ]);
  await userEvent.selectOptions(
    screen.getByLabelText("Default income category"),
    income.id,
  );
  await userEvent.selectOptions(
    screen.getByLabelText("Default expense category"),
    category.id,
  );
  await userEvent.click(
    screen.getByRole("button", { name: "Prepare preview" }),
  );
  expect(preview.mock.calls[0][0]).toMatchObject({
    acknowledgeDefaultCategory: false,
    profileId: undefined,
    profileVersion: undefined,
  });
});
it("requires a date column after clearing a saved mapping", async () => {
  render(
    <MappingStep
      draft={draft}
      categories={[category, income]}
      profiles={[profile]}
      busy={false}
      onPreview={vi.fn()}
      onSaveProfile={vi.fn()}
      onDeleteProfile={vi.fn()}
    />,
  );
  await userEvent.selectOptions(
    screen.getByLabelText("Saved mapping profile"),
    profile.id,
  );
  await userEvent.selectOptions(
    screen.getByLabelText("Default income category"),
    income.id,
  );
  await userEvent.selectOptions(
    screen.getByLabelText("Default expense category"),
    category.id,
  );
  await userEvent.selectOptions(screen.getByLabelText("Date column"), "");
  expect(
    screen.getByRole("button", { name: "Prepare preview" }),
  ).toBeDisabled();
});
it("clears incompatible columns when switching between signed and debit/credit modes", async () => {
  const preview = vi.fn();
  render(
    <MappingStep
      draft={draft}
      categories={[category, income]}
      profiles={[profile]}
      busy={false}
      onPreview={preview}
      onSaveProfile={vi.fn()}
      onDeleteProfile={vi.fn()}
    />,
  );
  await userEvent.selectOptions(
    screen.getByLabelText("Saved mapping profile"),
    profile.id,
  );
  await userEvent.selectOptions(
    screen.getByLabelText("Default income category"),
    income.id,
  );
  await userEvent.selectOptions(
    screen.getByLabelText("Default expense category"),
    category.id,
  );
  await userEvent.selectOptions(
    screen.getByLabelText("Amount mode"),
    "debitCredit",
  );
  await userEvent.selectOptions(screen.getByLabelText("Debit column"), "0");
  await userEvent.selectOptions(screen.getByLabelText("Credit column"), "1");
  await userEvent.click(
    screen.getByRole("button", { name: "Prepare preview" }),
  );
  expect(preview.mock.calls[0][0].mapping).toMatchObject({
    amountColumn: null,
    debitColumn: "0",
    creditColumn: "1",
  });
  await userEvent.selectOptions(
    screen.getByLabelText("Amount mode"),
    "signedPositiveExpense",
  );
  await userEvent.selectOptions(screen.getByLabelText("Amount column"), "1");
  await userEvent.click(
    screen.getByRole("button", { name: "Prepare preview" }),
  );
  expect(preview.mock.calls[1][0].mapping).toMatchObject({
    amountColumn: "1",
    debitColumn: null,
    creditColumn: null,
  });
});
