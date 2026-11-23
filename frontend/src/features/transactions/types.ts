import type { components, operations } from "@/lib/api/generated/schema";
export type Transaction = components["schemas"]["TransactionResponse"];
export type TransactionPage = components["schemas"]["TransactionPageResponse"];
export type TransactionNormalization = NonNullable<
  Transaction["normalization"]
>;
export type RecalculationRequest =
  components["schemas"]["RecalculateTransactionNormalizationsRequest"];
export type RecalculationResult =
  components["schemas"]["RecalculateTransactionNormalizationsResponse"];
export type InterpretationDraft = components["schemas"]["TransactionDraft"];
export type NewTransaction = components["schemas"]["CreateTransactionRequest"];
export type CreateRecovery = {
  retain: (draft: NewTransaction) => void;
  clear: () => void;
};
export type TransactionUpdate =
  components["schemas"]["UpdateTransactionRequest"];
export type ClassificationUpdate =
  components["schemas"]["UpdateClassificationRequest"];
export type ClassificationCorrection =
  components["schemas"]["ClassificationCorrectionResponse"];
export type ClassificationCorrectionPage =
  components["schemas"]["ClassificationCorrectionPageResponse"];
export type TransactionQuery = NonNullable<
  operations["ListTransactions"]["parameters"]["query"]
>;
// Partial capture values may come from Quick Entry; edit drafts carry id/version.
export type TransactionDraft = Partial<NewTransaction> &
  Partial<Pick<Transaction, "id" | "version">>;
