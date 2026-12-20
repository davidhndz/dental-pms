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
- [x] All 20 browser tests pass on a fresh demo; calendar checked at 1440 and 1024 px
- [x] Order confirmation no longer fails whenever the demo printers move (see DECISIONS.md)
- [x] UI overhaul done (`1f64529`)

## S39 perio charting (branch `sprint/s39-perio`): done

## S39b X-rays and photos (branch `sprint/s39b-xrays`): done

## S40 pre-filled notes (branch `sprint/s40-note-drafts`): done

## S41 outside labs, reports and close the day (branch `sprint/s41-labs-close`): done

## X-rays tied to the chart and 3D scan (branch `sprint/xray-links`): done

## S42 scan inbox (branch `sprint/s42-scan-inbox`): in progress

- Done and committed: server side. `Features/ScanInbox/ScanInbox.cs` covers the matcher, the simulated ScanOS push (`POST /scan-inbox/scanos`), auto-filing, file and discard, and preview. Scans get a visit link (`PatientScan.AppointmentId`). Covered by `ScanInboxTests`.
- Also done: demo inbox items in the seed (`ScanInboxDemo.cs`): one auto-filed for Priya Shah, a surname typo for Jordan Ellison, Marcus Whitfield with no birth date, and a duplicate of Priya's scan. `POST /scan-inbox/simulate` (administrators) sends one more random scan.
- Left (client):
  - a Scan inbox page at `/scan-inbox`, with a sidebar item and a badge from `GET /scan-inbox/summary`;
  - each waiting scan shows why it's waiting and the top suggestions with their visit, with File, choose another patient (patient search), and Discard;
  - a 3D preview using `GET /scan-inbox/{id}/file`; `ScanViewer` fetches `/scans/{id}` today and needs a URL option;
  - the last two weeks of filed and discarded scans, marked "Filed automatically" or with who filed them;
  - a "Simulate a scan" button for administrators;
  - then a browser test, docs, and a demo check.
- Then: S43 design orders, then S44 the new tooth chart. The old S44–S46 are dropped.

## Phase 2: finishing the core PMS

| Sprint | What it covers | Needs approval |
| --- | --- | --- |
| ~~**S39 Perio charting**~~ (done) | Gum measurements at six points per tooth, entered mostly by keyboard. Also bleeding, recession, mobility and furcation, compared with the last exam. | Voice perio charting is separate |
| ~~**S39b X-rays and photos**~~ (done) | Upload bitewings, periapicals, panoramics and intraoral photos, each tagged with type, teeth and date taken. A full-mouth series view. A viewer with zoom, brightness, contrast, invert and a ruler; notes and measurements stored apart from the image. Picking a tooth on the chart or 3D scan shows its X-rays, and a finding can point to the image it came from. Demo: one open dataset image, shown as a showcase patient's X-ray. | DICOM from real sensors; simulated AI second opinion |
| ~~**S40 Pre-filled notes**~~ (done) | Note templates, and a draft note pre-filled from the visit's findings, procedures and materials. | Ambient AI note drafting |
| **S41 Outside labs, reports, close the day** | Outside-lab cases in the same planner and risk view as in-house printing. Reports where each number opens the list of patients behind it and the action to take. A close-the-day screen that shows only what needs attention. Scan compression on upload. | None |

## Phase 3: SprintRay workflow

| Sprint | What it covers | Needs approval |
| --- | --- | --- |
| **S42 Scan inbox** | Incoming scans from a simulated ScanOS feed. The system suggests the patient and appointment, and a person confirms any doubtful or duplicate match. | None |
| **S43 Design orders** | Ordering a design from a treatment item, through AI Studio, SprintRay AI or Signature Design. Revisions and approvals stay on the case, so a changed design needs a new approval. | Showing the designed crown on the patient's scan |
| **S44 Tooth chart redesign** | A chart that looks like the ones in dental offices: each tooth drawn with its crown and roots, shown from the cheek side and from the biting surface, with fillings, crowns, missing teeth, implants and root canals drawn on the tooth itself. | None |

Dropped on 2026-12-19, by choice: material traceability (resin lots already exist), Smile Protection and remakes, LabConnect and Print & Ship (S41 covers outside labs).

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
