import type { ComponentProps } from "react";
import { cn } from "@/lib/utils";
export const controlClass =
  "bg-card border-border min-h-11 min-w-11 w-full rounded-xl border px-3 py-2 text-base focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring disabled:opacity-50";
export function Input({ className, ...props }: ComponentProps<"input">) {
  return <input className={cn(controlClass, className)} {...props} />;
}
