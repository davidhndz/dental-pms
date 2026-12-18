# Dental PMS — 72-Hour Implementation Plan

**Version:** 1.1  
**Status:** Proposed execution baseline; implementation is not authorized by this document.  
**Governing documents:** DENTAL_PMS_LEAN_REQUIREMENTS.md (SRS), DENTAL_PMS_SAD.md (SAD), DENTAL_PMS_CODING_STANDARDS.md  
**Goal:** Deliver a working general dental PMS, then extend it into coordinated dental manufacturing and resource optimization if the core is complete and usage permits.

## 1. Execution principles

- The SRS defines what to build; the SAD fixes technical implementation choices; the coding standards govern source quality. This plan defines order, checkpoints, and verification. Do not silently override either specification.
- **Quality determines completion, not elapsed time.** All task, sprint and milestone estimates are rough planning forecasts; they are not minimum durations, quotas to consume, or individual task deadlines. Complete work as efficiently as possible without sacrificing correctness, readability, testing or maintainability.
- Implement vertical slices: database migration, business logic, API, user interface, and focused tests for each feature before moving on.
- Do not begin P1 until all P0 gates A01–A10 pass and the user approves proceeding. Do not begin P2 until B01–B03 pass and the user approves proceeding.
- Treat 72 hours as elapsed challenge time, not 72 hours of agent runtime. Human rest, review, quota recovery, setup, debugging, and submission all consume elapsed time.
- All records are synthetic; no actual printer integration, payment processing, insurance claims, external AI service or real patient data.
- Implement only authorized sprints. This document is planning, not permission to create project files or execute the build now.

## 2. Time and usage budget

### 2.1 Timeboxed autonomous sprints

Start the clock at H0 when the user explicitly approves implementation. The table is an indicative schedule relative to that start, not a fixed timetable or a promise of continuous execution. A four-hour window is a default maximum period of autonomous work before a review, including verification and documentation; it is not the expected duration of every sprint. If tasks are complete and verified earlier, report and checkpoint immediately. With user approval and sufficient usage headroom, start the next sprint early rather than waiting for its listed hour. If tasks need more time, preserve a coherent checkpoint, explain remaining work, revise the forecast and obtain approval for a continuation. At roughly 3.5 hours of an uninterrupted four-hour sprint, stop expanding scope and prepare the checkpoint. The gaps are review, break and quota-check windows, not mandatory waits or automatic allowance resets.

| Day | Sprint | Elapsed window | Focus | Maximum work window |
|---|---|---|---|---:|
| 1 | S01 | H0–4 | Foundation and auth | 4 h |
| 1 | S02 | H5–9 | Practice and patient workspace | 4 h |
| 1 | S03 | H10–14 | Reservation-backed appointments and visit flow | 4 h |
| 1 | — | H14–24 | Review, rest, contingency, allowance check | — |
| 2 | S04 | H24–28 | Chart and treatment planning | 4 h |
| 2 | S05 | H29–33 | Procedure completion and billing | 4 h |
| 2 | S06 | H34–38 | Clinical notes and dashboard | 4 h |
| 2 | S07 | H39–43 | P0 verification and demonstration | 4 h |
| 2 | — | H43–48 | Review, rest, contingency, P1 decision | — |
| 3 | S08 | H48–52 | P1 manufacturing model and job lifecycle | 4 h |
| 3 | S09 | H53–57 | P1 coordinated production scheduling and timeline | 4 h |
| 3 | S10 | H58–62 | P2 deterministic recommendations | 4 h |
| 3 | S11 | H63–67 | Regression, packaging, handoff | 4 h |
| 3 | — | H67–72 | Protected final submission buffer | — |

The illustrative schedule allocates up to 44 hours to sprint windows and 28 hours to review, rest, delays and final contingency. Actual work may take substantially less or more time; no task has a prescribed minimum duration. Reforecast the plan at every checkpoint based on demonstrated progress, remaining dependencies, actual usage and time left. Carry time saved forward to authorized work or retain it as contingency. Do not add unrequested features, redundant tests, unnecessary polish or extra tool calls simply to fill a window. Do not rush, omit tests or lower quality to meet an estimate. Start the next sprint only after user approval and when allowances permit. Preserve the 72-hour deadline, mandatory phase gates and final submission buffer.

