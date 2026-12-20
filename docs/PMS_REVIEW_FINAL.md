# Final review: how this PMS compares, and whether it's ready for the challenge

Written December 19, 2026, on `sprint/s44-tooth-chart`. Compared against Dentrix Ascend, Open Dental, Curve Dental,
CareStack and Denticon, the systems most dental offices run.

## Bottom line

**Yes, this is enough to impress. Its risk is being too broad, not too small.** The brief
(`docs/DENTAL_PMS_LEAN_REQUIREMENTS.md`) asks for a 72-hour build and says success is "coherent workflows, persistent
data, consistent business rules, and an intuitive staff interface rather than maximum feature count". The project
meets that bar:
- the P0 workflow runs end to end;
- P1 (in-office printing) and P2 (the optimizer) are both built;
- it goes well beyond them into insurance, claims, payments, perio, X-rays, the scan inbox and design orders.

What could cost points isn't missing features. It's how the work is presented:
- a reviewer might not find the best parts in the time they spend;
- the README describes screens that have since changed;
- the work sits on a chain of sprint branches rather than `main`.

These are a few hours of work, listed at the end.

## Size and test evidence

| Measure | Value |
| --- | --- |
| Server code (C#, excluding migrations) | about 28,400 lines across 28 feature areas |
| Client code (TypeScript and React) | about 24,800 lines across 26 feature areas |
| Backend tests (xUnit with a real PostgreSQL in Testcontainers) | 180 tests in 42 files, all passing (1 minute 8 seconds) |
| Client unit tests (Vitest) | 44, passing |
| Browser tests (Playwright, Chromium, against the Docker demo) | 26 specs; 26 of 26 pass on a fresh demo after one test fix |
| Commits | 81, from December 16 to 19 |
| CI | `.github/workflows/ci.yml` builds and checks server, client and browser tests; never run on a hosted runner |

## Scorecard against flagship systems

"Flagship" is what Dentrix Ascend, Open Dental, Curve, CareStack or Denticon offer in 2026.

| Area | This PMS | Flagship norm | Verdict |
| --- | --- | --- | --- |
| Patients and families | Registration, accent-insensitive search, medical alerts by role, families and guarantors, digital intake | Same, plus patient portal | **On par** for a single office |
| Scheduling | Provider and operatory columns, drag to move and resize, find-a-time by weekday and time of day, To book panel (accepted treatment, recall, ASAP), production per provider against a daily goal, blocked time, appointment colours and patient flags | Same, plus online booking and multi-location | **On par**; find-a-time and the To book panel are as good as Ascend and Open Dental |
| Visit flow | Check in, seat, complete and check out, with the hand-offs split by role | Same | **On par** |
| Charting | Realistic tooth chart rendered from Open Dental's tooth models (side and biting views, roots, work coloured on the surface charted), primary and mixed teeth, findings with history, free notes, CDT codes | Same; Dentrix and Open Dental use the same style of chart | **On par**, and the chart now looks the part |
| Perio | Six-point depths, bleeding, keyboard entry, comparison with the last exam | Same, plus voice perio in a few products | **On par** |
| Imaging | 3D intraoral scans (Teeth3DS) with click-a-tooth selection; X-rays and full-mouth series (DenPAR) with tooth numbers; one shared note per tooth across chart, scan and X-ray | 2D imaging bridges (DEXIS, Sidexis), DICOM, AI second opinion | **Different**: we're ahead on 3D and on linking everything to the tooth, behind on capture devices and DICOM |
| Treatment and presentation | Plans from findings, alternatives, chairside presentation with options, estimate, signature, and **Accept and book** in one step | Plans, phases, estimates, e-signature | **Ahead** on chairside flow |
| Clinical notes | SOAP pre-filled from the visit's facts, signing, addenda | Templates, auto-notes, ambient AI in Curve and Ascend | **Close**; ambient AI is on the approval list |
| Insurance | Carriers, plans, subscribers, coverage and coordination of benefits, fee schedules, estimates | Same, plus real-time eligibility (270/271) | **On par in data**, simulated for eligibility |
| Claims | Claim lifecycle, attachments, receive, settle and close; simulated clearinghouse | Real 837D, ERA (835) auto-posting | **Model complete, connection simulated** |
| Payments and ledger | Family ledger, aging, payments with request IDs so double taps don't double-charge, pay links, close the day | Integrated card processing, text-to-pay, financing | **Model complete, processor simulated** |
| Communication | Staff messaging and patient message threads, reminders and confirmations modelled | Two-way SMS through Weave or NexHealth | **Simulated**; a real texting service is on the approval list |
| Labs | Outside lab cases with due dates tied to appointments | Same | **On par** |
| Reports | Production, collections, aging, close the day | Hundreds of standard reports plus custom ones | **Behind**, but enough for a demo |
| Security and audit | Roles and permissions, CSRF, MFA, audit log (including MFA changes), concurrency versions on edits | Same, plus HIPAA hosting, BAAs, SSO | **Good for a prototype**; not hosted or certified |
| E-prescribing | None | DoseSpot and similar | **Missing**, on purpose |

## Where this PMS is ahead: the SprintRay story

No flagship PMS has these. They are the parts a SprintRay reviewer will care about most.

1. **One schedule for chairs, people and printers.** Appointments and print jobs share one reservation table with a
   database overlap constraint, so a crown fitting can't be booked before the printer, the operator and the
   wash-and-cure station can make it.
2. **The production planner and optimizer.** It plans every waiting case against deadlines, shows the proposal before
   anything is booked, and expires the proposal when the plan changes.
3. **Simulated printers that behave like real ones.** They report progress, resin use and failures, hold the printer
   until it's physically cleared, and support a one-click reprint.
4. **Scan inbox.** Scans from the scanner are matched to the patient by name and birth date. Clear matches are filed
   automatically, and every other scan waits for a person, with the reason explained in plain words.
5. **Design orders with revisions.** AI Studio, SprintRay AI or Signature Design, with numbered revisions and send-back
   notes. An approval belongs to the exact revision the dentist saw, and nothing prints from a design that wasn't
   approved.
6. **Chairside presentation into a same-day print.** Pin a finding on the 3D scan, present the options, and one
   accept books the visit and the print.
7. **Economics.** The cost of printing in the office against sending to a lab, per appliance.

That is a coherent product argument: the PMS is where SprintRay's printing workflow belongs, not an add-on beside it.

## Honest gaps a reviewer may probe

- **Integrations are simulated:** clearinghouse, eligibility, card processing, texting and printers. That fits the
  brief ("do not build external integrations"), but say so up front rather than letting a reviewer discover it.
- **Single practice, single time zone, English only.** These are scoped out in the requirements.
- **No hosted deployment or HIPAA posture.** It's a local Docker demo with synthetic data.
- **Reports are thin** compared with Dentrix or Open Dental.
- **Tablet layout isn't verified**, and chairside use is often on a tablet.
- **Licences are now part of the story:**
  - The tooth pictures are AGPL v3 (credited in `src/client/public/teeth/NOTICE.md`).
  - Teeth3DS is under a research licence and is not committed.
  - DenPAR is CC BY 4.0 and credited.
  - A reviewer who checks licences will find these handled, but the AGPL choice should be mentioned in the README.

## Risks for the challenge, and fixes

| Risk | Why it matters | Fix (effort) |
| --- | --- | --- |
| Too much to see in a short review | Reviewers often spend 20 to 30 minutes, and the strongest parts (planner, scan inbox, design orders, chairside accept) are several clicks deep | A 5-minute demo script at the top of the README: the P0 path, then the four SprintRay moments, with which account to use (1 hour) |
| README is out of date and dense | It still mentions the Dashboard and the Treatments worklist, which are now Today and the To book panel, and it's one long block of prose | Rewrite as: what it is, run it, demo script, architecture in 10 lines, what's simulated, licences (1 to 2 hours) |
| Work isn't on `main` | `main` stops at December 18; 45 commits sit on chained sprint branches. A reviewer cloning the repository sees an older product | Merge `sprint/s44-tooth-chart` into `main` (fast-forward) once you're happy with it (minutes) |
| "Maximum feature count" reading | The brief explicitly prefers depth over breadth | Lead with the P0 workflow and the rules that keep it consistent (one charge per procedure, approval tied to a revision, request IDs against double charges, overlap constraints), then show breadth as a bonus |
| CI never run on a hosted runner | The README says so; a green badge is cheap credibility | Push to a private GitHub repository and let the workflow run once, if you're allowed to host it (30 minutes plus run time) |
| First start is slow and large | The Docker build and seed take minutes, and the scan and X-ray datasets aren't in the repository | Say in the README what works without the datasets (everything, with fallbacks) and how long the first start takes |
| Timebox | The brief says 72 hours, and the first commit was December 16 | Check your submission deadline; if it's close, do only the README, demo script and merge |

## Recommendation

1. Stop adding features. The product is broad and coherent enough.
2. Spend the remaining time on presentation:
   - a README with a 5-minute demo script;
   - a "what's simulated and why" section;
   - a licence section;
   - an architecture diagram that tells the shared-schedule story.
3. Merge to `main`, run the full test suites once more on a clean clone, and record the counts in the README.
4. If time allows, record a 3-minute screen video of the demo script; it guarantees the reviewer sees the best parts.
