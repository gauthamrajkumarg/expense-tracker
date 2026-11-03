import Link from "next/link";
import { ChevronRight } from "lucide-react";
import { findWorkspaceRoute } from "./workspace-routes";

export function Breadcrumbs({ pathname }: { pathname: string }) {
  const route = findWorkspaceRoute(pathname);
  if (!route) return null;

  return (
    <nav aria-label="Breadcrumb" className="text-muted-foreground text-sm">
      <ol className="flex min-w-0 flex-wrap items-center gap-1">
        {route.breadcrumbs.map((label, index) => {
          const current = index === route.breadcrumbs.length - 1;
          return (
            <li
              key={`${route.path}-${label}`}
              aria-current={current ? "page" : undefined}
              className="flex min-w-0 items-center gap-1"
            >
              {index > 0 && (
                <ChevronRight aria-hidden="true" className="size-4" />
              )}
              {index === 0 ? (
                <Link
                  href="/dashboard"
                  className="hover:text-foreground min-h-11 min-w-11 content-center rounded-lg px-2 focus-visible:ring-2"
                >
                  {label}
                </Link>
              ) : (
                <span className={current ? "text-foreground font-medium" : ""}>
                  {label}
                </span>
              )}
            </li>
          );
        })}
      </ol>
    </nav>
  );
}
