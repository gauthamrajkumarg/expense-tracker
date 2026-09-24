import { cn } from "@/lib/utils";
export function Card({ className, ...props }: React.ComponentProps<"section">) {
  return (
    <section
      className={cn(
        "border-border bg-card rounded-3xl border p-5 shadow-sm",
        className,
      )}
      {...props}
    />
  );
}
