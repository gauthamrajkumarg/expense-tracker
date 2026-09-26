import { metrics, trace } from "@opentelemetry/api";
import { OTLPLogExporter } from "@opentelemetry/exporter-logs-otlp-http";
import { OTLPMetricExporter } from "@opentelemetry/exporter-metrics-otlp-http";
import { OTLPTraceExporter } from "@opentelemetry/exporter-trace-otlp-http";
import { resourceFromAttributes } from "@opentelemetry/resources";
import { BatchLogRecordProcessor } from "@opentelemetry/sdk-logs";
import { PeriodicExportingMetricReader } from "@opentelemetry/sdk-metrics";
import { NodeSDK } from "@opentelemetry/sdk-node";
import { BatchSpanProcessor } from "@opentelemetry/sdk-trace-base";
import type {
  ReadableSpan,
  Span,
  SpanProcessor,
} from "@opentelemetry/sdk-trace-base";
import { APP_INSTRUMENTATION_SCOPE, logServerEvent } from "./lib/server-events";

const DEFAULT_SERVICE_NAME = "expense-tracker-web";
const EXPORT_TIMEOUT_MS = 2_000;
const MAX_QUEUE_SIZE = 512;
const MAX_EXPORT_BATCH_SIZE = 128;
const SHUTDOWN_TIMEOUT_MS = 5_000;

let telemetrySdk: NodeSDK | undefined;
let shutdownPromise: Promise<void> | undefined;
const registeredShutdownTargets = new WeakSet<object>();

export type ShutdownSignal = "SIGTERM" | "SIGINT";
type ShutdownTarget = Pick<NodeJS.Process, "once" | "removeListener">;

export function createAllowlistedSpanProcessor(
  delegate: SpanProcessor,
  allowedScopes: ReadonlySet<string> = new Set([APP_INSTRUMENTATION_SCOPE]),
): SpanProcessor {
  const isAllowed = (span: Span | ReadableSpan) =>
    allowedScopes.has(span.instrumentationScope.name);

  return {
    onStart(span, parentContext) {
      if (isAllowed(span)) delegate.onStart(span, parentContext);
    },
    onEnding(span) {
      if (isAllowed(span)) delegate.onEnding?.(span);
    },
    onEnd(span) {
      if (isAllowed(span)) delegate.onEnd(span);
    },
    forceFlush: () => delegate.forceFlush(),
    shutdown: () => delegate.shutdown(),
  };
}

export function resolveServiceName(env: NodeJS.ProcessEnv): string {
  return env.OTEL_SERVICE_NAME?.trim() || DEFAULT_SERVICE_NAME;
}

export function startTelemetry(env: NodeJS.ProcessEnv): NodeSDK | undefined {
  if (shutdownPromise) return undefined;
  if (telemetrySdk) return telemetrySdk;

  const endpoint = env.OTEL_EXPORTER_OTLP_ENDPOINT?.trim();
  if (!endpoint) {
    return undefined;
  }

  try {
    const baseUrl = new URL(endpoint);
    if (
      !["http:", "https:"].includes(baseUrl.protocol) ||
      baseUrl.username ||
      baseUrl.password ||
      baseUrl.href.includes("?") ||
      baseUrl.href.includes("#")
    ) {
      return undefined;
    }

    const serviceName = resolveServiceName(env);
    const signalUrl = (signal: string) => {
      const url = new URL(baseUrl);
      url.pathname = `${url.pathname.replace(/\/+$/, "")}/v1/${signal}`;
      return url.toString();
    };

    const boundedSpanProcessor = new BatchSpanProcessor(
      new OTLPTraceExporter({
        url: signalUrl("traces"),
        timeoutMillis: EXPORT_TIMEOUT_MS,
      }),
      {
        maxQueueSize: MAX_QUEUE_SIZE,
        maxExportBatchSize: MAX_EXPORT_BATCH_SIZE,
        scheduledDelayMillis: 5_000,
        exportTimeoutMillis: EXPORT_TIMEOUT_MS,
      },
    );
    const sdk = new NodeSDK({
      resource: resourceFromAttributes({ "service.name": serviceName }),
      autoDetectResources: false,
      instrumentations: [],
      spanProcessors: [createAllowlistedSpanProcessor(boundedSpanProcessor)],
      metricReaders: [
        new PeriodicExportingMetricReader({
          exporter: new OTLPMetricExporter({
            url: signalUrl("metrics"),
            timeoutMillis: EXPORT_TIMEOUT_MS,
          }),
          exportIntervalMillis: 30_000,
          exportTimeoutMillis: EXPORT_TIMEOUT_MS,
        }),
      ],
      logRecordProcessors: [
        new BatchLogRecordProcessor({
          exporter: new OTLPLogExporter({
            url: signalUrl("logs"),
            timeoutMillis: EXPORT_TIMEOUT_MS,
          }),
          maxQueueSize: MAX_QUEUE_SIZE,
          maxExportBatchSize: MAX_EXPORT_BATCH_SIZE,
          scheduledDelayMillis: 5_000,
          exportTimeoutMillis: EXPORT_TIMEOUT_MS,
        }),
      ],
    });

    sdk.start();
    telemetrySdk = sdk;

    trace
      .getTracer(APP_INSTRUMENTATION_SCOPE)
      .startSpan("server.startup")
      .end();
    metrics.getMeter(serviceName).createCounter("web.server.startups").add(1);
    logServerEvent({ type: "server.startup" });

    return sdk;
  } catch {
    // Collector configuration and startup failures must not prevent serving.
    return undefined;
  }
}

export function shutdownTelemetry(signal?: ShutdownSignal): Promise<void> {
  if (shutdownPromise) return shutdownPromise;

  const sdk = telemetrySdk;
  if (!sdk) return Promise.resolve();
  if (signal) logServerEvent({ type: "server.shutdown", signal });

  shutdownPromise = runBoundedShutdown(() => sdk.shutdown()).finally(() => {
    if (telemetrySdk === sdk) telemetrySdk = undefined;
  });
  return shutdownPromise;
}

export function runBoundedShutdown(
  shutdown: () => Promise<void>,
  timeoutMs = SHUTDOWN_TIMEOUT_MS,
): Promise<void> {
  let timeout: NodeJS.Timeout | undefined;
  const boundedTimeout = new Promise<void>((resolve) => {
    timeout = setTimeout(resolve, timeoutMs);
    timeout.unref?.();
  });

  return Promise.race([
    Promise.resolve()
      .then(shutdown)
      .catch(() => undefined),
    boundedTimeout,
  ])
    .then(() => undefined)
    .finally(() => {
      if (timeout) clearTimeout(timeout);
    });
}

export function installTelemetryShutdownHandlers(
  target: ShutdownTarget = process,
  shutdown: (signal: ShutdownSignal) => Promise<void> = shutdownTelemetry,
  exit: (code: number) => void = (code) => process.exit(code),
): void {
  if (registeredShutdownTargets.has(target)) return;
  registeredShutdownTargets.add(target);

  const handlers = new Map<ShutdownSignal, () => void>();
  let signalHandled = false;
  for (const signal of ["SIGTERM", "SIGINT"] as const) {
    handlers.set(signal, () => {
      if (signalHandled) return;
      signalHandled = true;
      void Promise.resolve()
        .then(() => shutdown(signal))
        .catch(() => undefined)
        .finally(() => {
          for (const [registeredSignal, handler] of handlers) {
            target.removeListener(registeredSignal, handler);
          }
          exit(signal === "SIGINT" ? 130 : 143);
        });
    });
  }

  for (const [signal, handler] of handlers) {
    target.once(signal, handler);
  }
}

