# Implementation progress

## S01 — Foundation, identity and application shell

**Status** Complete locally. Started December 16, 2026 at approximately 8:00 p.m. Pacific. The verified demo was available roughly 10 minutes after authorization. The official challenge deadline was not supplied, so this timing uses the authorization time as the planning reference.

| Task | Evidence |
| --- | --- |
| 01.01 — Fixed stack and tooling | Locked server and frontend dependencies, checked-in formatting configuration, clean builds |
| 01.02 — PostgreSQL startup | Initial migration and synthetic seed completed in Compose. Readiness passed. The same three staff records survived a rerun of the seed and a restart. |
| 01.03 — Identity and session enforcement | Five PostgreSQL integration cases passed, covering all three roles, unauthorized API access, CSRF rejection, logout and staff deactivation. |
| 01.04 — React shell and synthetic staff | Three Playwright scenarios passed in Chromium, covering each role's sign-in, reload and sign-out. |
| 01.05 — CI and local instructions | Build and verification workflow added. Hosted GitHub Actions execution is pending. |

Branch `sprint/s01-foundation`. The workspace had no Git history when S01 began.

### Verification

- .NET formatting, Release build and the five integration cases passed. The server build reported zero warnings or errors.
- Frontend clean install, ESLint, Prettier, type checking, production build and the two Vitest cases passed. The final npm audit reported zero vulnerabilities for the frontend lockfile. The production bundler emitted two warnings about annotation comments in the upstream Zod package.
- Compose migration, readiness and reseed/restart checks passed. OpenAPI exposed four authentication routes.
- The local demo is available at [localhost:8080](http://localhost:8080). Sign in with any account in the [README](../README.md), reload to check that the session persists, then sign out.

### Acceptance and next sprint

S01 partially exercised A09. The complete A09 gate still requires an unauthorized clinical operation. The restart check covered staff records only. The complete A10 gate needs the P0 workflow and persisted metrics. Formal results for A01–A10, B01–B03 and C01–C02 remain NOT RUN.

Usage and reset times for the five-hour, daily and weekly windows were unavailable. Codex handled this sprint. The exact model and reasoning setting were not exposed to the workspace.

S02 is the next proposed sprint, covering practice configuration and the patient workspace.

## S02 — Practice configuration and patient workspace

**Status** Complete locally. Authorized December 16, 2026 at approximately 8:12 p.m. Pacific. Final browser verification passed roughly 12 minutes later.

| Task | Evidence |
| --- | --- |
| 02.01 — Practice and scheduling resources | PostgreSQL migration applied to the existing S01 database. Prior staff IDs persisted. Provider integration coverage verifies that each provider uses its staff resource. |
| 02.02 — Admin practice settings | Practice details, working hours, unavailable periods, staff, providers, operatories, appointment types and procedure catalog are accessible through Settings. Tests verify admin authorization, interval validation, UTC conversion, stale versions and inactive providers. |
| 02.03 — Patient registration and search | Backend and Chromium cover registration, case- and accent-insensitive search, editing and deactivation. PostgreSQL checks verify that deactivation preserves the patient and deactivates its scheduling resource. |
| 02.04 — Medical history and alerts | Backend verifies that amendments preserve prior attributed history. Browser tests verify that front desk sees an alert count while an active provider sees details. |
| 02.05 — Patient workspace and seed | The upgraded demo seeded 12 patients, two providers, three operatories and nine procedures. Staff can navigate from the patient directory to the profile and medical-history section. |

### Verification

- .NET formatting and Release build passed with zero warnings or errors. All 10 PostgreSQL integration tests passed.
- Frontend lint, formatting, type check, two Vitest tests and production build passed. The production bundle still emits the upstream Zod annotation warnings described under S01.
- All five Playwright scenarios passed against the Compose demo. The first S02 browser run exposed a test that started navigation before sign-out finished. The test now waits for the sign-in screen before switching roles.
- Hosted GitHub Actions execution is pending. Account usage windows and exact Codex model and effort remain unavailable to the workspace.

A01 now has evidence for registration, search and persisted patient records. Booking completes its acceptance scenario in S03. A09 still requires a clinical signing attempt, and A10 still requires the complete P0 workflow. All formal phase gates remain NOT RUN.

**Next** S03, resource-backed appointment booking and visit statuses.