**Indicative milestones (reforecast at checkpoints; earlier delivery is encouraged):** H14 administrative workflow; H43 complete P0; H57 P1 if approved; H62 P2 if approved; H67 candidate release; H72 submission deadline.

### 2.2 Usage conservation policy

The plan does not assume a particular subscription allowance, token count, reset cadence or number of guaranteed calls. Five-hour, daily and weekly limits may be independently enforced; available telemetry depends on the platform and account. The user checks the actual usage display when accessible. An agent without access to reliable quota telemetry must mark values unknown, request a usage check at checkpoints and avoid claiming an allowance or reset time.

At H0 capture the user's observed remaining allowance and next reset for each available window. Before each sprint, record:

- Challenge hours remaining.
- Five-hour window: remaining usage and displayed reset time.
- Daily window: remaining usage and displayed reset time.
- Weekly window: remaining usage and displayed reset time.
- Any model-specific quota or warning and the user's requested model.

Do not assume daily or weekly headroom because a short window reset. Do not assume a fixed one-hour break resets a rolling window. Never attempt to bypass service limits by opening extra accounts, parallel sessions, or agents.

Reserve the following shares of the **observed initial weekly remaining allowance** for this challenge, as planning targets, not platform guarantees. Apply the same prioritization to constrained daily windows:

| Allocation | Target |
|---|---:|
| P0 delivery and core acceptance | 65% |
| P1 printing extension | 15% |
| P2 optimization | 5% |
| Release, debugging and final verification reserve | 15% |

Do not spend the protected final reserve on new features. If quota is already low, reallocate P1/P2 toward P0 and release rather than trying to reach every phase. Percentages are adjustable only with user approval and verified headroom; actual quotas may not expose percentages.

When a visible allowance percentage is available, apply these operational guardrails independently to each window:

| Remaining headroom | Action |
|---|---|
| Above 30% | Continue only current authorized sprint; use focused calls and prepare checkpoint |
| 15–30% | Stop starting new tasks; finish one coherent task, test, checkpoint and ask user to review limits |
| At or below 15% | Preserve a resumable state; no new implementation; stop until user confirms recovery or scope change |
| Unknown | Use one bounded vertical slice, check in before next sprint; stop early if warnings/errors indicate pressure |

Percentages are percentages of the relevant limit as displayed, not token estimates. The most restrictive observed window governs. If a reset occurs, confirm it from the actual meter. Do not repeatedly issue failed requests when rate-limited.

### 2.3 Efficient agent workflow

- Use a single coordinating agent by default. No parallel agents or simultaneous coding sessions unless the user explicitly approves a bounded, non-overlapping task and usage budget.
- Work autonomously through the current sprint's ordered tasks; do not request approval for ordinary reversible implementation choices already specified.
- Start with targeted file reads, repo status and changed files. Read guiding docs at the start of a new session or when versions change, then refer to sections by ID. Do not repeatedly dump the repository, full logs, generated files or long test output.
- Batch related tool calls and edits. Search before modifying; reuse existing components, handlers and patterns. Avoid broad formatting/refactoring passes and unrelated rewrites.
- Run narrow tests during implementation; run full regression at acceptance gates and release. Capture concise failure summaries and inspect detailed logs only when necessary. Do not repeatedly run a failing command without changing the input or investigating the cause.
- Use the model and effort guidance in §2.4. Check the observed usage allowance before escalating.
- Do not generate verbose task-by-task chat responses. Issue brief progress updates at platform-required intervals, then one consolidated handoff per sprint. Check in immediately for architecture conflicts, data/security concerns, destructive actions, persistent blockers, unexpected dependency installation/licensing issues, or scope/usage risk.
- A sprint can require multiple agent turns because runtime limits differ from planned windows. Preserve state and resume on user instruction; never imply unattended work continues after the turn ends.

### 2.4 Model and reasoning effort by checkpoint

