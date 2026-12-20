# SprintRay PMS agent handoff

Use this file to record active work and handoffs across coding agents. Before editing overlapping files, check the active entries and coordinate with David. Add the branch or checkout, scope, verification, and anything the next agent needs to pick up. Keep secrets and patient data out of this file.

| Agent | Status | Scope | Checkout |
| --- | --- | --- | --- |
| Codex | Implemented and verified locally | S08 manufacturing foundations, including the production API, migration, queue, setup, and demo | `main`, starting at `9ab19d6` |
| Codex | Implemented and verified locally | S09 production timeline, delayed unload, and delivery risk | `main` |
| Codex | Implemented and verified locally | S10 optimizer, revision migration, and proposal review | `main` |
| Codex | Verified locally, source archive prepared | S11 release verification and source handoff | Working tree from S10 |
| Claude | Implemented and verified locally | S12 bug fixes, Production UI polish and handoff update | `sprint/s12-polish-fixes`, branched from `main` at `9ab19d6` |
| Claude | Implemented and verified locally | S13–S15 one-form appliance ordering with automatic production and fitting planning | `sprint/s13-appliance-ordering`, branched from S12 |
| Claude | Implemented and verified locally | S16–S18 Production board: printer calendar, one case list, plain-language stages, showcase demo data | `sprint/s16-production-board`, branched from S13–S15 |

Verification covered 30 PostgreSQL tests, the 13 existing Chromium scenarios, the new production Chromium scenario, and 10 frontend unit tests. No hosted CI run was performed.

## Open follow-ups

- None carried over from S07. Both S07 finder issues were fixed in S12 (below).
- Not done in S12: a regression test for the finder's last-day window, tablet and phone layout passes, and a hosted CI run.
- The `main` branch has no push or remote verification. Nothing in this repo has been pushed.

## S08 integration notes

- The workstation entry point is `/production`. API requests use `/api/v1/production`.
- Manufacturing persists planned work in the shared resource reservations table. A separate database index enforces actual printer occupancy, including failed and cancelled attempts awaiting physical release.
- Changes touch the existing scheduling reservation mapping, the database model snapshot, API registration, shell navigation, and demo seeding. Coordinate before editing those files or generating another migration.
- S09 owns the coordinated timeline and at-risk delivery reporting. Keep the first version of S08 migration immutable once another checkout has applied it.

## S09 handoff

- Production now has a Timeline view and optional delayed unload. Scope touched only manufacturing code, local styles, the production tests, and docs. No new migration.
- B01–B03 passed locally. David subsequently approved S10/P2.

## S10 handoff

- The optimizer is under `Features/Optimization`. The shared manual scheduler also handles atomic proposal apply and optional delayed post-processing.
- The revision migration adds a singleton row and triggers on planning inputs. Acquire the revision before taking resource locks in new planning transactions. Proposals are ephemeral and belong to the generating staff member.
- C01–C02 passed locally. S11 is the release and regression checkpoint.

## S11 handoff

- The S10 release candidate passed clean-source installs, the complete local test suite, and Compose restart and reseed persistence.
- Chromium is serial because the scenarios share one scheduling revision. The archive is intended for review before any external submission or push.

## S12 handoff (Claude)

Branch `sprint/s12-polish-fixes`. It has two commits: the S08–S11 work that was sitting uncommitted on `main` (committed unchanged as the baseline), then the S12 changes. Nothing is merged or pushed. `PMS-Product-Brainstorm.md`, `SprintRay-Research-Profile.md` and `experiments/` are untracked and were deliberately left out of both commits.

**Changed files and why**

- `Features/Scheduling/SlotFinder.cs`: busy time is now loaded for `Days + 1` days. The search loop visits `Days + 1` calendar dates, so the last date used to have no busy data and could be suggested over booked time.
- `AppointmentEditor.tsx`: the finder compares its last search against the current patient, type, duration, provider and operatory (`useWatch`). When they differ it shows "Choices changed. Search again" instead of the old results.
- `ProductionPage.tsx`: tabs now use the shared `workspace-tabs` pattern with a visible selected state. The workspace fieldset is no longer `disabled` during a save, because that dropped keyboard focus. A `run` guard ignores repeat submits while a save is pending, and the "Production updated." notice clears itself after 4 seconds.
- `ProductionTimeline.tsx`: the axis shows 08:00–18:00 (widened only if a commitment falls outside) rather than 24 hours. Staff with no commitments are collapsed into one line.
- `ProductionRecommendations.tsx`: takes an `openQueue` prop and links unresolved jobs to the Queue tab.
- `styles.css`: Production cards, spacing and button widths; wider shared content column (84rem); compact weekly-hours rows; completed visits on the calendar use a green style so they no longer look like closed time.

