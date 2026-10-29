import type { components } from "@/lib/api/generated/schema";

export type Rule = components["schemas"]["CategorizationRuleResponse"];
export type RuleDraft = components["schemas"]["CategorizationRuleDraftRequest"];
export type RulePreview =
  components["schemas"]["CategorizationPreviewResponse"];
export type RuleApplication =
  components["schemas"]["CategorizationApplyResponse"];
export type RuleFieldErrors = NonNullable<
  components["schemas"]["HttpValidationProblemDetails"]["errors"]
>;
