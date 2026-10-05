export async function register(): Promise<void> {
  if (process.env.NEXT_RUNTIME !== "nodejs") {
    return;
  }

  const { readServerConfig, readAuthConfig } = await import("./config/server");
  readServerConfig(process.env);
  readAuthConfig(process.env);

  const { installTelemetryShutdownHandlers, startTelemetry } =
    await import("./instrumentation.node");
  startTelemetry(process.env);
  installTelemetryShutdownHandlers();
}
