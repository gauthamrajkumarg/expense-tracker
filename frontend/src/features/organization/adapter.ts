import { apiClient } from "@/lib/api/client";
import type { components } from "@/lib/api/generated/schema";
import type {
  Rule,
  RuleApplication,
  RuleDraft,
  RuleFieldErrors,
  RulePreview,
} from "./types";

export class OrganizationError extends Error {
  constructor(
    public status: number,
    public fields: RuleFieldErrors = {},
    message?: string,
  ) {
    super(
      message ??
        (status === 401
          ? "Your session ended. Sign in again to continue."
          : status === 409
            ? "This rule changed. Reload it and review your values."
            : status === 400
              ? "Please review the highlighted rule fields."
              : "We could not complete that rule request. Try again."),
    );
  }
}

const options = (signal?: AbortSignal) => ({
  cache: "no-store" as const,
  signal: signal ?? AbortSignal.timeout(20_000),
});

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
      const problem = result.error as
        components["schemas"]["HttpValidationProblemDetails"] | undefined;
      throw new OrganizationError(result.response.status, problem?.errors);
    }
    return result.data;
  } catch (error) {
    if (error instanceof DOMException && error.name === "AbortError")
      throw error;
    throw error instanceof OrganizationError ? error : new OrganizationError(0);
  }
}

export const listRules = (signal?: AbortSignal): Promise<Rule[]> => {
  if (signal?.aborted)
    return Promise.reject(
      new DOMException("The request was aborted.", "AbortError"),
    );
  return read(apiClient.GET("/api/categorization-rules", options(signal)));
};

export const previewRule = (
  draft: RuleDraft,
  signal?: AbortSignal,
): Promise<RulePreview> =>
  read(
    apiClient.POST("/api/categorization-rules/preview", {
      ...options(signal),
      body: draft,
    }),
  );

export const saveRule = (draft: RuleDraft, existing?: Rule): Promise<Rule> =>
  existing
    ? read(
        apiClient.PATCH("/api/categorization-rules/{ruleId}", {
          ...options(),
          params: { path: { ruleId: existing.id } },
          body: { ...draft, version: existing.version },
        }),
      )
    : read(
        apiClient.POST("/api/categorization-rules", {
          ...options(),
          body: draft,
        }),
      );

export const applyRule = (ruleId: string): Promise<RuleApplication> =>
  read(
    apiClient.POST("/api/categorization-rules/{ruleId}/apply", {
      ...options(),
      params: { path: { ruleId } },
    }),
  );

export const disableRule = (rule: Rule): Promise<Rule> =>
  read(
    apiClient.DELETE("/api/categorization-rules/{ruleId}", {
      ...options(),
      params: {
        path: { ruleId: rule.id },
        query: { version: rule.version },
      },
    }),
  );