**Behaviour you should know**

- Production tab buttons keep `aria-pressed` and their names, so existing Chromium selectors still work.
- The Production timeline range depends on the day's blocks, so the pixel position of a block can change between days.

**Verification (local)** Prettier, `tsc`, ESLint, 10 Vitest cases and the client build passed. `dotnet format --verify-no-changes` and 32 backend tests passed. All 15 Chromium scenarios passed on a fresh disposable stack. The new Production tabs, queue and timeline were checked by eye at desktop width. Not run: hosted CI, tablet and phone layouts after the change.

## S13–S15 handoff (Claude)

Branch `sprint/s13-appliance-ordering`, on top of S12. Nothing is merged or pushed. S12 is also not merged into `main`; merge S12 first. The untracked `PMS-Product-Brainstorm.md`, `SprintRay-Research-Profile.md` and `experiments/` were left out of every commit.

**What it does.** Staff enter the patient, the appliance, a scan file and an optional needed-by date. The system plans printer, staff, finishing station and the fitting visit together, shows one summary, and books everything atomically on Confirm. Nothing is reserved before Confirm.

**Backend (`Features/Appliances/`).**
- `ApplianceProfile` (1:1 with a catalog procedure: material, workflow tag, setup/print/unload/post-process minutes, delivery buffer) and `PatientScan` (bytea, 50 MB, `.stl` `.ply` `.obj`, light format checks). Migration `AddApplianceOrdering`. `FabricationRequirement.ScanId` is new.
- `ApplianceOrderPlanner` is read-only. It runs `ScheduleOptimizer` over a 21-day snapshot, then `SlotFinder` for the fitting from Ready plus buffer. Plans live in `IMemoryCache` for 10 minutes, bound to the actor. Risks (late, no printer, no fitting) come back as text and need `acceptRisk` to confirm.
- `ApplianceOrderConfirmation` runs one scheduling-write transaction: accept treatment, create requirement and job, `ProductionJobs.ScheduleAsync`, book the fitting. Any conflict returns 409 `STALE_PROPOSAL` and rolls back. `BookingService.SaveAsync` now joins an ambient transaction.
- `ApplianceReprint` queues and plans the next attempt after a failed or cancelled one. `GET /patients/{id}/appliance-orders` feeds the tracker. `PUT /appliances/{id}` (admin) edits a profile with version checking.
- `ApplianceDemoSeed` adds 7 appliances (sports guard, retainer, indirect bonding tray, model, surgical guide, chairside crown/bridge, denture) and SprintRay-style synthetic equipment (Pro 2 class printer, NanoPrint class printer, Midas class press, ProWash/ProCure class station). It runs only inside the `seedSchedule` branch, after `ProductionDemoSeed`, because the manufacturing revert-migration test refuses to run when manufacturing records exist. The placeholder "Demo printer 1 and 2" were removed; the demo night guard (from `ProductionDemoSeed`) prints on the Pro 2 class printer.

**Frontend.** `features/orders/` has the order panel (scan, needed-by chips, plan card, alternative fittings, risk acknowledgement, auto re-plan on stale), the status tracker with one-click Reprint, and `order-api.ts`. `TreatmentRow` shows **Order appliance** for appliance catalog items (the treatment item response now includes `catalogId`). **Settings → Appliances** edits profiles. The Production queue has a "Today's work" list for the signed-in person and the manual requirement form is labelled Advanced.

**Verification.** `dotnet format` clean. 41 backend tests passed on two consecutive runs (one earlier run had 2 failures, including a `ManufacturingTests` case, that did not recur in three further runs; treat as a possible timing flake). Prettier, tsc, ESLint, 10 Vitest cases and the build passed. 16 Chromium scenarios passed, including the new `appliance-order.spec.ts`. `production.spec.ts` was scoped to its own requirement card because other orders now share the database.

