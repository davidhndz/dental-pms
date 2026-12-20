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

## S03 — Scheduling and visit lifecycle

**Status** Complete locally. The demo is running on [localhost:8080](http://localhost:8080).

| Task | Evidence |
| --- | --- |
| 03.01 — Appointment and reservation schema | Compose applied the migration with PostgreSQL's `btree_gist` exclusion constraint. A PostgreSQL test verified that an overlapping insert fails even outside the booking handler. |
| 03.02 — Booking and resource availability | Tests covered patient, provider, and operatory overlap, adjacent slots, competing requests, closed hours, a repeated daylight-saving hour, and atomic rollback when rescheduling fails. Configuration edits reject conflicts with upcoming appointments. |
| 03.03 — Visit lifecycle | The assigned clinical provider starts and completes the visit. Tests verified authorization, actual timestamps, checkout, and capacity release on cancellation. |
| 03.04 — Daily calendar | FullCalendar renders in the practice timezone with provider and operatory filters, slot selection, and booking and rescheduling forms. Chromium verified that the booking form retains input after a conflict. |
| 03.05 — Patient flow and appointment history | Chromium covered registration, booking, check-in, treatment, checkout, and viewing the persisted visit from the patient's profile. The first scheduling migration seeded ordinary demo appointments. |

### Verification and next sprint

- .NET formatting and Release build passed. The PostgreSQL suite covered 16 cases, including 6 added for scheduling. Frontend lint, formatting, type check, 2 Vitest tests, and production build passed.
- All 6 Chromium scenarios passed on the Compose demo. The browser suite exposed a calendar read-query translation issue that was fixed and covered in the PostgreSQL suite. Vite still reports the upstream Zod annotation warnings.
- The user authorized High effort for the transaction and concurrency work. Light is sufficient for routine UI work. Account usage limits and hosted CI results remain unavailable.

S03 supplied candidate evidence for A01–A03. Final P0 gate verification remains in S07. S04 covers the dental chart and treatment planning, including linking and releasing accepted treatment items when appointments are scheduled or cancelled.

## S04 — Dental chart and treatment planning

**Status** Complete locally. The [demo](http://localhost:8080) was upgraded from S03 with all five existing appointments intact.

| Task | Evidence |
| --- | --- |
| 04.01 — Examinations and findings | PostgreSQL tests cover clinical access, tooth and surface validation, examination timestamps, and attributed finding revisions. |
| 04.02 — Odontogram | All 32 permanent teeth can be selected by keyboard. Chromium recorded and reloaded a tooth #30 finding with an occlusal surface. |
| 04.03 — Treatment plans and decisions | Tests cover patient and finding ownership, fee snapshots, and concurrent decisions. A live front-desk check verified that clinical plan names and fees are withheld. |
| 04.04 — Appointment associations | PostgreSQL tests cover competing bookings, same-patient linkage, preservation on reschedule, and release on cancellation and no-show. |
| 04.05 — Worklist and patient treatment tab | Chromium covered finding → proposal → acceptance → booking → cancellation → accepted worklist. |

### Verification and next sprint

- A clean .NET Release build passed with zero warnings or errors. All 19 PostgreSQL integration cases passed. EF found no pending model changes after the migration.
- Frontend lint, formatting, type check, two Vitest cases, and production build passed. All seven Chromium scenarios passed on the upgraded demo. The upstream Zod annotation warnings remain.
- The user authorized High effort for the transaction and concurrency work. Light was sufficient for UI wiring. Account usage limits and hosted CI results were unavailable.

S04 supplied candidate evidence for A04 and A05. Final P0 gate verification remains in S07. S05 is procedure completion and the ledger, including a single financial charge for a completed billable procedure.

### Browser test isolation

Earlier local browser runs created timestamped synthetic patients in the demo database. The seven confirmed active test patients were archived through the patient API so their histories are preserved. Playwright now starts a separate Compose project with disposable database and session volumes, and hosted CI uses the same test setup.

## S05 — Procedure completion and patient ledger

**Status** Complete locally. The [demo](http://localhost:8080) upgraded with 12 active patients, nine appointments, and two treatment items preserved. Both ledger triggers were verified in the demo database.

| Task | Evidence |
| --- | --- |
| 05.01 — Procedure and ledger schema | PostgreSQL enforces distinct request IDs, one performed record per planned item, one charge per procedure, and one reversal per payment. The ledger source and immutability triggers are installed. |
| 05.02 — Procedure completion | The assigned provider can complete a scheduled plan item, link and complete an accepted item for the active visit, or record an unplanned service. Concurrent retries produce one completed procedure and one charge. An injected charge failure rolls back the completion, link, and chart change. |
| 05.03 — Ledger operations | Payment, debit or credit adjustment, and reversal append attributed rows. The test workflow produced a $150 balance after a $250 charge and $100 payment. Reversal restored $250. |
| 05.04 — Clinical and billing screens | Chromium exercised the confirmed tooth #30 restoration, posted charge, patient Billing tab, payment, and reversal. |
| 05.05 — Edge cases | Tests covered zero-fee completion, the accepted price after a catalog price change, unauthorized access, request mismatch, duplicate reversal, append-only enforcement, and negative balances. |

The .NET Release build, 22 PostgreSQL integration cases, frontend lint and formatting, type check, two Vitest cases, and all eight isolated Chromium scenarios passed. The demo database remained separate from browser test data. Hosted CI and account usage limits were unavailable.

S05 supplied candidate evidence for A06 and A08. Final P0 verification remains in S07. S06 adds visit notes and the daily dashboard.

## S06 — Visit notes and daily dashboard

**Status** Complete locally. The [demo](http://localhost:8080/dashboard) upgraded with all 12 active patients and nine prior appointments preserved. The new synthetic workflow seeded one signed note, one completed procedure, and two ledger entries. Rerunning the seed preserved those counts.

| Task | Evidence |
| --- | --- |
| 06.01 — SOAP notes and signature protections | PostgreSQL tests covered competing signatures on one draft version, stale and unauthorized signatures, signed-note immutability, visible signed history, and attributed addenda. |
| 06.02 — Encounter documentation and checkout | The visit links to its note. Authorized providers can review and sign saved SOAP content, and front desk can see the patient balance and open the ledger at checkout. |
| 06.03 — Dashboard read models | Tests verified the practice-local day across a daylight-saving boundary, production from actual completion, collections net of reversals, positive outstanding balances, and administrator-only financial results. |
| 06.04 — Dashboard UI | Staff can open schedule entries, waiting and treatment queues, completed visits, and the accepted-treatment worklist. The administrator report shows seven days of production and collections. |
| 06.05 — Demonstration workflow | Chromium covered registration, booking, check-in, a signed note with a persisted addendum, procedure completion, checkout, payment, and administrator dashboard visibility. |

The .NET Release build, 24 PostgreSQL tests, frontend lint and formatting, type check, two Vitest tests, and nine isolated Chromium scenarios passed. EF found no pending model changes. Hosted CI and account usage telemetry were unavailable.

S06 supplied candidate evidence for A07 and A09. All P0 implementation sprints are complete. S07 is the formal A01–A10 verification gate before any P1 work.

## S07 — P0 acceptance gate

**Status** A01–A10 passed locally. Locked .NET restore, formatting, 24 PostgreSQL tests, frontend lint, formatting, type check, 2 Vitest tests, and 9 Chromium scenarios passed. Hosted CI is pending.


| Gate | Result | Evidence |
| --- | --- | --- |
| A01 | PASS | Chromium patient registration, search, booking from the patient profile, and linked appointment history. |
| A02 | PASS | PostgreSQL rejects overlap for patient, provider and operatory. Concurrent requests produce one booking. Adjacent slots are allowed. |
| A03 | PASS | Chromium checks in a patient, verifies the dashboard waiting queue, and starts the visit as the assigned provider. |
| A04 | PASS | Chromium records a tooth #30 finding, reloads it, and records treatment acceptance. The accepted item appears on the worklist. |
| A05 | PASS | Chromium books accepted treatment, cancels its appointment, and verifies it returns to the worklist. |
| A06 | PASS | Concurrent PostgreSQL completion requests produce one completed procedure and one $250 charge. A forced charge failure rolls back the procedure and chart changes. |
| A07 | PASS | PostgreSQL rejects changes to the signed note. Chromium verifies that an attributed addendum survives reload. |
| A08 | PASS | PostgreSQL verifies a $150 balance after $100 payment against a $250 charge, with production unchanged and net collections up by $100. Reversal restores the original balance. |
| A09 | PASS | PostgreSQL rejects signing from front desk, administrator, and a clinical user who did not author the note. |
| A10 | PASS | A fresh disposable Compose stack is restarted and reseeded. Patient, appointment, treatment, clinical, and ledger records matched before and after. The dashboard and signed-in session persisted. |

## S07a — Calendar and scheduling usability

**Status** Complete locally on branch `sprint/s07a-calendar-ux`. This is P0 refinement only. P1 (S08) has not started. It was added at the user's request after a code review of the S07 candidate, and it changes no booking rule.

| Task | Evidence |
| --- | --- |
| 07a.01 — Hours in scheduling options | A PostgreSQL case checks that options include practice and provider weekly hours. |
| 07a.02 — Provider and operatory columns | A browser check showed two provider columns, the by-operatory toggle, a fully shaded closed Saturday and provider colors. Chromium finds both column headers by name. |
| 07a.03 — Side drawer and booking defaults | Chromium: a slot click opens the drawer with that column's provider selected and the calendar still visible. Patient search runs as you type. Appointment type is now chosen explicitly. |
| 07a.04 — Drag and resize | Chromium: a drag to another provider column persisted the new provider, and a drop onto a booked time reverted with the server's reason and left the stored time unchanged. |
| 07a.05 — CSRF token caching | Two Vitest cases: one token request for two mutations, and one retry after a rejected token. |

Two regressions found and fixed during the sprint: the drawer covered the header's Sign out button, and the page heading's Book appointment button. The header is now sticky above the drawer, and page content narrows beside it on wide screens. Choosing an appointment type no longer overwrites a duration set by a linked treatment.

### Verification

- .NET format check and Release tests passed with Docker (25 PostgreSQL cases, 1 added). No local .NET SDK was installed, so the official SDK image ran them.
- Frontend lint, formatting, type check, production build and 10 Vitest cases passed (8 added).
- All 11 Chromium scenarios passed on a fresh disposable Compose stack (2 added, 2 updated for the drawer and explicit type).
- Not run: hosted CI, and an iPad or phone layout check.

### Known limits and next step

- The calendar caps at seven columns. One-off provider exceptions are enforced on save but not shaded.
- Not built, proposed for a later bounded sprint: week view, find-next-available, a ghost block while booking, and keyboard shortcuts. The UI also still differs from the SAD's shadcn and Recharts choices (see DECISIONS.md).

Model and effort: Sonnet 5.5 at the session default. No escalation was needed, because no booking transaction or lock changed. Usage telemetry is unknown.

## S07b — Week view and next available time

**Status** Complete locally on branch `sprint/s07b-week-next-available`, branched from S07a. This is P0 refinement only. P1 (S08) has not started, and no booking rule changed.

| Task | Evidence |
| --- | --- |
| 07b.01 — Next-available search | Two PostgreSQL cases: suggestions are ascending and 30 minutes long, the first suggestion books successfully, later searches skip the booked provider time, and a patient's own booking removes overlapping suggestions. An unknown appointment type returns a validation error. |
| 07b.02 — Week view | Chromium: week view renders one provider's weekdays with shading, and a drag to another day persisted. I also checked the drag by hand in the browser pane. |
| 07b.03 — Find next available in the drawer | Chromium: choosing a suggestion fills provider, operatory and time, and the booking saves. |

The search is a read-only suggestion built from the same rules as booking: practice hours, provider hours, unavailable periods, reserved time, the patient's own bookings, and skipped or repeated daylight-saving times. The booking transaction still decides, so a suggestion taken by someone else first fails with the usual conflict message.

### Verification

- .NET format check and Release tests passed with Docker (27 PostgreSQL cases, 2 added).
- Frontend lint, formatting, type check, production build and 10 Vitest cases passed.
- All 13 Chromium scenarios passed on a fresh disposable Compose stack (2 added).
- Not run: hosted CI and tablet layouts.

### Known limits and next step

- The week view follows one provider or operatory at a time. With no filter it uses the first, and the filter shows "First provider".
- Suggestions look 28 days ahead, return up to five, and step in 15 minutes. Reschedules don't offer the finder.
- Still deferred: a ghost block while booking and keyboard shortcuts.

Model and effort: Sonnet 5.5 at the session default. The search only reads data, so no escalation was needed. Usage telemetry is unknown.

## S08 — P1 manufacturing foundations

David approved S08 after the S07 review. The **Production** workspace supports printer and station setup, staff qualifications and resource availability, fabrication requirements linked to accepted treatments and optional delivery visits, estimates, scheduling, and operator-confirmed job actions.

- A production plan reserves the printer through unload, staff during each active task, and the station during post-processing. These reservations share PostgreSQL’s overlap constraint with appointments.
- Failed and cancelled attempts remain in the queue history. A partial unique index prevents a second attempt from occupying the printer until an authorized operator records physical release. Readiness requires explicit input, setup, print, unload, and post-processing confirmations.
- The demo seeds two printers, one finishing station, and a queued attempt linked to Iris Wells’s accepted night guard and delivery visit.
- S09 owns coordinated timeline and delivery-risk reporting. B01–B03 remain pending.

**Verification** 30 PostgreSQL integration tests passed, including an S07 schema round trip with an existing appointment and all three reservations, occupied printer uniqueness, the failed-attempt replacement workflow, and invalid transition handling. The 13 existing Chromium scenarios and the new production scenario passed in separate runs. Frontend lint, formatting, type check, production build and 10 Vitest tests passed. Hosted CI and tablet layouts remain unverified.

## S09 — P1 coordinated scheduling and risk

The production timeline displays clinical bookings, planned and actual printer intervals, staff touch tasks, and station use. The queue plan accepts an optional unload start after print completion and keeps the printer reserved through unload. The timeline uses the earlier of the applicable due time and linked visit start, and displays predicted and actual readiness. Production changes do not update the visit.

| Gate | Result | Evidence |
| --- | --- | --- |
| B01 | PASS locally | PostgreSQL rejected a second overlapping printer plan, and a failed attempt continued to prevent physical setup of its replacement until release. |
| B02 | PASS locally | A clinical booking prevented immediate unload. A later unload passed, the printer stayed reserved across the wait, and the finishing station was reserved separately. |
| B03 | PASS locally | The timeline reported predicted readiness after the deadline. The linked visit start and version matched before and after. |

Verification covered 30 PostgreSQL tests, 14 Chromium scenarios, 10 Vitest tests, frontend lint, formatting, and the production build. Hosted CI and tablet layouts have not been verified. P2 requires David’s approval.

## S10 — P2 deterministic optimizer

The **Production → Recommendations** view compares slots for queued, input-ready attempts across a seven-day horizon. The optimizer orders by deadline, checks setup starts every five minutes, and compares feasible plans by lateness, printer wait, readiness, and stable IDs. It accounts for booked staff, printer and station time, and adds each selected plan to the working snapshot before evaluating the next job. It stops after five seconds and explains jobs left unresolved. Physically occupied printers stay out of recommendations until released.

Proposals are bound to the generating staff member and expire after ten minutes. A repeatable-read snapshot captures the planning revision. Apply locks that revision before resource locks and uses the same validation and reservation writes as manual scheduling. Any stale or failed assignment rolls back the batch. The prototype serializes planning writes through the singleton revision, and proposals are held in memory for the current process.

| Gate | Result | Evidence |
| --- | --- | --- |
| C01 | PASS locally | Deterministic fixture produced the same order and assignments with reordered inputs. It checked deadlines, qualifications, reserved printer occupation, and delayed unload and finishing. Chromium verified explicit approval and scheduling. |
| C02 | PASS locally | A staff exception invalidated the original proposal and changed the regenerated plan. A forced second-job conflict rolled back the first assignment and all reservations. Two concurrent approvals produced one committed batch and one stale response. |

Verification covered 32 backend tests, including 31 PostgreSQL integration tests and one pure optimizer test, 15 Chromium scenarios, 10 Vitest tests, frontend lint, formatting, and production build. Hosted CI and tablet layouts remain unverified.

## S11 — Release candidate verification

Selected S10 with the full P0, P1, and P2 scope. S11 updated release documentation, normalized the new migration source encoding, and made the shared-database Chromium suite run serially so background test writes cannot invalidate another scenario’s optimizer proposal.

| Check | Evidence |
| --- | --- |
| Clean startup and persistence | Started a fresh disposable Compose stack from the packaged source tree and verified all four demo accounts and readiness. After creating a synthetic patient, stopped and recreated the stack with the same named volumes. Database fingerprints matched across 13 domain and scheduling tables. The original staff session and newly registered patient remained accessible after migration and reseed. |
| Walkthrough | Chromium covered registration, booking, check-in, charting, accepted treatment, signed SOAP and addenda, posted charges, payment and checkout, dashboard reporting, production planning, and explicit optimizer approval. The PostgreSQL manufacturing scenarios covered delayed unload and delivery risk. |
| Backend | Locked restore, full formatting verification, warning-free Release build, and 32 backend tests passed from the clean source tree. |
| Frontend | Locked install, lint, formatting, 10 Vitest cases, type check, and production build passed. All 15 Chromium scenarios passed from the clean tree. |
| Source handoff | The ZIP contains application source, lockfiles, migrations, tests, workflow configuration, and documentation. It excludes local data and keys, installed dependencies, build and test outputs, unrelated experiments, and unpublished planning files. |

Hosted CI and tablet layouts remain unverified. The two S07 availability-finder issues remain documented in the README. The archive is prepared for local handoff.

## S12 — Bug fixes and Production UI polish

**Status** Complete locally on `sprint/s12-polish-fixes`. No schema change, no new endpoints, no booking rule change.

| Item | Change |
| --- | --- |
| Finder window bug | Busy time now covers every date the search visits, so a suggestion on the last day can no longer land on booked time. |
| Stale suggestions | Changing the patient, type, duration, provider or operatory marks the old results stale and asks for a new search. |
| Production page | Visible tab state, card styling, button widths, spacing, no focus loss while saving, a self-clearing success notice, and a link from unresolved jobs to the Queue. |
| Production timeline | Working-day axis (08:00–18:00), idle staff collapsed to one line, narrower date control. |
| Polish | One shared content width, compact weekly-hours rows, and completed visits no longer look like closed time on the calendar. |

**Verification** Frontend checks, 10 Vitest cases, `dotnet format`, 32 backend tests and 15 Chromium scenarios all passed locally. The Production queue and timeline were checked by eye in the browser.

**Known limits** No new automated test covers the finder's last-day window. Tablet and phone layouts after these changes and hosted CI were not run. The weekly-hours editor still uses a day dropdown per row, because it supports split shifts.

## S13–S15 — One-form appliance ordering

**Status** Complete locally on `sprint/s13-appliance-ordering`. Adds one migration (`AddApplianceOrdering`).

| Sprint | Change |
| --- | --- |
| S13 | Appliance profiles, seeded catalog and SprintRay-style synthetic equipment, scan upload, read-only plan preview. |
| S14 | Atomic confirm (production and fitting in one transaction), `BookingService` joins an ambient transaction, one-form order UI, Chromium flow. |
| S15 | Today's work list, one-click Reprint, order status tracker, Settings → Appliances, manual production forms marked Advanced. |

**Verification** 41 backend tests, 10 Vitest cases, lint, format, type check, build and 16 Chromium scenarios passed locally. See `AGENT_HANDOFF.md` for the one earlier backend flake and what was not checked.

## S16–S18 — Production board

**Status** Complete locally on `sprint/s16-production-board`. No schema change.

| Sprint | Change |
| --- | --- |
| S16 | Read-only board endpoint with office-word stages, computed progress and printer calendar blocks. |
| S17 | New Production page: chips, printer calendar (day and week), case list, case drawer. Timeline and Recommendations tabs removed. |
| S18 | One **Schedule waiting cases** button with a plain preview, and optional showcase demo data (27 patients, every stage). |

**Verification** 48 backend tests, 12 Vitest cases, lint, format, type check, build and 16 Chromium scenarios passed locally. The board was checked by eye on a Docker demo with the showcase data.

## S19–S24 — The SprintRay layer (simulated telemetry, resin, notifications, Kanban, economics)

**Status** Complete locally on `sprint/s19-telemetry-and-materials`. Adds four migrations (`AddMaterialsAndTelemetry`, `AddNotifications`, `AddDesignStatus`, `AddCostSettings`).

| Sprint | Change |
| --- | --- |
| S19 | Resin types, bottles and printer tanks; simulated printer telemetry (progress, resin use, finished or failed prints, low-resin and expiry warnings) with speed and pause controls; Materials tab with refill and replace-vat. |
| S20 | Per-person notifications with a bell and pop-up, routed by role. Optional ntfy and Resend channels, off by default, never carrying patient names. |
| S21 | Case Kanban (drag a card or press its button) beside the calendar, with the list kept behind a toggle; make-believe design and approval stage for surgical guides, chairside crowns and dentures. |
| S22 | Unit economics: per-case cost against a lab, payback chart, editable assumptions, and a month of demo history. |
| S23 | The optimizer knows tank level, bottle expiry and resin swaps (+15 minutes), and prefers batching the same resin. |
| S24 | Optional real push channels only. The booking-time capacity check was not built. |
| S25 | Honest buttons: one readiness check (`JobReadiness`) decides whether a step can run now, and the board shows a button only then, otherwise the reason. A contract test posts every offered step and every withheld step. Clearing a printer needs a finished print. |
| S26 | Always-on planner (`ScheduleFlow`): plans waiting and not-yet-started jobs again from now, most urgent delivery first, every minute and after a printer clears, a print fails or an order is confirmed. Never makes a job later against its deadline; changes are logged (`schedule_change`) and the setup operator is told. "Fill idle printers now" runs it on demand. |

**Verification** 73 backend tests, 17 Vitest cases, lint, format, type check, build and 19 Chromium scenarios passed locally.

**Known limits** The drawer does not show a per-case cost breakdown (the Economics tab does). Telemetry is simulated, not read from a device. Real ntfy and Resend delivery was not exercised (it needs the operator's own topic or key). Hosted CI and phone layouts were not run. The booking-time capacity check was not built.

## S27 — 3D scan and chairside case presentation

**Status** Complete locally on `sprint/s27-chairside-3d`. Adds one migration (`AddChairsidePresentation`).

| Area | Change |
| --- | --- |
| 3D scan | A **3D scan** tab in the patient workspace shows the patient's STL, PLY or OBJ scan with three.js (lazy-loaded). The doctor presses **Mark finding**, clicks the tooth surface, picks the tooth number, condition and surfaces, and can propose a treatment in the same step. Pins sit on the mesh, follow amended findings, and fly the camera to the tooth. |
| Options | For each treatment the system builds the choices: printed here (ready and fitting times from the real order planner), outside lab, done in the office, or not now. |
| Money | Practice fee, a labelled **Demo benefits** estimate (deductible, coverage by category, annual maximum) and in-house payment splits of 3, 6 or 12 months, all plain tested code. |
| Presentation | The doctor reviews and edits the wording, then opens a full-screen patient view with the scan turning to each pin, option cards and a signature pad. **Accept and book** orders and schedules the print, books the fitting visit and accepts the treatment in one step. |
| Agent | Wording comes from a fixed template by default. With `PMS_AGENT=anthropic` and a key, Claude writes it through the Anthropic C# SDK's tool runner using read-only tools that see no names or ids. A guard rejects any price, percentage or time the system did not compute, and the template is used instead. Every run is recorded with its steps and token counts. |

**Verification** 89 backend tests (including the real SDK tool loop against a local fake of the Messages API), 25 Vitest cases, lint, format, type check, build and 20 Chromium scenarios passed locally. three.js is only in the viewer's lazy chunk.

**Known limits** No real intraoral scans are in the repository; the Chromium scenario uses a generated cube. Large scans (20 to 50 MB) and tablet touch were not tried. The payment plan is recorded on the presentation, not posted to the ledger. The live Claude path was not run against the real API (no key yet).

## S28 — One chart, two views

**Status** Complete locally on `sprint/s28-one-chart`. Adds one migration (`ChartFlagsAndPrimaryTeeth`). First sprint of the plan in `docs/PMS_GAP_ANALYSIS.md`.

| Area | Change |
| --- | --- |
| One Chart tab | The **Dental chart** and **3D scan** tabs are now one **Chart** tab: the odontogram on top, the patient's scan and the selected tooth side by side. Front desk staff still see the scan only, as **3D scan**. |
| Shared selection | Choosing a tooth on the odontogram highlights it on the scan and turns the camera to it. Clicking a tooth on a labelled scan selects it on the odontogram. Teeth with a current note or finding are tinted on the scan in the condition's colour. |
| One form | `ToothNoteForm` writes every new note and every amendment, from either view: note first, then an optional condition flag, surfaces and proposed treatment, or resolve. A new note on a labelled scan is pinned where the doctor clicked or, with no click, on top of the tooth. On an unlabelled scan the odontogram chooses the tooth and a click places the pin; a note can also stay on the chart only. |
| Conditions | Ten conditions: decay, fracture, wear, watch, existing restoration, crown, root canal, implant, sealant, missing. Crown, missing, implant and root canal take no surfaces. **Settings → Chart** lets the administrator choose which show as quick flags and in what order. |
| Primary teeth | Letters A to T (stored as 101 to 120) in the chart, findings, treatments, completions and scan pins, with a Permanent, Mixed or Primary switch that defaults by age. Tooth fields accept `19` or `K`. Teeth3DS primary-tooth labels map to the letters. |

**Verification** 114 backend tests, 31 Vitest cases, lint, format, type check and build passed locally. The chart-treatment and chairside-presentation Chromium scenarios passed against the rebuilt demo. Checked by eye on Owen Takahashi's labelled lower scan: tooth 19 chosen on the chart turned the scan to it, a wear note saved with no click was pinned on top of the tooth and tinted, and a click on tooth 20 on the scan selected it on the chart.

**Known limits** The full Chromium suite was not rerun (only the two scenarios that touch the chart; `completion-ledger.spec.ts` was edited for the tab name but not run). Tooth tints are subtle in the whole-arch view and clear up close. "Show the whole scan" clears the focused pin but does not reset the camera (unchanged from S27). No real scan in the demo has primary teeth, so primary teeth on a scan were checked only by the FDI mapping tests.

## S29 — Procedure codes and fee schedules

**Status** Complete locally on `sprint/s29-cdt-fees`. Adds one migration (`CdtCodesAndFeeSchedules`), which re-codes existing demo procedures to CDT and backfills the new code columns.

| Area | Change |
| --- | --- |
| CDT catalog | Every demo procedure has a real CDT code except the appliance delivery visit (`FIT`) and the indirect bonding tray (`IBT`), which have none. The catalog rejects codes that look like CDT but are not (such as `D12`). |
| Exact codes | Composite and amalgam codes follow the tooth and surface count. The chosen code is stored on each treatment item and completed procedure, shown in the treatment list, and starts the ledger charge description. |
| Fee schedules | **Settings → Fee schedules** edits named schedules with a fee per procedure (blank keeps the office fee). Front desk and administrators choose a patient's schedule on the patient overview. Proposals, completions, the note form and the chairside presentation all quote the patient's fee. Two showcase patients are on the demo in-network schedule. |
| Suggestions | Flagging a condition on a tooth note lists the usual procedures with the exact code, the patient's fee and the reason, so proposing treatment is one tap. Decay on the occlusal surface of tooth 19 suggests D2391 first. |

## S30 — Insurance data model

**Status** Complete locally on `sprint/s30-insurance`. Adds one migration (`InsuranceCoverage`), which carries the old demo benefits over and drops their table.

| Area | Change |
| --- | --- |
| Carriers and plans | **Settings → Insurance** edits carriers (name, payer ID, phone) and plans (group number, annual maximum, deductible, coverage by category, contracted fee schedule, frequency limits such as two cleanings per 12 months). |
| Patient coverage | The patient overview has an **Insurance** section with primary and secondary cards: member ID, subscriber, maximum and deductible left, coverage and limits. Front desk can add, edit, replace or end coverage. The old free-text insurance fields are gone from the patient form. |
| Estimates | The treatment plan shows insurance and patient estimates per item and in total, including secondary payments and frequency-limit exclusions. The chairside presentation uses the same estimates. |
| Fees | A primary plan's contracted fee schedule sets the patient's fees unless the patient has their own schedule. |
| Demo data | Three made-up carriers and plans. Most patients have primary coverage, some also have a spouse's plan as secondary, and a few have none. |

## S31 — Families and a complete ledger

**Status** Complete locally on `sprint/s31-family-ledger`. Adds one migration (`FamiliesAndPaymentPlans`).

| Area | Change |
| --- | --- |
| Families | A patient can name a guarantor, another patient who pays for them. The Billing tab shows the family account: members, what each owes, and a link to each member. One level only: a guarantor pays for themselves. |
| Balance split | Each procedure charge records what insurance was expected to pay when it was completed. The balance splits into insurance expected and patient owes; an insurance payment (new payment method) lowers what insurance still owes. |
| Aging | The patient's share is aged 0–30, 31–60, 61–90 and over 90 days, oldest charges paid first. The admin dashboard shows receivables by age and the accounts most overdue. |
| Payment plans | A monthly plan chosen in the chairside presentation becomes a payment plan with installments. Front desk can also start or cancel one. Payments made after a plan starts are applied to its installments in order, and late ones show as overdue. |
| Statements | **Print statement** opens a family statement (amount due, 90 days of activity, installments due, aging, each member's share), printed or saved as PDF with the browser. |
| Demo data | Owen Takahashi's family (two dependants) with older balances and a plan with an overdue installment, and a child on Jordan Ellison's account. |

## S32 — Recall and checkout

**Status** Complete locally on `sprint/s32-recall-checkout`. Adds one migration (`RecallAndExamBlocks`).

| Area | Change |
| --- | --- |
| Recall types | Cleaning and exam (6 months), periodontal maintenance (3), bitewings (12) and full-mouth X-rays (60), each with the procedure codes that count and the visit type to book. Administrators can add and edit them through the API. |
| Due dates | Completing any of a recall's codes sets the patient's next due date one interval later. Staff can change a due date, add a note or pause a recall on the patient overview. |
| Recall list | A new **Recall** page lists who is overdue or due within 14 to 90 days, with phone, last visit and a **Book visit** link that opens the schedule with the patient and visit type ready. Patients with a visit booked drop off unless "Show booked" is on. |
| Doctor exam block | A visit can hold a second provider for an exam a set number of minutes in. The doctor is reserved only for those minutes, so they can see other patients during the rest of the hygiene visit. |
| One-screen checkout | From a visit, **Checkout** shows today's procedures with fees, insurance estimates and the patient share; collects a payment; offers open times for the next cleaning around its due date to book in one click; lists treatment still to do; prints a visit summary; and finishes checkout. |
| Demo data | Recall due dates spread from two months overdue to five months out, and bitewings for every third patient. |

## S33 — Roles, audit and sign-in security

**Status** Complete locally on `sprint/s33-roles-audit-mfa`. Adds one migration (`AuditLog`).

| Area | Change |
| --- | --- |
| Roles | Four new roles: office manager, billing, hygienist and dental assistant, alongside administrator, front desk and dentist. Demo accounts `manager`, `billing`, `hygienist` and `assistant` use the same demo password. |
| Permission matrix | Seven permissions (practice settings, clinical records, patient details, schedule, payments, reports, audit), each granted to a set of roles in one table on the server. The session tells the client which permissions the person holds, and the navigation and patient tabs follow them. |
| Clinical access | Hygienists count as treating providers like dentists. Assistants can read the chart and notes but not write them. Writing still needs a provider designation. |
| Audit log | Every change, and every time a patient's record is opened, is recorded with who, when, what and the result. A new **Audit log** page (administrators and office managers) filters by patient, action and day. Entries cannot be edited or deleted. |
| Authenticator sign-in | **Your account** (click your name) turns on an authenticator app with a setup key or link. Signing in then needs the six-digit code, or one of eight one-time recovery codes. |

## S34 — My day, patient summary and the command bar

**Status** Complete locally on `sprint/s34-my-day`. No migration.

| Area | Change |
| --- | --- |
| My day | Signing in now lands on **My day**: a greeting, today's visits (a dentist or hygienist sees only their own, including exams in a hygiene visit) and a **Needs you** list. Tasks come from the data: patients waiting in the chair, unsigned notes, designs to approve, failed prints, visits ready to check out and overdue recalls. It refreshes every minute. |
| Patient summary | One line under every patient's name: age, alerts (text only for clinical staff), next visit, recall status, insurance, what they owe (only for staff who take payments) and open treatment with cases in production. |
| Command bar | ⌘K or Ctrl+K anywhere opens a search for patients by name or number and for pages, filtered by the person's permissions. Arrow keys and Enter to go. |
| Tablet | Under 1,100 px wide the navigation scrolls, My day stacks into one column and touch targets are at least 44 px tall. |

## S35 — Patient messaging

**Status** Complete locally on `sprint/s35-messaging`. Adds one migration (`PatientMessaging`).

| Area | Change |
| --- | --- |
| Messages page | One inbox of patient conversations, newest and unread first, and a **Not confirmed** list of visits in the next two days. Each thread shows the patient's next visit and whether it is confirmed, and staff can text from it. |
| Reminders | Every ten minutes (and on **Send due reminders now**), each patient with a visit in the next two days who has not had a reminder gets a text, or an email if they only agreed to email. |
| Replies | **C** (or YES) confirms the visit and sends a thank-you. **STOP** opts the patient out of texts, and only **START** from the patient turns them back on. Anything else waits in the inbox and notifies the front desk. |
| Confirmation | Confirmed visits show a ✓ on the calendar and in the visit details. Moving a visit clears its confirmation. Staff can mark a visit confirmed by phone. |
| Consent | Per patient: agreed to texts, agreed to email, when they opted out and how it was recorded. Nothing is sent without consent, and staff cannot override a STOP. |
| My day | The front desk sees patients waiting for a reply and visits not yet confirmed. |
| Simulated sender | Nothing leaves the app. A **Simulate reply** box on each thread plays the patient for the demo. |

## S36 — Intake and the visit phone page

**Status** Complete locally on `sprint/s36-intake`. Adds one migration (`VisitLinksAndIntake`).

| Area | Change |
| --- | --- |
| Visit page | **Text the visit page** in a visit's details makes a private link for that visit and texts it, within the patient's consent. On their phone, with no account, the patient sees the visit, can confirm it, fill in intake, and see their treatment plan and balance. |
| Intake | Contact changes, allergies, medicines and conditions, a note, text consent and a typed signature. Sending again replaces an unreviewed form. |
| Review | The form appears on the patient's page and in My day. Anyone can accept contact changes; only a dentist or hygienist can accept health history items, which then enter the record under their name. Items already on record are marked and skipped. |
| Safety | Links store only a hash, expire two days after the visit, can be revoked, and every unknown, expired or revoked link gives the same answer. The page is rate-limited to 60 requests a minute per address and shows the first name only. |

## S37 — Claims and eligibility

**Status** Complete locally on `sprint/s37-claims`. Adds one migration (`InsuranceClaims`).

| Area | Change |
| --- | --- |
| Claims queue themselves | Completing an insured procedure creates a draft claim to the patient's primary plan, one per patient per day of service. A nightly pass and the Claims page pick up anything missed. |
| Scrub check | Before sending: blocking problems (coverage ended, missing member ID, tooth number or surfaces, no CDT code) and warnings (a crown with no X-ray attached, no payment expected). Claims with blocking problems cannot be sent. |
| Sending | **Send ready** sends every clean draft as one batch; each claim can also be sent on its own, voided, or given an attachment note. |
| Payments | **Check for payments** reads remittances. A claim paid exactly as estimated is posted and closed automatically. Anything else goes to **To review** with the payer's note per line; accepting it posts the payment. |
| Shortfalls | When insurance pays less, the difference moves to the patient's balance, or to a secondary claim queued automatically when the patient has a second plan. The posted charge never changes; the settled amount is stored beside it. |
| Predeterminations | `POST /patients/{id}/predeterminations` sends planned treatment for approval (API only for now). |
| Eligibility | Every coverage of every patient with a visit in the next two days is checked every few hours and on demand. Only problems are shown, on the Claims page and in My day. |
| Roles | Claims are for administrators, office managers, front desk and billing. Billing's My day shows claims to send and payments to review. |
| Simulated clearinghouse | Nothing is sent. Fixed rules show every path: a member ID ending in 0 is not found; a crown with no X-ray is denied; lines of $1,000 or more are paid at 90%. |

## S38 — Card payments

**Status** Complete locally on `sprint/s38-payments`. Adds one migration (`CardPayments`).

| Area | Change |
| --- | --- |
| At the desk | **Card or pay link** on the patient's ledger: enter an amount, then the card. An approved card posts a Card payment to the ledger in the same save. A double click or a retried request never charges twice. |
| Text to pay | The same panel texts the patient a link (consent rules from S35 apply). The link opens a phone page with the amount and a card form, works once, and expires after 14 days. |
| Visit page | The visit page from S36 now lets the patient pay what they owe. The amount is worked out by the server, never sent by the phone. |
| What is kept | Only the card brand, last four digits, processor reference and outcome. The full number and security code are never stored or logged (a test checks this). |
| Simulated processor | No card is charged. Every well-formed card is approved, except 4000 0000 0000 0002 (declined) and 4000 0000 0000 9995 (insufficient funds). Card number, expiry and security code are checked first. |
| Not done | Third-party patient financing is left out: it means a lending partner, so it is on the approval list with a real payment test account. |

## S39 perio charting

- Perio tab on the patient: history of exams with 4 mm+ and 5 mm+ site counts and bleeding percentage; a keyboard-driven chart with six sites per tooth, bleeding, suppuration, recession, mobility and furcation; autosave; finalize.
- Comparison with the last finalized exam per site and in the summary. Demo: Owen Takahashi and Jordan Ellison have an exam from six months ago.
- Checks: 165/165 backend tests, 21/21 browser tests on a fresh demo, client typecheck, lint and 35 unit tests.

## S39b X-rays and photos

- X-rays tab on the patient: full-mouth series, image list, upload with type, teeth and date. Viewer with brightness, contrast, invert, zoom, pinned notes and a ruler in millimetres.
- Chart: the selected tooth lists its X-rays, and a note can be started from an image, marked "from an X-ray".
- Checks: image and chart backend tests (8/8), 22/22 browser tests on a fresh demo, client typecheck, lint and 38 unit tests.

## S40 pre-filled notes

- Fill from visit on the visit note: a template plus what the visit recorded, ready to edit and sign. Note templates in Settings, one seeded per demo appointment type.
- Checks: note draft and visit note tests, the full backend suite, 22/22 browser tests on a fresh demo (the visit note test now uses Fill from visit), client typecheck, lint and 39 unit tests.

## S41 outside labs, reports and close the day

- Outside labs (Settings → Outside labs) and lab cases (Production → Outside labs): to send, at the lab, back, delivered, with the due date from each lab's turnaround in working days. Cases that are overdue, not sent, or due back too close to the fitting are flagged, and also appear on the production board's data. Choosing the outside lab in a case presentation creates the lab case.
- Close the day (Billing → Close the day): the day's production, collections by method, adjustments and visits seen, then only what needs someone: visits not checked out or never marked, unsigned or missing notes, claims not sent; and for tomorrow, unconfirmed visits, declined cards and lab work at risk. Closing with open items needs a note, and each day closes once.
- Follow-up lists (Billing → Reports): accepted treatment not booked, patient balances over 90 days, claims unanswered for 30 days, no-shows not rebooked, unsigned notes and lab cases at risk. Each number opens the patients behind it with a button for the next step.
- Scans are stored gzip-compressed when that saves at least 10%, and sent compressed to browsers that accept it.
- Checks: the full backend suite (176/176), 23/23 browser tests, client typecheck, lint and 41 unit tests.

## X-rays tied to the chart and 3D scan

- Demo X-rays are real: ten DenPAR periapicals each for Owen Takahashi and Jordan Ellison, tagged with the teeth they show (CC BY 4.0, credited in each image's notes and in `scan-library/README.md`).
- The full-mouth series now shows every film the way dentists mount them: upper periapicals from the patient's right to left, bitewings, then lower periapicals.
- One tooth note, three places: in the X-ray viewer, Tooth note pins a chart note on the spot you click. It shows on the film, on the chart, and with the tooth on the 3D scan. Added from the chart's tooth panel, it's also pinned on the 3D scan. The viewer lists every chart note on the film's teeth.
- Tooth buttons on each X-ray open that tooth on the chart and 3D scan. Staff who can't read the chart (hygienists, assistants) see the selected tooth's X-rays beside the 3D scan.
- Checks: chart, image, note draft, showcase and presentation backend tests (51/51), 24/24 browser tests (a new one adds a tooth note on an X-ray and finds it on the chart), client typecheck, lint and 42 unit tests.


## S42 Scan inbox

- **Receiving scans:** a simulated ScanOS scanner sends scans with the name and birth date typed on the scanner (`POST /scan-inbox/scanos`). A resend under the same scan id is the same scan.
- **Filed automatically** when the name and birth date match exactly, only one patient fits, and the file isn't a copy. The scan is linked to the patient's visit nearest the scan time.
- **Waiting for a person**, with a plain reason, in these cases: a typo, more than one possible patient, no birth date, a birth date that doesn't match, or a duplicate file. The **Scan inbox** page shows the reason, the top three suggested patients with their visit, a 3D preview, and buttons to file to a suggestion, file to another patient, or discard.
- **Record:** the last two weeks of filed and discarded scans, showing "automatically" or who filed them. The sidebar has a badge counting waiting scans.
- **Demo:** four scans are seeded (one auto-filed, three waiting). Administrators have a **Simulate a scan** button.
- **Checks:** `ScanInboxTests` (the matcher, plus the receive, auto-file, duplicate, file and discard flow), demo and scan tests (10/10); client typecheck, lint and 42 unit tests; the `scan-inbox.spec.ts` browser test.

## S43 Design orders

- **Design services:** every design comes from AI Studio (in the office), SprintRay AI (cloud) or Signature Design (SprintRay designers). Each has a simulated turnaround and an illustrative fee per unit.
- **Revisions:** each design is a numbered revision, recording who ordered it, the service, the instructions, the fee, and its result: being designed, ready, approved, sent back, or replaced.
- **Sending back:** a design can be sent back with a written change request. That creates the next revision, and its finished description says what changed.
- **Approval:**
  - It belongs to one revision. If a newer revision has arrived since the dentist looked, approving the older one is refused.
  - Ordering a new design or switching service replaces the earlier revision and withdraws any approval.
  - Once printing has started the design can't change; that needs a reprint.
- **Production board:** a card's design button now opens the case to review the design, instead of approving it unseen.
- **Demo:** the showcase crown (tooth 30) starts with a SprintRay AI design ready for review. The demo "design ready" trigger now finishes every design in progress.
- **Checks:**
  - backend: production, printer, showcase, demo and planner tests, 48 of 48, including a new design order test;
  - client: typecheck, lint and 42 unit tests;
  - browser: the full suite on a fresh demo, 26 of 26, including the new `design-orders.spec.ts`.

## S44 Tooth chart redesign

- **Realistic teeth (replaces the first hand-drawn version):** each tooth is a picture rendered from Open Dental's tooth models (via OpenPMS Dental, AGPL v3), shown from the cheek side with its roots and from the biting surface, as in Open Dental and Dentrix. Upper teeth point their roots up, lower teeth down, with the biting views between the arches. Baby teeth have their own models. The pictures and the tool that renders them are in `src/client/public/teeth/` (with `NOTICE.md`) and `tools/tooth-chart/`.
- **Colour on the right surface:** each tooth also has a mask per surface (mesial, distal, facial, lingual, biting) and for the crown, so a filling or decay is coloured exactly on the surfaces charted, keeping the tooth's shading. Root canal lines follow the original chart's canal paths.
- **What's drawn on the tooth:**
  - fillings and decay on their surfaces, in both views;
  - crowns covering the crown;
  - root canals as lines down each root;
  - implants as the rendered implant with a crown;
  - missing teeth as a faint outline, and planned extractions crossed in red;
  - fractures as a zigzag, and wear as a line across the cusps;
  - watch and note markers.
- **Colours:** orange for problems, blue for existing work (including completed procedures), and red hatching for planned treatment. Planned work is drawn from its CDT code, or its name as a fallback. Decay stays visible on top of a planned crown. A legend sits under the chart.
- **Unchanged:** tooth buttons, their accessible names, selection, the side panel and the dentition switch work as before.
- **Demo:** Owen Takahashi and Jordan Ellison have a fully charted mouth that matches their scans and X-rays (`ChartDemoSeed.cs`).
- **Checks:**
  - backend: chart, clinical, demo, showcase and note-draft tests, 47 of 47;
  - client: typecheck, lint and 46 unit tests, including the new `tooth-drawing.test.ts`;
  - browser: the chart, X-ray, perio and presentation tests, 5 of 5;
  - checked by eye on the demo.

## S45 Agents

- **Disruption agent:** for each failed print in the last week with treatment still accepted, it previews a reprint with the production optimizer. If the reprint is ready at least 30 minutes before the fitting, the plan is just the reprint. If not, it offers the nearest fittings after the reprint (same provider) with a text to the patient, and a "keep the fitting" option. If no printer can take it, it suggests the outside lab. Provider, office manager and admin get a notification.
- **Scheduling agent:** reads each patient text that isn't C, STOP or START. Reschedule requests get up to three openings that match the days and times asked for (or the nearest ones, said plainly), never before the patient's appliance is ready. Cancellations offer the cancel plus the nearest opening instead. Running late offers to keep the visit, or a later time today when 15 minutes or more.
- **Screens:** suggestion cards on Messages (after the patient's text), Production (above the board) and Today (Needs you). Each shows who drafted it, the patient's words, the reason, the options and the editable reply, with Apply and Dismiss.
- **Demo:** a text from Theo Brooks asking for Tuesday afternoon, and Owen Takahashi's failed crown print, each with a suggestion at start-up. The demo strip's **Fail a print** and Messages' **Simulate reply** make new ones live.
- **Checks:**
  - backend: 28 new agent tests (text reading, reply check, model fallback with a fake model, message-to-applied-change, stale and permission checks, failed print before and after the fitting);
  - client: typecheck, lint and 47 unit tests;
  - browser: `agents.spec.ts`, 2 of 2 on a fresh demo.
