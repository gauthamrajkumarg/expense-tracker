import { apiClient } from "@/lib/api/client";
import { LedgerError } from "@/features/onboarding/adapter";
import type { components } from "@/lib/api/generated/schema";
import type {
  NewTransaction,
  Transaction,
  TransactionQuery,
  TransactionUpdate,
  RecalculationRequest,
  ClassificationUpdate,
} from "./types";
async function read<T>(
  request: Promise<{
    data?: T;
    error?: components["schemas"]["ProblemDetails"];
    response: Response;
  }>,
): Promise<T> {
  try {
    const result = await request;
    if (!result.response.ok) {
      const problem = result.error as
        components["schemas"]["HttpValidationProblemDetails"] | undefined;
      throw new LedgerError(result.response.status, problem?.errors);
    }
    // DELETE deliberately returns 204 with no body.
    if (result.data === undefined && result.response.status !== 204)
      throw new LedgerError(result.response.status);
    return result.data as T;
  } catch (error) {
    throw error instanceof LedgerError ? error : new LedgerError(0);
  }
}
const options = (signal?: AbortSignal) => ({
  cache: "no-store" as const,
  signal: signal
    ? AbortSignal.any([signal, AbortSignal.timeout(20_000)])
    : AbortSignal.timeout(20_000),
});
export const transactionApi = {
  recalculate: (body: RecalculationRequest, signal?: AbortSignal) =>
    read(
      apiClient.POST("/api/transactions/normalizations/recalculate", {
        ...options(signal),
        body,
      }),
    ),
  summary: (signal?: AbortSignal) =>
    read(apiClient.GET("/api/transactions/summary", options(signal))),
  interpret: (
    text: string,
    signal?: AbortSignal,
    context: Omit<
      components["schemas"]["InterpretTransactionRequest"],
      "text"
    > = {},
  ) =>
    read(
      apiClient.POST("/api/transactions/interpret", {
        ...options(signal),
        body: { text, ...context },
      }),
    ),
  list: (query: TransactionQuery, signal?: AbortSignal) =>
    read(
      apiClient.GET("/api/transactions", {
        ...options(signal),
        params: { query },
      }),
    ),
  get: (transactionId: string) =>
    read(
      apiClient.GET("/api/transactions/{transactionId}", {
        ...options(),
        params: { path: { transactionId } },
      }),
    ),
  create: async (body: NewTransaction) => {
    try {
      const saved = await read(
        apiClient.POST("/api/transactions", { ...options(), body }),
      );
      if (!saved || typeof saved.id !== "string" || !saved.id)
        throw new LedgerError(201);
      return saved;
    } catch (error) {
      if (
        error instanceof LedgerError &&
        (error.status === 0 ||
          (error.status >= 200 && error.status < 300) ||
          error.status === 409 ||
          error.status >= 500)
      ) {
        throw new LedgerError(
          error.status,
          error.fields,
          "We could not confirm whether this transaction was saved. Retry the same save to recover its result safely.",
          true,
        );
      }
      throw error;
    }
  },
  update: (transactionId: string, body: TransactionUpdate) =>
    read(
      apiClient.PATCH("/api/transactions/{transactionId}", {
        ...options(),
        params: { path: { transactionId } },
        body,
      }),
    ),
  updateClassification: (
    transactionId: string,
    body: ClassificationUpdate,
    signal?: AbortSignal,
  ) =>
    read(
      apiClient.PATCH("/api/transactions/{transactionId}/classification", {
        ...options(signal),
        params: { path: { transactionId } },
        body,
      }),
    ),
  listCorrections: (
    transactionId: string,
    cursor?: string,
    limit = 20,
    signal?: AbortSignal,
  ) =>
    read(
      apiClient.GET("/api/transactions/{transactionId}/corrections", {
        ...options(signal),
        params: { path: { transactionId }, query: { cursor, limit } },
      }),
    ),
  reverseCorrection: (
    transactionId: string,
    correctionId: string,
    version: ClassificationUpdate["version"],
    note?: string,
    signal?: AbortSignal,
  ) =>
    read(
      apiClient.POST(
        "/api/transactions/{transactionId}/corrections/{correctionId}/reverse",
        {
          ...options(signal),
          params: { path: { transactionId, correctionId } },
          body: { version, note },
        },
      ),
    ),
  remove: async (transaction: Transaction): Promise<void> => {
    await read(
      apiClient.DELETE("/api/transactions/{transactionId}", {
        ...options(),
        params: {
          path: { transactionId: transaction.id },
          query: { version: transaction.version },
        },
      }),
    );
  },
};
