# Platform and deployment guidance

- Root `AGENTS.md` is inherited; this file specializes and overrides it for files under `deploy/`.
- Keep Aspire as the primary local application model for API, web, MongoDB, and development telemetry. Maintain Docker Compose as a portable fallback with the same core topology and health/dependency behavior.
- Build separate hardened API and web images with multi-stage builds, minimal runtimes, non-root users, graceful shutdown, health checks, and read-only-root-filesystem compatibility. Never bake secrets or local configuration into images.
- Instrument through vendor-neutral OpenTelemetry and export OTLP to a Collector. Keep the full Grafana, Loki, Tempo, and Prometheus stack optional for the normal development loop.
- Maintain reviewed, distribution-neutral Helm sources for separate API and web workloads. Include edge TLS/routing, probes, resource policies, security contexts, NetworkPolicies, disruption controls, rollout safety, and rollback by verified image digest.
- Do not perform destructive live-cluster operations. Start live Kubernetes access read-only and require explicit user authorization, target confirmation, backup/rollback evidence, and a maintenance plan before any mutation.
- Validate Compose rendering, image builds/scans, Helm lint/template output, and policy checks appropriate to the changed artifact.