**Not done.** Visual pass of the new screens, tablet layouts, hosted CI. Out of scope by design: batching cases on one build platform, separate wash and cure stages, a design step, per-printer speed and capsule stock, external-lab routing, real device integration, notifications. All materials, tags and durations are synthetic placeholders and are labelled "verify against the manufacturer's instructions for use".

## S16–S18 handoff (Claude)

Branch `sprint/s16-production-board`, on top of S13 to S15. Nothing is merged or pushed.

**What changed for staff.** The Production page is now a **Board** (plus an admin-only **Equipment and staff** tab). Top to bottom: filter chips with counts, a **Schedule waiting cases** panel, a printer calendar (Day and Week; one lane per printer, bars for setup, printing, unload and wash and cure, a red now line, finished steps faded), and a case list in sections (Needs attention, Needs an order, In production, Ready for fitting, Recently fitted). Every appliance the practice owes appears, including ones nobody has ordered yet, with an **Order appliance** button. Clicking a case opens a drawer (steps with who and when, scan, fitting visit, and an **Advanced** disclosure that holds the old manual forms). The Timeline and Recommendations tabs are gone; their code (`ProductionTimeline.tsx`, `ProductionRecommendations.tsx`) was deleted. The server endpoints for them (`/production/timeline`, `/production/recommendations`) are unchanged.

**Backend.** `GET /api/v1/production/board?from&to` (`Features/Manufacturing/ProductionBoard.cs`) is read-only. It returns `cases` (stage, progress percent, printer, ready time, fitting, risk, attention text, next action and who owns it, steps) and `printers` (calendar blocks). `StageOf` maps job status to office words (NeedsOrder, Waiting, Scheduled, Printing, Unloading, Finishing, Ready, Fitted, Failed). Progress is computed from planned and actual times, never falls when the stage advances and stays under 100 until Ready. `ProductionTimeline.EstimateRelease` and `EstimateReady` became `internal` and are reused. When a treatment has more than one requirement (the API allows it), the board follows the newest.

**Client.** `ProductionBoard.tsx`, `PrinterCalendar.tsx`, `CaseList.tsx`, `CaseDrawer.tsx`, `ScheduleWaiting.tsx`, `production-labels.ts` (stage words and "Today 2:10 PM" formatting, unit tested). `ProductionPage.tsx` now only holds data loading, `RequirementPanel`, `JobCard` and `RequirementForm`. The schedule button uses the existing proposal endpoints and refreshes a stale proposal once, with a short message.

**Demo data.** `ProductionShowcaseSeed` adds 27 synthetic patients with appliances in every stage (printing, unloading, wash and cure, scheduled, late against the needed time, waiting, needs order, ready, fitted, one failed print) and three extra printers. Times are relative to when the stack is seeded. It runs only when `Demo__ProductionShowcase` is true. `compose.yaml` sets it from `PMS_SHOWCASE` (default true). `tests/e2e/serve-test-stack.sh` sets `PMS_SHOWCASE=false` so scenarios keep the small seed. Planned work always starts in the future, so seeding late in the day pushes scheduled jobs to the next business day. The seed has only two production staff (the administrator and the clinical provider), so most steps show those names.

**Verification.** `dotnet format` clean. 48 backend tests passed (new: board stages and printer calendar, stage and progress rules, showcase seed covers every stage and is idempotent in its own test class, because it fills printer and staff time other tests plan against). Prettier, tsc, ESLint, 12 Vitest cases and the build passed. 16 Chromium scenarios passed after `production.spec.ts` and `appliance-order.spec.ts` moved to the board. The Docker demo was rebuilt with the showcase data and the board, week view and drawer were checked by eye as `frontdesk` and `admin`.

**Not done.** Tablet and phone layouts, hosted CI, drag to reschedule on the calendar, a Chromium scenario that runs against the showcase data, and a nicer fallback when the day view is empty (the calendar opens on today).

### Printer removal (Claude, `sprint/s16-production-board`)

