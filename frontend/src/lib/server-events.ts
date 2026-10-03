import { SeverityNumber, logs } from "@opentelemetry/api-logs";

export const APP_INSTRUMENTATION_SCOPE = "expense-tracker.web";

const HTTP_METHODS = [
  "GET",
  "HEAD",
  "POST",
  "PUT",
  "PATCH",
  "DELETE",
  "OPTIONS",
] as const;

export type ServerEvent =
  | {
      type: "auth.operation";
      operation: "login" | "callback" | "refresh" | "logout" | "readiness";
      category: "success" | "invalid_credentials" | "dependency_unavailable";
      durationMs: number;
    }
  | { type: "server.startup" }
  | { type: "server.shutdown"; signal: "SIGTERM" | "SIGINT" }
  | {
      type: "api.proxy.failure";
      method: (typeof HTTP_METHODS)[number];
      failureKind:
        "invalid_configuration" | "upstream_unavailable" | "upstream_error";
      statusCode?: number;
    };

export interface SafeServerEvent {
  name: ServerEvent["type"];
  attributes: Record<string, string | number>;
}

export function normalizeServerEvent(
  value: unknown,
): SafeServerEvent | undefined {
  if (!value || typeof value !== "object") return undefined;

  const record = value as Record<string, unknown>;
  switch (record.type) {
    case "auth.operation":
      if (
        !["login", "callback", "refresh", "logout", "readiness"].includes(
          record.operation as string,
        ) ||
        !["success", "invalid_credentials", "dependency_unavailable"].includes(
          record.category as string,
        ) ||
        typeof record.durationMs !== "number" ||
        !Number.isFinite(record.durationMs) ||
        record.durationMs < 0 ||
        record.durationMs > 300_000
      )
        return undefined;
      return {
        name: "auth.operation",
        attributes: {
          component: "web",
          operation: record.operation as string,
          category: record.category as string,
          duration_ms: record.durationMs,
        },
      };
    case "server.startup":
      return {
        name: "server.startup",
        attributes: { component: "web" },
      };
    case "server.shutdown":
      if (record.signal !== "SIGTERM" && record.signal !== "SIGINT") {
        return undefined;
      }
      return {
        name: "server.shutdown",
        attributes: { component: "web", signal: record.signal },
      };
    case "api.proxy.failure": {
      if (
        !HTTP_METHODS.includes(
          record.method as (typeof HTTP_METHODS)[number],
        ) ||
        ![
          "invalid_configuration",
          "upstream_unavailable",
          "upstream_error",
        ].includes(record.failureKind as string)
      ) {
        return undefined;
      }

      const attributes: Record<string, string | number> = {
        component: "web",
        method: record.method as string,
        failure_kind: record.failureKind as string,
      };
      if (
        typeof record.statusCode === "number" &&
        Number.isInteger(record.statusCode) &&
        record.statusCode >= 100 &&
        record.statusCode <= 599
      ) {
        attributes.status_code = record.statusCode;
      }
      return { name: "api.proxy.failure", attributes };
    }
    default:
      return undefined;
  }
}

export function logServerEvent(value: ServerEvent): void {
  const safeEvent = normalizeServerEvent(value);
  if (!safeEvent) return;

  logs.getLogger(APP_INSTRUMENTATION_SCOPE).emit({
    severityNumber: SeverityNumber.INFO,
    body: safeEvent.name,
    attributes: safeEvent.attributes,
  });
}
