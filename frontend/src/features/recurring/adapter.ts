import { apiClient } from "@/lib/api/client";
import { LedgerError } from "@/features/onboarding/adapter";
import type { components } from "@/lib/api/generated/schema";
import type { PutRecurringDecision } from "./types";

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
    if (result.data === undefined)
      throw new LedgerError(result.response.status);
    return result.data;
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
export const recurringApi = {
  list: (includeDismissed = false, signal?: AbortSignal) =>
    read(
      apiClient.GET("/api/recurring-candidates", {
        ...options(signal),
        params: { query: { includeDismissed } },
      }),
    ),
  put: (
    fingerprint: string,
    body: PutRecurringDecision,
    signal?: AbortSignal,
  ) =>
    read(
      apiClient.PUT("/api/recurring-candidates/{fingerprint}/decision", {
        ...options(signal),
        params: { path: { fingerprint } },
        body,
      }),
    ),
  reset: (
    fingerprint: string,
    version: number | string,
    signal?: AbortSignal,
  ) =>
    read(
      apiClient.DELETE("/api/recurring-candidates/{fingerprint}/decision", {
        ...options(signal),
        params: { path: { fingerprint }, query: { version } },
      }),
    ),
};
