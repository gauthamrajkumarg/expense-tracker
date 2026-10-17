import { apiClient } from "@/lib/api/client";
import type { components } from "@/lib/api/generated/schema";

export type Profile = components["schemas"]["UserProfileResponse"];
export type Account = components["schemas"]["FinancialAccountResponse"];
export type Category = components["schemas"]["CategoryResponse"];
export type NewAccount = components["schemas"]["CreateFinancialAccountRequest"];
export type NewCategory = components["schemas"]["CreateCategoryRequest"];
export type FieldErrors = NonNullable<
  components["schemas"]["HttpValidationProblemDetails"]["errors"]
>;
export class LedgerError extends Error {
  constructor(
    public status: number,
    public fields: FieldErrors = {},
    message?: string,
    public ambiguousCreate = false,
  ) {
    super(
      message ??
        (status === 401
          ? "Your session ended. Sign in again to continue."
          : status === 409
            ? "This information changed or already exists. Reload the latest information, review your values, and try again."
            : status === 400
              ? "Please review the highlighted fields."
              : "We could not complete that request. Your values are still here. Try again."),
    );
  }
}
async function read<T>(
  request: Promise<{
    data?: T;
    error?: components["schemas"]["ProblemDetails"];
    response: Response;
  }>,
): Promise<T> {
  try {
    const result = await request;
    if (!result.response.ok || result.data === undefined) {
      const error = result.error as
        components["schemas"]["HttpValidationProblemDetails"] | undefined;
      throw new LedgerError(result.response.status, error?.errors);
    }
    return result.data;
  } catch (error) {
    throw error instanceof LedgerError ? error : new LedgerError(0);
  }
}
const options = () => ({
  cache: "no-store" as const,
  signal: AbortSignal.timeout(20_000),
});
export const ledgerApi = {
  profile: () => read(apiClient.GET("/api/profile", options())),
  accounts: (includeArchived = false) =>
    read(
      apiClient.GET("/api/accounts", {
        ...options(),
        params: { query: { includeArchived } },
      }),
    ),
  categories: (includeArchived = false) =>
    read(
      apiClient.GET("/api/categories", {
        ...options(),
        params: { query: { includeArchived } },
      }),
    ),
  updateAccount: (
    accountId: string,
    body: components["schemas"]["UpdateFinancialAccountRequest"],
  ) =>
    read(
      apiClient.PATCH("/api/accounts/{accountId}", {
        ...options(),
        params: { path: { accountId } },
        body,
      }),
    ),
  archiveAccount: (account: Account) =>
    read(
      apiClient.DELETE("/api/accounts/{accountId}", {
        ...options(),
        params: {
          path: { accountId: account.id },
          query: { version: account.version },
        },
      }),
    ),
  updateProfile: (body: components["schemas"]["UpdateUserProfileRequest"]) =>
    read(apiClient.PUT("/api/profile", { ...options(), body })),
  createAccount: async (body: NewAccount) => {
    try {
      return await read(
        apiClient.POST("/api/accounts", { ...options(), body }),
      );
    } catch (error) {
      // The backend's shared CurrencyCode reports homeCurrency, including for
      // account creation. Present that account error on its currency control.
      if (error instanceof LedgerError && error.fields.homeCurrency) {
        const { homeCurrency, ...fields } = error.fields;
        error.fields = {
          ...fields,
          currency: [...(fields.currency ?? []), ...homeCurrency],
        };
      }
      throw error;
    }
  },
  createCategory: (body: NewCategory) =>
    read(apiClient.POST("/api/categories", { ...options(), body })),
  updateCategory: (
    categoryId: string,
    body: components["schemas"]["UpdateCategoryRequest"],
  ) =>
    read(
      apiClient.PATCH("/api/categories/{categoryId}", {
        ...options(),
        params: { path: { categoryId } },
        body,
      }),
    ),
  archiveCategory: (category: Category) =>
    read(
      apiClient.DELETE("/api/categories/{categoryId}", {
        ...options(),
        params: {
          path: { categoryId: category.id },
          query: { version: category.version },
        },
      }),
    ),
};
