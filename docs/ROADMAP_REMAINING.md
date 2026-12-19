# Remaining roadmap

## Where we left off

- **Last finished sprint:** S38 card payments, committed as `8f5a6b7` on `sprint/s38-payments`. Each sprint branch starts from the one before it, so this branch holds all the work through S38.
- **Done:**
  - Phase 1, S28–S34: one chart, CDT codes and fees, insurance, families and ledger, recall and checkout, roles/audit/MFA, my day.
  - Phase 2 so far: S35 messaging, S36 intake and the visit phone page, S37 claims and eligibility, S38 card payments.
- **Last checks:**
  - The full backend suite (156 tests) passed after S37. After S38 only the payment tests were run, and they pass.
  - A text-to-pay link was paid end to end on the demo.
- **Paused here** for a code review and UI overhaul (navigation, page consolidation, calendar) before carrying on with S39.
- Nothing is pushed.

## UI overhaul in progress (branch `sprint/ux-overhaul`)

Plan: `/Users/davidhernandez/.claude/plans/swirling-swimming-valiant-of-6ff06838-caa3-4911-8888-cd4e73009d7d.md`.

- [x] Code review fixes (`8e65b75`)
- [x] Left sidebar, Today, Billing hub, audit log in Settings (`b8d5a56`)
- [x] Calendar server: appointment-type colours, daily production goal, card flags and production, blocked time (`/schedule/blocks`), Find a time weekday/time/per-day filters, migration `AppointmentTypeColorAndGoal`
- [x] Calendar client (`ccc0d05`), Settings colour and goal fields, To book Book button opens the form in place
- [x] Visual tidy-up started: denser headings and padding, sticky patient header (not yet checked in the browser)
- [x] Backend: 162/163 on the full run; the replan test fails only under full-suite load and passes alone
- [ ] **Next: fix the browser tests (10 of 20 fail on the demo):**
  - scheduling.spec (2) and calendar-week.spec (2): the "Book appointment" button is now "Book" in the new toolbar
  - staff-session.spec (3): the role text now sits in the closed user menu; open the menu first
  - patient-workspace.spec: the allergy text now shows twice (summary bar and alert banner); scope the locator
  - completion-ledger.spec: fixed booking time clashes with demo data (409); pick an open time
  - appliance-order.spec: "Availability changed while you were reviewing" from the live printer planner (seen before)
- [ ] Then: browser check of the calendar at 1440 and 1024 px, then S39

## Phase 2: finishing the core PMS

| Sprint | What it covers | Needs approval |
| --- | --- | --- |
| **S39 Perio charting** | Gum measurements at six points per tooth, entered mostly by keyboard. Also bleeding, recession, mobility and furcation, compared with the last exam. | Voice perio charting is separate |
| **S40 Pre-filled notes** | Note templates, and a draft note pre-filled from the visit's findings, procedures and materials. | Ambient AI note drafting |
| **S41 Outside labs, reports, close the day** | Outside-lab cases in the same planner and risk view as in-house printing. Reports where each number opens the list of patients behind it and the action to take. A close-the-day screen that shows only what needs attention. Scan compression on upload. | None |

## Phase 3: SprintRay workflow

| Sprint | What it covers | Needs approval |
| --- | --- | --- |
| **S42 Scan inbox** | Incoming scans from a simulated ScanOS feed. The system suggests the patient and appointment, and a person confirms any doubtful or duplicate match. | None |
| **S43 Design orders** | Ordering a design from a treatment item, through AI Studio, SprintRay AI or Signature Design. Revisions and approvals stay on the case, so a changed design needs a new approval. | Showing the designed crown on the patient's scan |
| **S44 Material traceability** | Lot numbers and material certificates on resin bottles and capsules, recorded on each delivered appliance, so you can answer "which patients got lot X". Midas capsule tracking. | None |
| **S45 Smile Protection and remakes** | Turning on protection when an appliance is delivered. A remake opens the original case, design, material and protection status in one place, and books the next step. | None |
| **S46 LabConnect and Print & Ship** | "Outside lab" becomes a real route, with an order, status tracking, and a cost and date comparison against printing in the office. Training linked to staff qualifications. A low-resin warning that suggests a reorder for someone to approve. | None |

## Waiting for approval (simulated or not built)

- Real texting service (texting is simulated today).
- Real clearinghouse (claims and eligibility are simulated today).
- Real payment test account, for example a provider's test mode (payments are simulated today).
- Patient financing through a lending partner (not built).
- Disruption agent for failed prints.
- Voice perio charting.
- Ambient AI note drafting.
- Automatic tooth segmentation for scans without labels.
- Design overlay on the patient's scan.
- SprintRay Cloud connection.

## How each sprint runs

- Its own branch, started from the previous sprint's branch.
- Tests for the new work and the areas it touches. The full backend suite runs every two or three sprints, or whenever shared code changes.
- Rebuild the demo on port 18092 and check the main new screen.
- Update `PROGRESS.md` and `DECISIONS.md`, then commit. Nothing is pushed without approval.
