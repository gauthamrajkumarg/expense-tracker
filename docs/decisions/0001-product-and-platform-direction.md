# ADR 0001: Product and Platform Direction

- **Status:** Accepted
- **Date:** 2026-09-22

## Context

The existing generic expense tracker is insufficient for the portfolio goal. It does not demonstrate a differentiated product problem or the full-stack engineering, security, testing, observability, integration, accessibility, and delivery discipline intended for the portfolio.

The approved product design targets people whose income and spending cross currencies, whose income can be irregular, and who need a normalized view without making the product a bank, payment processor, autonomous adviser, or full accounting system.

## Decision

Build a privacy-first cross-border personal finance intelligence platform for freelancers and remote workers. The product will consolidate transactions, preserve original currency context, normalize cash flow, support irregular-income-aware reporting and budgets, help identify recurring costs, and estimate financial runway.

The repository remains a language-agnostic monorepo with separately deployable applications. Adopt the following platform direction:

- **API:** ASP.NET Core 10 in C#, retaining Clean Architecture boundaries for API, Application, Domain, and Infrastructure.
- **Web:** a Next.js web application using TypeScript and Tailwind CSS; authoritative business logic remains in the .NET API.
- **Data:** MongoDB.
- **API contracts:** the ASP.NET Core OpenAPI document is the authoritative HTTP contract. Generate a typed TypeScript client from it, require frontend features to use that shared client, and fail CI when committed generated output is stale or a breaking contract changes without an intentional update.
- **Local orchestration:** Aspire is the authoritative application model for the API, web application, MongoDB, and development telemetry. Docker Compose is the portable local-development and CI fallback and must provide the same core API, web, and MongoDB topology.
- **Observability:** OpenTelemetry is the permanent vendor-neutral instrumentation contract. Applications export OTLP to an OpenTelemetry Collector rather than coupling directly to a storage vendor.
- **Deployment:** reviewed, distribution-neutral Helm sources are the reproducible Kubernetes deployment contract for separate API and web workloads. Aspire-generated artifacts may be used for comparison or bootstrapping, not as the deployment contract.
- **Repository flow:** `develop` is the integration branch; `main` remains stable and release-ready.

Adopt this platform in stages. Start with the responsive web MVP and evaluate PWA improvements before evaluating Expo/native work after device requirements are validated. Use npm initially; defer additional TypeScript workspace tooling until the stated adoption thresholds are met. Keep full self-hosted observability optional for the normal edit-build-test loop.

## Alternatives Considered

- **All-TypeScript backend:** Rejected. Retaining ASP.NET Core 10 and its existing Clean Architecture projects provides the intended backend portfolio depth while Next.js serves the web presentation layer.
- **React Native-first:** Rejected. A responsive web application reaches the MVP sooner; native work is deferred until validated requirements such as camera capture, offline synchronization, push notifications, or biometrics justify it.
- **Nx-first:** Rejected. Sprint 0 does not need Nx, pnpm, or Turborepo. Evaluate lighter workspace tooling only when there is a second TypeScript application or at least three independently built shared TypeScript packages; evaluate Nx only for a measured project-graph, generators, or affected-only execution benefit.
- **ELK-first:** Rejected. OpenTelemetry and an OpenTelemetry Collector preserve vendor neutrality. The optional Compose observability profile uses Prometheus, Loki, Tempo, and Grafana; Elastic/ELK remains an alternative collector destination only where full-text search or an existing Elastic operating model justifies it.
- **Separate repositories:** Rejected. A language-agnostic monorepo supports shared API contracts and coordinated delivery while applications remain separately deployable.

## Consequences

This choice creates a broader operational surface: two application stacks, MongoDB, orchestration, generated API contracts, observability, container images, and Kubernetes deployment maintenance.

It provides stronger portfolio coverage across modern full-stack engineering, secure boundaries, contract-driven integration, observability, containerization, and operational delivery.

Complexity is managed through staged adoption: a web-first MVP, Aspire with a portable Docker Compose fallback, optional self-hosted observability in local development, deferred native development, and deferred TypeScript workspace tooling until it provides measured value.
