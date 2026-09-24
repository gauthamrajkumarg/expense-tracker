export type Theme = "light" | "dark" | "system";
export type ResolvedTheme = Exclude<Theme, "system">;
export function resolveTheme(
  saved: string | null,
  prefersDark: boolean,
): ResolvedTheme {
  if (saved === "light" || saved === "dark") return saved;
  return prefersDark ? "dark" : "light";
}