Equipment and staff now has **Remove this printer** under each printer (password required). Backend: `RemovePrinterAsync` in `ProductionEndpoints.cs`, `Printer.RemovedAt`, migration `20261218043643_AddPrinterRemovedAt`. Tests: `PrinterRemovalTests` (password, role, blocked while work is scheduled, delete vs keep history), plus one Chromium scenario. 51 backend tests and the production Chromium specs pass. Also fixed in this branch: running prints free their printer at the estimated release for the planner, a **Confirm scan received** button on waiting cases, and plainer planner reasons.

### Draft appointment on the calendar (Claude, `sprint/s16-production-board`)

In the booking drawer, clicking the calendar now draws a dashed draft block (patient, type, time, length) that follows the form and is only saved by **Confirm appointment** (renamed from "Save appointment"; e2e specs updated). Clicking again, dragging or stretching the draft moves it without resetting the patient. Client only: `AppointmentEditor.tsx` reports a `DraftAppointment` and accepts a `SlotRequest`; `SchedulePage.tsx` renders the draft event (`draft-appointment`). New Chromium scenario in `scheduling.spec.ts`; 18 scenarios pass. Rescheduling an existing visit is unchanged.

### Printer cleared and next print (Claude, `sprint/s16-production-board`)

`ProductionJobs.ActAsync` now splits into `ActCoreAsync` plus `AdvanceQueueAsync`. `release` is allowed straight from Printing or AwaitingUnload; clearing a printer pulls the next scheduled job forward and, with `Production:AutoStartNextPrint`, starts it as the assigned setup operator. The board dropped the Unloading stage and the Unload calendar block, and `next.dueAt` lets the UI confirm an early clear. `ProductionShowcaseSeed` state `Unloading` became `PrintDone`. New `PrinterQueueTests` (auto-start off and on); `PmsTestHost.SignInAsAsync` and `CreateClient` accept config overrides. 53 backend tests and 18 Chromium scenarios pass. The pull-forward only happens when the new time is inside every resource's hours, so clearing a printer at night leaves the queue alone.

## S19–S24 handoff (Claude, `sprint/s19-telemetry-and-materials`)

Branch is built on `sprint/s16-production-board` (S12, S13–S15 and S16–S18 are still not merged into `main`). Nothing here is pushed.

- **Simulator.** `Features/Materials/PrinterSimulation.cs` (`TickAsync`, `InjectAsync`) and `PrinterSimulatorService` (every 2 s). Demo controls are admin-only: `GET/PUT /api/v1/demo/simulator`, `POST /api/v1/demo/simulator/events` (kinds `finish-print`, `fail-print`, `low-resin`, `design-ready`); they return 404 when the simulator is off. The simulator does not call `MarkChanged` on telemetry updates, only on real status changes.
- **Materials.** `MaterialsDemoSeed` runs at the end of `DemoSeed.ApplyAsync`. It fills missing resin types, bottles, tanks, appliance resin volumes and lab fees, backfills resin use on finished jobs, and creates the cost settings row.
- **Notifications.** `Notifier` (scoped) is the only publisher; `PrintFinishedAsync`, `PrintFailedAsync`, `ReadyForFittingAsync`, `PrinterFreeAsync`, `DesignReadyAsync`, `AdminAlertAsync`. Hooks: `ProductionJobs.ActAsync`, the simulator. Client bell polls every 10 s.
- **Design.** `FabricationRequirement.Design` (None, Designing, Review, Approved) is set to Designing on order confirmation for profiles with `NeedsDesign`. `POST /production/requirements/{id}/design` (clinical provider or administrator). `start-setup` returns 409 until it is approved.
- **Economics.** `Features/Economics`: pure `CaseEconomics`, `GET /production/economics`, `GET/PUT /production/economics/settings` (administrator).
- **Optimizer.** `PlanningResource.Resin`, `PlanningJob.ResinMl`, `OptimizationRequest.Shelf`, `RecommendedJob.ResinSwap`. All are optional, so older callers still work.
- **Chromium and tests.** `serve-test-stack.sh` exports `PMS_SIMULATOR=false`. Existing scenarios that read the case list now click **List** first, because the board opens on the Kanban.
- **Not done.** Per-case cost in the drawer; the booking-time production check; real ntfy and Resend delivery was not tested. Two full backend runs each had a one-off failure in unrelated classes (printer removal, staff auth) that passed on rerun, probably container start-up contention.
