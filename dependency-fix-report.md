# Next.js security dependency fix

## Change

- Pinned `next` and `eslint-config-next` from `16.3.8` to `16.4.3` in `frontend/package.json` and regenerated `frontend/package-lock.json` with `npm install --save-exact --no-audit --no-fund next@16.4.3 eslint-config-next@16.4.3`.
- The lockfile changes only the matching Next.js environment, ESLint plugin, and platform SWC packages; no unrelated package versions changed. It continues to resolve `sharp@0.35.5` and `source-map-js@1.2.2`.
- Updated `docs/development.md` to state the current pins and link the three advisories. The [image optimization](https://github.com/advisories/GHSA-2464-fhr4-w9xw), [Server Actions denial of service](https://github.com/advisories/GHSA-p3m5-59mp-jv5r), and [`use cache` typed-array](https://github.com/advisories/GHSA-673q-mjm6-r5xr) advisories list `16.4.1` as the patched Next.js release; the pinned `16.4.3` is beyond that version.

## Verification

| Command | Result |
| --- | --- |
| `npm --prefix frontend run format:check` | Passed |
| `npm --prefix frontend run lint` | Passed |
| `npm --prefix frontend run typecheck` | Passed |
| `npm --prefix frontend test -- --maxWorkers=1` | Passed: 41 files, 425 tests |
| `npm --prefix frontend run build` | Passed: Next.js 16.4.3 production build and standalone packaging |
| `npm --prefix frontend run test:e2e` | Passed: 34 Chromium browser tests against the standalone server |
| `npm --prefix frontend run api:check` | Passed: generated OpenAPI contract unchanged |
| `npm --prefix frontend ci --no-audit --no-fund` | Passed: clean installation of 592 packages from the lockfile |
| `git diff --check` | Passed |

The first unit run inside the sandbox failed while loading test modules because its temporary Vite cache files disappeared (`ENOENT`). The same full suite passed outside the sandbox; no test or application source changes were made for that environment failure. The build and browser tests also ran outside the sandbox to allow local compiler/browser processes and loopback sockets.

## Remaining check

The local `npm audit` request was rejected by automatic approval review because it would submit the full dependency inventory to a public endpoint. It was not retried. Frontend CI's production audit must verify the new lockfile on the pushed commit. No backend or deployment code changed, so their full suites were not repeated for this dependency-only fix.