Use **GPT-6.2 Sol at Medium** as the Codex default for implementation. In Claude Code, use **Sonnet 5.5 at Medium** for a targeted second review when it would help. Use Low effort for mechanical edits, formatting and straightforward documentation when the result is easy to verify. If a named model is unavailable, use the closest available model in the same tier. [OpenAI model selection](https://developers.openai.com/api/docs/guides/model-selection) · [Claude Code model and effort settings](https://code.claude.com/docs/en/model-config)

Balance price and performance by looking at actual cost or observed allowance alongside time to a verified result. Use High effort or a more expensive model only when a specific risk or blocker justifies it. Keep the escalation scoped to that task and return to Medium afterward. Reserve Extra High (xhigh) for a concrete blocker that persists after a focused High-effort attempt, such as a flaky concurrency test whose cause is still unknown.

| Sprint checkpoint | Codex implementation and verification | Claude Code second review, when useful |
|---|---|---|
| S01 — Foundation and identity | Sol · Medium for setup. Sol · High for Identity, authorization and CSRF if needed. | Sonnet · Medium for the auth diff. Opus 5.5 · High if an access-control concern remains. |
| S02 — Practice and patients | Sol · Medium for configuration, patient workflows and role-filtered data. | Sonnet · Medium for the role-filtered patient data review. |
| S03 — Scheduling and visit flow | Sol · Medium for the calendar and visit lifecycle. GPT-6.3 Astra · High if needed for reservation transactions, lock ordering or concurrent booking failures. | Opus · High if concurrent booking or rollback behavior remains unclear after testing. |
| S04 — Dental chart and treatment planning | Sol · Medium for the odontogram, treatment states and scheduling links. | Sonnet · Medium for finding history and cancellation restoring accepted treatment. |
| S05 — Procedure completion and ledger | Sol · Medium for forms and routine integration. Astra · High if needed for atomic completion, duplicate-charge prevention or rollback. | Opus · High if retries or rollback still leave doubt about ledger consistency. |
| S06 — Notes, dashboard and complete visit | Sol · Medium. Sol · High if signed-note immutability or role permissions are unresolved. | Sonnet · Medium for the signing and dashboard acceptance checks. |
| S07 — P0 acceptance | Sol · Medium for regression and traceability. Astra · High only for a persistent release-blocking failure. | Sonnet · Medium for a focused acceptance-evidence review. |
| S08 — Manufacturing foundations | Sol · Medium. Sol · High if physical printer release or failed-job state is tricky to verify. | Sonnet · Medium for lifecycle and release checks. |
| S09 — Coordinated scheduling | Sol · Medium for the timeline. Astra · High if shared staff scheduling or delayed unload exposes a hard-to-trace conflict. | Opus · High if a shared-resource or occupancy issue remains after targeted tests. |
| S10 — Optimizer | Sol · Medium for the proposal UI and ordinary checks. Astra · High if feasibility constraints or stale-plan apply logic need deeper reasoning. | Opus · High if a specific feasibility or stale-apply question remains. |
| S11 — Release and submission | Sol · Medium for clean startup and regression. Low for straightforward handoff edits. Astra · High only for a persistent release blocker. | Sonnet · Medium if a second check of the release evidence is useful. |

## 3. Session and checkpoint protocol

### 3.1 Before an authorized sprint

1. Confirm sprint ID, prior checkpoint, current branch, working tree, available time, and observed usage. Select the starting model and effort using §2.4.
2. Read the relevant SRS/SAD sections and coding standards. Reuse prior decisions.
3. Identify dependencies and acceptance IDs; do not start tasks outside the sprint.
4. Check toolchain and test infrastructure only as needed. If the environment cannot support required dependencies, report the blocker rather than silently change the stack.
5. Begin implementation after user approval; no subsequent sprint is automatically authorized.

### 3.2 Source control and resumability

Maintain a main branch containing the latest stable checkpoint. Work on one sprint branch at a time (e.g. sprint/s03-scheduling). Make small logical commits with conventional but specific messages such as `feat(scheduling): reserve appointment resources atomically`. Never commit secrets, runtime databases or generated dependency folders. Inspect diff and run targeted checks before committing. Do not push remote changes or merge a branch without the user's authorization or a previously agreed workflow. Preserve unfinished work in a clearly labeled checkpoint commit on the sprint branch when the user has approved local commits; never discard or overwrite user changes.

When implementation is authorized, maintain these repository documents:

- `docs/IMPLEMENTATION_PLAN.md` — this plan.
- `docs/CODING_STANDARDS.md` — companion standards.
- `docs/PROGRESS.md` — sprint status, task IDs, test gate status, known blockers/next step, latest commit, usage observations, remaining time.
- `docs/DECISIONS.md` — only decisions or approved deviations not already in SAD.
- `README.md` — runnable setup, demo accounts, test commands and known limitations.

These files are created only during S01 after approval. Update the progress record after each coherent task, not just at the end of a long session. If interrupted by a limit, resume using the latest committed state and progress record. Do not fabricate passing checks.

### 3.3 Sprint handoff template

```markdown
## Sprint SXX — [name]
Status: Complete | Partial | Blocked
Elapsed challenge time: H__
Actual sprint duration: __ (estimate variance: __)
Remaining time: __
Revised schedule / time saved or additional work needed: __
Branch / latest checkpoint commit: __
Tasks completed: [IDs]
Tasks unfinished: [IDs and next small action]
Acceptance: [gate ID: PASS / FAIL / NOT RUN]
Verified commands: [command + result + relevant counts]
Demo: [URL or startup instruction; 2–4 user-visible actions]
Files/modules changed: [brief]
Known defects, risks, deviations: [explicit]
Usage: [observed 5-hour/daily/weekly remaining and reset, or unknown]
Model and effort: [settings used and reason for any escalation]
Next proposed sprint: S__
User decision: Approve / revise / pause
```

After handoff, stop implementation and await user approval. An early handoff can immediately lead to an authorized next sprint; a later handoff may lead to an approved continuation rather than skipped quality checks. Do not proceed silently. The user may review the running application, diff, or demo steps. If user requests changes, incorporate them into the next bounded sprint and update traceability. A failed gate is not a completed sprint.

## 4. Sprint backlog

Every task below requires completed code plus relevant targeted tests, not UI placeholders. Task IDs are stable and tracked in progress. Estimates are rough sequencing guidance, not minimum durations or per-task deadlines. Tasks may finish much sooner or take longer. Complete each task as soon as its quality and verification criteria are satisfied, then proceed to the next authorized task. If the sprint finishes early, checkpoint immediately; if it overruns, request a continuation and reforecast. Required tests can be implemented earlier than their formal acceptance gate.

### S01 — Foundation, identity and application shell (H0–4)

**Dependencies:** User approval and available toolchain. **SRS:** AUTH, CFG foundation. **SAD:** ADR-01–07, ADR-11–12, sections 3–4, 8–10, 13.

| ID | Task | Exit evidence |
|---|---|---|
| 01.01 | Initialize repository/solution and fixed .NET 10, React 19/Vite 7/TS5 stack; lock dependencies and create .editorconfig, lint/format configuration, test projects, docs | Deterministic restore and build |
| 01.02 | Configure PostgreSQL 17 Compose service, DbContext/Identity mapping, migrations, one-shot migrate/seed path, health checks, named volumes, app Dockerfile | Database starts, migrations apply, readiness succeeds |
| 01.03 | Identity login/logout/me/CSRF endpoints, role-backed policies, authorization by default, account deactivation, session checks and error middleware | Test login, unauthorized API, CSRF rejection, disabled account |
| 01.04 | Seed three role types with linked staff accounts; establish staff resource identity needed later; create React route shell, login page, typed Fetch wrapper, TanStack Query, navigation | Demo login and logout; correct role-aware shell |
| 01.05 | Establish GitHub Actions build/test skeleton, local workflow commands and progress docs; initial README | Reproducible startup and checkpoint |

**Checkpoint:** Start application locally; log in as three roles. No fake patient metrics or printing scaffolding. A09 partially verified; final clinical authorization test remains S06/S07.

### S02 — Practice configuration and patient workspace (H5–9)

**Dependencies:** S01. **SRS:** CFG-01/02, EXT-01, PAT-01–05. **SAD:** sections 5–6, 8–10.

| ID | Task | Exit evidence |
|---|---|---|
| 02.01 | Implement staff/provider, operatory, practice/appointment types, working hours, resource registry and unavailability mappings; provider uses staff resource; migrations | Stable resources, valid foreign keys, inactive records preserved |
| 02.02 | Implement configuration endpoints/views for authorized admin; validate hours, provider roles and activation; seed providers/operatories and procedure catalog with treatment-facing fields | Settings persist, permission tests |
| 02.03 | Implement patient registration, normalized search, update/version checks, deactivation and responsible party/insurance reference; create patient resource in same transaction | Register/search/edit/deactivate integration tests |
| 02.04 | Implement patient medical history and role-filtered clinical alerts, attribution and history preservation | Provider sees full relevant data; front desk sees allowed summary |
| 02.05 | Build patient list, search, profile overview, registration/edit forms and medical-history section; seed 10–15 synthetic patients | Front desk can register and find a patient |

**Checkpoint:** Register patient, find profile, inspect alerts by role, configure staff and rooms. A01 patient portion only. No dead-end tabs for unimplemented features.

### S03 — Scheduling and visit lifecycle (H10–14)

**Dependencies:** S02 resource identities. **SRS:** SCH-01–08, EXT-02/03. **SAD:** sections 6.3, 7.1, 8, 10.

| ID | Task | Exit evidence |
|---|---|---|
| 03.01 | Create appointment, status events, bookings and reservation migrations with btree_gist, range exclusion constraint and interval validation | Real PostgreSQL constraint passes overlap/adjacency tests |
| 03.02 | Implement booking, availability, update/reschedule/cancel/no-show; lock resources in stable order; enforce hours, versions and conflicts; translate SQLSTATE 23P01 to 409 | Atomic booking; two concurrent requests yield one winner |
| 03.03 | Add visit state actions, actual timestamps and waiting/in-treatment queries | Check-in/start/complete/check-out transitions validated |
| 03.04 | Build FullCalendar daily view with provider/operatory filters, slot selection, create/edit dialogs, statuses and meaningful conflict feedback | Usable calendar; failed save retains entered values |
| 03.05 | Add data-backed today's patient-flow panel, profile appointment history and next appointment; seed coherent daily visits | Register → book → check-in → begin visit works |

Implement ordinary appointments first. Treatment association and cancellation restoration are completed in S04 after the treatment domain exists; keep SCH-08 and A05 open. Do not create fake treatment data merely to mark a task done.

**Checkpoint:** Demonstrate new patient scheduling, conflict rejection, waiting status and visit progression. A01–A03 candidate pass.

### S04 — Dental chart and treatment planning (H24–28)

**Dependencies:** S03. **SRS:** CHR-01–05, TRT-01–04, EXT-04, SCH-08. **SAD:** sections 6.2, 7.2, 8, 10.

| ID | Task | Exit evidence |
|---|---|---|
| 04.01 | Implement examinations, findings, resolution/supersession history and chart projections; validate tooth numbers/surfaces and actor permissions | Persisted finding and previous history |
| 04.02 | Build SVG 32-tooth odontogram, upper/lower arches, keyboard selection, surfaces, finding form, legend and history | Click tooth #30, record finding, reload |
| 04.03 | Implement plan/items, quote snapshot, decision records and explicit lifecycle operations; connect selected finding to procedure catalog | Proposed/accepted/declined/cancelled states validated |
| 04.04 | Implement accepted-unscheduled worklist; add appointment-treatment associations and booking/cancellation transitions with historical references and transactional consistency | Accept → schedule → cancel → accepted unscheduled |
| 04.05 | Build patient treatment tab and worklist, scheduling links, treatment statuses on chart; test authorization and relationships | A04/A05 candidate pass |

**Checkpoint:** Record finding, add filling, accept, schedule, cancel and see item restored. Procedure completion/charges remain S05.

### S05 — Clinical procedure completion and ledger (H29–33)

**Dependencies:** S04. **SRS:** TRT-04/05, BIL-01–05. **SAD:** sections 6.2, 7.2, 7.4, 8.

| ID | Task | Exit evidence |
|---|---|---|
| 05.01 | Add completed procedure and immutable ledger schema, decimal precision, partial unique charge index, request UUID idempotency and database immutability trigger | Migrations and financial constraints pass |
| 05.02 | Implement planned and unplanned performed-procedure actions; validate active encounter/provider/patient; record clinical change, status, performed service, charge in one transaction | Repeated/concurrent completion yields one charge; failed charge rolls back all writes |
| 05.03 | Implement payment, adjustment and reversal actions, duplicate protection and computed patient balance | $250 charge - $100 payment = $150; reversal restores balance |
| 05.04 | Build completion dialog (explicit clinician-confirmed chart change), ledger tab, payment and correction forms, financial error feedback | Clinical completion and payment are visible and authoritative |
| 05.05 | Test zero-fee/nonbillable case, historical price snapshot, unauthorized writes, ledger persistence and mutation invalidation | A06/A08 candidate pass |

**Checkpoint:** Demonstrate completed procedure updating chart/treatment/ledger exactly once and partial payment. No actual payment gateway.

### S06 — Notes, dashboard and complete visit workflow (H34–38)

**Dependencies:** S05. **SRS:** CLN-01–03, DSH-01–04, PAT-04. **SAD:** sections 7.3, 8–10, 13.

| ID | Task | Exit evidence |
|---|---|---|
| 06.01 | Implement SOAP draft, sign, version checks, separate addenda, signed-note immutability trigger and permissions | Sign/read; edit rejected; addendum retained |
| 06.02 | Build clinical-note tab and encounter documentation; finish patient profile tabs and check-out view with permitted ledger information | Role-based full visit interaction |
| 06.03 | Implement dashboard projections from persisted status, actual procedure completion, payments/reversals, outstanding balances and unscheduled items in practice timezone | Exact financial/operational metrics; authorized DTO only |
| 06.04 | Build dashboard cards, schedule, waiting queue and report chart; add navigation, loading/empty/error/accessibility states and scoped query invalidation | Check-in, production, collections update correctly |
| 06.05 | Complete coherent seed data, permission matrix tests and role-switch registration-to-payment smoke flow | A07/A09 candidate pass; no fake metrics |

**Checkpoint:** Entire PMS workflow visible. No new feature work until core verification.

### S07 — P0 verification gate (H39–43)

**Dependencies:** S06. **SRS:** all P0, A01–A10. **SAD:** sections 13–15.

| ID | Task | Exit evidence |
|---|---|---|
| 07.01 | Review traceability against every P0 requirement; resolve critical missing functionality and incomplete previous tasks | P0 checklist complete or explicitly failed |
| 07.02 | Run full backend unit and real PostgreSQL integration tests; validate concurrent bookings, quote/ledger invariants, rollback, signing, deactivation, CSRF and timezone | Actual test results recorded |
| 07.03 | Run frontend lint/type/build/Vitest and Playwright core role-switch workflow | Successful run or precise failure |
| 07.04 | Build Compose from clean test data, run one-shot migration/seed, restart without overwriting existing data, verify readiness and retained metrics | A10 evidence; startup documented |
| 07.05 | Fix critical regressions, inspect key screens, record demo steps and stable P0 checkpoint | A01–A10 all PASS; user review |

**Hard gate:** If ANY required acceptance is FAIL or NOT RUN, stay on P0. Reassign S08/S09/S10 to core fixes as needed. Show the user an independently runnable core before requesting P1 authorization. Do not mark functional success merely because a screen exists.

### S07a — Calendar and scheduling usability (P0 refinement, user-authorized after the S07 review)

**Dependencies:** S07 gate passed. **SRS:** SCH-01, SCH-02, SCH-04, SCH-06, CFG-02. **SAD:** ADR-05, section 6.3. This sprint refines P0 presentation and interaction only. It adds no P1/P2 scope, keeps S08 reserved for manufacturing, and changes no domain rule: the server remains the only authority for conflicts.

| ID | Task | Exit evidence |
|---|---|---|
| 07a.01 | Return practice hours and each provider's weekly availability with the scheduling options | PostgreSQL test of the options payload |
| 07a.02 | Calendar columns per provider or operatory, hours-bound time axis, shaded closed and unavailable time, provider colors | Chromium shows columns and shaded hours |
| 07a.03 | Booking and visit details in a side drawer with defaults from the clicked column, slot and filter; type-ahead patient search | Calendar stays visible while booking; existing booking flow passes |
| 07a.04 | Drag to move (including between columns) and resize, through the existing reschedule endpoint; revert and explain on conflict | Chromium drag moves an appointment; conflict reverts |
| 07a.05 | Cache the CSRF token in the client and refresh once on rejection | Unit test; mutations make one request |

Deferred: week view and find-next-available, proposed for a later bounded sprint. **Checkpoint:** Demonstrate booking from a clicked slot, a drag between columns, and a rejected drop.

### S07b — Week view and next available time (P0 refinement, user-authorized)

**Dependencies:** S07a. **SRS:** SCH-01 (weekly view optional), SCH-02, SCH-04, SCH-05. **SAD:** ADR-08, section 6.3. This adds no booking rule. Suggestions only read data, and the booking transaction stays the final authority.

| ID | Task | Exit evidence |
|---|---|---|
| 07b.01 | Read-only next-available search: practice and provider hours, unavailable periods, reserved time, the patient's own bookings, and daylight-saving gaps | PostgreSQL tests: suggestions are bookable, ascending, and skip reserved provider and patient time |
| 07b.02 | Week view for one provider or operatory, with the same shading, drag, resize and drawer as the day view | Chromium: week view renders, and a drag to another day persists |
| 07b.03 | Find-next-available in the booking drawer that fills provider, operatory and time from a chosen suggestion | Chromium: a suggestion fills the form and saves |

**Checkpoint:** Demonstrate week navigation, a drag to another day, and booking from a suggestion.

### S08 — P1 manufacturing foundations (H48–52)

**Dependencies:** P0 gate passed, user approves P1 and usage/time allow completion. **SRS:** PRN-01–08. **SAD:** section 11.

| ID | Task | Exit evidence |
|---|---|---|
| 08.01 | Add printers, station, staff qualifications and availability; extend resource types, P1 reservation owner FKs and exactly-one-owner constraint | Existing appointment migrations/data remain valid |
| 08.02 | Add fabrication requirement linked to accepted treatment and delivery visit, approved-input timestamp, due time, print estimates, production tasks and job attempt history | Valid relationships and per-attempt persistence |
| 08.03 | Implement explicit lifecycle actions and authorization; preserve failed attempts; enforce occupied printer unique index until actual release; require prerequisites before readiness | Invalid transitions rejected; failed occupied machine blocks next start |
| 08.04 | Build production queue, printer setup/qualification screens, job creation and status actions; seed two printers and linked delivery scenario | Operator enters fictional durations and tracks job |

**Checkpoint:** Print jobs linked to actual accepted treatments; no printer control. Do not declare B01–B03 passed yet.

### S09 — P1 coordinated scheduling and risk (H53–57)

**Dependencies:** S08. **SRS:** PCS-01–07, PRN-05. **SAD:** sections 6.3 and 11.

| ID | Task | Exit evidence |
|---|---|---|
| 09.01 | Implement manual production scheduling/rescheduling with continuous printer reservation, setup/unload/postprocess staff tasks and station capacity; enforce qualifications, working hours, dependencies and shared staff bookings | Concurrent machine/staff conflicts rejected by DB |
| 09.02 | Track planned vs actual progress, delayed unload, occupied failed jobs and predicted readiness; flag future blocked jobs and at-risk delivery appointments | Delay does not silently modify appointment |
| 09.03 | Build CSS Grid timeline of printers/staff/stations, separate machine occupancy vs active print, milestones, deadlines, status/risks and manual reschedule form | Timeline communicates actual workflow; staff free during machine-only print |
| 09.04 | Integration tests and demo: overlapping printers, dentist occupying staff calendar, unload delay, separate postprocess station, delivery risk and core regression | B01–B03 all PASS |

**Hard gate:** P1 must pass B01–B03 before P2. If it cannot, repair P1 or ship stable P0; do not introduce incomplete P2. User approves proceeding.

### S10 — P2 deterministic optimizer (H58–62)

**Dependencies:** B01–B03 pass, user approves P2; protected release reserve intact. **SRS:** OPT-01–06. **SAD:** section 12.

| ID | Task | Exit evidence |
|---|---|---|
| 10.01 | Add immutable planning snapshot and scheduling revision; increment revision in relevant transactions with specified lock ordering | Consistent snapshot and stale apply protection |
| 10.02 | Implement pure C# IScheduleOptimizer: earliest deadline first, finite 7-day horizon, 5-minute start increments, precedence/resource constraints, lexicographic scoring and 5-second budget | Deterministic fixture yields feasible plan or explicit limiting reason |
| 10.03 | Implement actor-bound expiring proposal, read/review/apply API, atomic revalidation, stale 409, no automatic appointment changes | Failure or new booking invalidates proposal; no partial writes |
| 10.04 | Build recommendations view with proposed assignments, predicted readiness, slack, occupied vs active print time and explanations; confirm apply | Staff reviews and explicitly applies |
| 10.05 | Run C01/C02 and P1/core regression; document algorithm limitations and demo | Both gates PASS before claiming optimization complete |

**Checkpoint:** Compare candidate slots and show delay/failure recommendation refresh. If unfinished, keep P2 isolated on its sprint branch and ship stable P1/P0. Do not claim global optimality.

### S11 — Release, regression and submission (H63–67; final buffer H67–72)

**Dependencies:** Latest stable P0/P1/P2 checkpoint. **Scope:** No new features.

| ID | Task | Exit evidence |
|---|---|---|
| 11.01 | Select highest fully completed gate, restore/check out candidate without losing other work; review diff, formatting, naming and secrets | Stable candidate selected |
| 11.02 | Fresh install/build, migrations and Compose startup; verify persisted data after restart, demo accounts, no external service dependency | Reliable evaluator startup |
| 11.03 | Run relevant full unit/integration/E2E and frontend checks; fix release-blocking defects only | Verified result summary |
| 11.04 | Final walkthrough: register/book/check-in/chart/treat/sign/bill/pay/check-out/dashboard; if P1/P2 completed show printer delay and optimization proposal | Coherent synthetic demo |
| 11.05 | Finish README, progress/traceability table, known limitations and concise architecture/demo notes; prepare submission artifact/branch with user | Handoff ready; user authorizes delivery/push |

H67–72 is reserved for evaluator environment issues, user-requested critical corrections, submission logistics and contingency. Do not use this period for feature expansion.

## 5. Scope control and risk management

| Risk | Trigger | Decision |
|---|---|---|
| Dependency/toolchain incompatibility | Cannot restore/run after targeted investigation | Report issue; resolve with SAD-compatible supported patch or seek approval for deviation |
| Scheduling unexpectedly complex | S03 incomplete | Preserve concurrency/availability rules; simplify calendar presentation; defer polish |
| Odontogram consumes too much effort | S04 cap approaching | Keep 32 selectable teeth, surfaces and legend; simplify anatomy/art, not clinical data/history |
| P0 gate delayed | H43 or budget warning | Move remaining feature sprints into P0 fixes; cancel P2 first |
| P1 gate delayed | H57 | Cancel P2; finish required P1 or revert to stable core |
| P2 expensive/unreliable | Time/usage cap or failed constraints | Ship stable P1; no partial optimizer advertised |
| Usage exhaustion | Any observed window approaches threshold | Checkpoint and pause; confirm reset or reduce scope |
| Data/security inconsistency | Unauthorized action, duplicate ledger entry, lost history, invalid booking | Immediate release blocker; fix before continuing |
| Submission risk | H63 approaches without stable package | Stop new work and prioritize verified runnable delivery |

Never cut authorization, persistence, transactional completion, concurrent booking enforcement, signed-note immutability, truthful metrics or tests needed to establish the core acceptance criteria. Cut whole optional phases, elaborate visual presentation and nonessential polish first. When core requirements cannot be met within limits, report incomplete scope honestly.

## 6. Definition of done

For every task: names/formatting follow coding standards; code integrates into the approved module; backend validation/authorization and persistence are correct; migrations/DTOs/UI are coherent; focused tests executed and results recorded; no dead code, unresolved placeholders, secrets or unrelated changes; update progress.

For each sprint: demonstrate a coherent user-visible outcome, run targeted build/test checks, preserve a resumable checkpoint, report limitations and await user approval.

For P0/P1/P2: all corresponding SRS gates must pass. Record test evidence and manual demo results; mark NOT RUN honestly. For release: fresh evaluator startup, README, stable synthetic dataset, complete workflow, tests, and user-reviewed scope.

## 7. Traceability ledger template

| Gate | Sprint | Status | Evidence |
|---|---|---|---|
| A01 | S02–S03, S07 | NOT RUN | — |
| A02 | S03, S07 | NOT RUN | — |
| A03 | S03, S07 | NOT RUN | — |
| A04 | S04, S07 | NOT RUN | — |
| A05 | S04, S07 | NOT RUN | — |
| A06 | S05, S07 | NOT RUN | — |
| A07 | S06, S07 | NOT RUN | — |
| A08 | S05, S07 | NOT RUN | — |
| A09 | S01/S06, S07 | NOT RUN | — |
| A10 | S07/S11 | NOT RUN | — |
| B01–B03 | S08–S09 | PASS locally | PostgreSQL printer conflicts, clinical unload conflict and delayed reservation, and delivery risk with unchanged visit. Chromium verified the production timeline. |
| C01–C02 | S10 | PASS locally | Deterministic fixture, stale-plan regeneration, concurrent apply, atomic rollback, and Chromium review/approval. |

**First action when authorized:** Start S01 only, report environment and quota observations, execute the bounded sprint, then present the checkpoint. Do not begin now.
