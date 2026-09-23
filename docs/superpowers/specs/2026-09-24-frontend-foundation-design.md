# Sprint 0 Frontend Foundation Design

**Date:** 2026-09-24  
**Status:** Accepted design direction; awaiting written-spec review  
**Issue:** #3 — Deliver the Next.js/TypeScript/Tailwind web baseline with quality gates

## Purpose

Establish a reproducible, accessible, mobile-first frontend foundation for the cross-border personal-finance MVP. Sprint 0 must produce a polished application shell and durable UI conventions without implementing authentication, transactions, dashboards, or other product features.

The foundation should demonstrate modern frontend engineering while keeping the team focused on MVP outcomes rather than building a general-purpose design system.

## Decisions

### Application framework

Use the Next.js App Router with strict TypeScript and Tailwind CSS. Use npm during Sprint 0 and keep the frontend in the existing `frontend/` boundary. Do not introduce Nx, pnpm, Turborepo, Expo, React Native, or a second frontend application.

Prefer React Server Components. Add `"use client"` only where browser state or interactive primitives require it.

### Component foundation

Adopt shadcn/ui selectively as a source-code distribution mechanism, not as a preinstalled component catalogue. Generated component source is repository-owned and may be customized to the product's design language.

Use Radix primitives where shadcn components need accessible interaction behavior such as focus management, keyboard navigation, dialogs, menus, tabs, and tooltips. Use Lucide for interface icons and Sonner for transient notifications.

Sprint 0 may add only components required by the application shell or its representative states:

- Button
- Input and Label
- Card
- Badge
- Alert
- Skeleton
- Dropdown Menu
- Dialog
- Sheet
- Tabs
- Tooltip
- Sonner notification host

Components are added on demand. No component is installed solely because it might be useful later.

### Product-owned design tokens

Define semantic tokens through Tailwind and global CSS rather than scattering raw presentation values through feature code.

The initial token vocabulary covers:

- page background, raised surface, muted surface, and border
- primary text, muted text, and inverse text
- brand primary and accent
- positive/income, negative/expense, warning, and destructive states
- visible focus ring
- typography scale and font weights
- spacing, radius, and shadow conventions
- light and dark color schemes
- tabular numerals for currency and financial summaries

Income and expense meaning must never depend on color alone. Pair semantic color with a sign, label, icon, or other textual cue. All foreground/background combinations used by the shell must meet WCAG 2.2 AA contrast expectations.

The palette should feel friendly and calm rather than resembling a trading terminal or a generic shadcn starter. Product identity comes from tokens, typography, spacing, content, and composition—not from modifying low-level accessibility behavior.

## Structure

Use a feature-first application structure without creating speculative packages:

```text
frontend/
├── src/
│   ├── app/                 # routes, layouts, providers, global styles
│   ├── components/
│   │   ├── ui/              # shadcn-derived primitives
│   │   └── shell/           # application frame and navigation
│   ├── features/            # future product capabilities
│   ├── lib/                 # shared helpers and server-only configuration
│   └── test/                # shared test setup
├── public/
└── tests/
```

Do not create shared workspace packages until a real second consumer exists. The later generated OpenAPI client remains the only browser API boundary; Sprint 0 shell components must not issue ad hoc HTTP requests.

## Application shell

The root route renders a responsive, non-authenticated demonstration shell that communicates the intended product direction without implementing live features.

The shell includes:

- product identity and concise cross-border-finance positioning
- desktop navigation and an accessible mobile sheet
- representative summary cards using static fixture data
- multi-currency and irregular-income context
- intentional loading, empty, and error-state examples
- keyboard-visible navigation and skip-to-content support
- light and dark theme support

Static fixture values must be clearly presentation-only and live next to the shell or test support. They must not masquerade as an API integration or duplicate future transport models.

## Runtime and API routing

Browser code uses the same-origin relative `/api` path. No environment-specific API origin may be exposed through a `NEXT_PUBLIC_` variable.

If local Next.js server-side proxying is required, the server may read optional `API_BASE_URL` at runtime. Aspire, Docker Compose, or the deployment Gateway owns environment-specific routing. This preserves build-once, promote-by-digest deployment.

## Accessibility

The shell and shared components must provide:

- semantic landmarks and heading order
- keyboard operation for every interactive element
- visible focus indication
- accessible names and descriptions
- correct focus return for overlays
- reduced-motion behavior where animation is introduced
- WCAG 2.2 AA contrast
- non-color financial meaning
- responsive behavior beginning at phone-sized viewports

Radix behavior must not be replaced with custom interaction code unless a documented requirement cannot be met otherwise.

## Quality gates

Provide npm scripts for:

- formatting and format verification
- linting
- strict type checking
- unit and component tests
- production build

Tests cover user-visible behavior rather than component internals. At minimum they verify shell rendering, mobile navigation accessibility, theme behavior, financial meaning without color dependence, and representative state rendering.

The repository pre-commit configuration and GitHub Actions workflow must call the frontend scripts relevant to changed frontend files. A fresh checkout using the documented Node.js/npm versions must install from the lockfile, run all gates, and produce a production build.

## Documentation

Update the root and frontend development documentation with:

- pinned Node.js and npm requirements
- deterministic install command
- development, test, verification, and production-build commands
- component-addition convention
- token and accessibility rules
- same-origin API routing behavior
- explicit statement that Storybook is deferred

## Deferred choices

The following are intentionally outside Sprint 0:

- Storybook, until the project has roughly 10–15 meaningful reusable components or visual-regression needs justify it
- charting libraries, until dashboard stories define actual chart requirements
- form frameworks and schema libraries, until a product form requires them
- package publication or a standalone design-system workspace
- animation libraries
- PWA and native application work
- product features or live API integration

## Alternatives considered

### Build every component from scratch

Rejected because accessible overlays, menus, focus management, and keyboard behavior are costly undifferentiated work. It would reduce MVP delivery speed without strengthening the portfolio.

### Adopt a packaged visual framework such as MUI or Ant Design

Rejected for the MVP because it imposes a recognizable visual and abstraction layer, making product differentiation harder and customization more dependent on library-specific override patterns.

### Install the full shadcn catalogue

Rejected because unused generated code increases maintenance and review surface. Components will be added only when required.

### Tailwind plus selective shadcn/Radix

Selected because it combines accessible behavior, repository-owned component source, rapid delivery, and enough control to build a distinctive fintech experience.

## Acceptance boundary

This design is complete when issue #3's acceptance criteria pass and the repository contains a reproducible Next.js shell, a small accessible component foundation, semantic product tokens, frontend quality gates, and current setup documentation. No product feature implementation is required.
