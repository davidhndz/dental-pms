# PMS review: gaps, friction and SprintRay opportunities

**Date** December 18, 2026
**Branch reviewed** `sprint/s27-chairside-3d`, plus the uncommitted work on real scans, click-to-select teeth and note-first findings
**Goal this review uses** Do most of what a flagship PMS does, and make it frictionless without losing function.

Nothing in this document has been built. It is a review and a proposed order of work.

## Summary

The product is strong where no flagship PMS is strong. It knows what a printed appliance needs, when a printer and person are free, whether a fitting visit is at risk, and how to present a case chairside with a real 3D scan. Its core patient, scheduling, charting, treatment and ledger flow works end to end.

It is thin where every flagship PMS is thick: insurance, patient communication, recall, perio charting, standard procedure codes, documents and reporting. A practice could not run on it yet. Most of these gaps are well understood, and several are better connected to a partner than built.

The ten changes that matter most, in order:

1. **Standard procedure codes (CDT) and fee schedules.** Every claim, estimate and report depends on them. Today the catalog uses internal codes such as `CROWN`.
2. **Insurance basics.** Carriers, plans and subscribers instead of two text fields, then automatic eligibility checks before the visit, claims built from completed procedures, and payments posted from electronic remittances (ERA).
3. **Recall and hygiene.** Recall due dates, a recall list and booking the next cleaning at checkout. This is the core revenue loop of a general practice and does not exist yet.
4. **Patient communication.** Appointment reminders and confirmations, two-way texting, and digital intake forms. Today notifications go only to staff.
5. **Perio charting, ideally by voice.** Every hygiene visit needs it. In 2026, voice perio is the norm at Dentrix Ascend, Denticon and Curve.
6. **One chart, two views.** The dental chart tab and the 3D scan tab both record findings. Make them two views of the same chart, so a tooth chosen on either one lights up on both.
7. **A complete ledger.** Families and guarantors, statements, payment plans posted to the ledger (today they are only recorded on the presentation), aging, and card or text-to-pay through a payment partner.
8. **Roles, audit and security.** Hygienist, assistant, office manager and billing roles; a searchable audit log; multi-factor sign-in. Required before any real patient data.
9. **The SprintRay loop, made real.** A scan inbox that attaches incoming scans to the right patient, design orders and approvals with revisions, and material lot traceability on each delivered appliance. Smile Protection activation at delivery.
10. **Tablet-first chairside.** The presentation, charting and scan views are used beside the chair. Tablet and touch layouts have not been verified.

## How to read "frictionless"

Each area below has two questions: what a flagship PMS does that we don't, and how to do it with fewer clicks, screens and handoffs than they do. These principles come from what already works well in this product:

- **One honest next step.** Show the button for the step that can run now, and the reason when it can't. Production already does this (`JobReadiness`). Extend it to visits, claims and recalls.
- **Do the paperwork as a side effect.** Completing a procedure already posts the charge. In the same way, it should queue the claim, update the chart and set the recall.
- **Capture once.** A tooth chosen on the scan, a finding, a treatment and a code should never be typed twice in two places.
- **Defaults from context.** The clicked tooth fills the form. Fill the appointment type from the treatment, the insurance estimate from the plan, and the recall interval from the patient's history.
- **The system proposes, a person approves.** The optimizer and the AI presentation already work this way. Keep that rule for eligibility, claims, messages and scheduling changes.
- **Fewer role switches for one person's work.** Each person gets a "my day" view of their next actions, rather than visiting five screens.

## What the system does today

| Area | What exists | Maturity |
| --- | --- | --- |
| Staff and security | Sign-in with three roles (administrator, front desk, clinical provider), CSRF protection, deactivation. Actions are attributed to staff. | Basic. No audit search, MFA or finer roles. |
| Practice setup | Hours, closures, providers, operatories, appointment types, procedure catalog, staff, appliances, printers, stations and staff qualifications. | Good |
| Patients | Registration, accent-insensitive search, demographics, medical history with alert counts by role, deactivation. | Basic. Insurance and responsible party are text fields, with no family or guarantor links. |
| Scheduling | Provider and operatory columns, day and week views, drag to move or resize, draft blocks, next available slot, overlap rules shared with manufacturing. | Good |
| Visit flow | Scheduled → checked in → in treatment → completed → checked out, plus cancelled and no show. | Good, with the handoffs split across roles. |
| Charting | Odontogram, exams, findings with history and amendments, note-only findings, surfaces. | Basic. No perio, primary teeth or standard condition codes. |
| 3D scan | STL, PLY and OBJ viewer, real Teeth3DS scans in the demo, click a tooth to select and highlight it, pinned notes and findings. | Ahead of most PMS products. |
| Treatment | Plans, items from findings, acceptance, a worklist of unscheduled accepted work, completion. | Basic. No phases, alternatives or insurance estimates on the plan. |
| Case presentation | Options (printed here, outside lab, in office, not now), demo benefits estimate, payment splits, signature, **Accept and book** in one step, optional Claude wording with a number guard. | Ahead of most PMS products. |
| Clinical notes | SOAP draft, signing and addenda. | Basic. No templates or dictation. |
| Billing | Charges from completed procedures, payments, adjustments, reversals with a reason, balance. | Basic. No statements, claims or payment processing. |
| Dashboard | Appointments, patient flow, accepted treatment waiting to be booked, production and collections for admins. | Basic |
| Manufacturing | Appliance orders, the production calendar and Kanban, an always-on planner with deadlines, reprints, a readiness check, simulated telemetry, resin and materials, unit economics against a lab. | Unique |
| Notifications | An in-app bell for staff, with optional ntfy and Resend channels that never carry patient names. | Staff only |

## Gaps against flagship PMS products

Benchmarks used: Dentrix Ascend, Open Dental, CareStack, Curve Dental and Denticon (Planet DDS), plus add-on platforms such as Weave and NexHealth that most practices bolt on. **Severity** is how much it blocks a real practice from using the product.

### 1. Insurance and revenue cycle — severity: blocking

| Flagship norm | Ours | Frictionless version |
| --- | --- | --- |
| Carriers, plans, subscribers and coordination of benefits, with plan-specific fee schedules and write-offs (all major systems) | Two text fields and a labelled demo benefits estimate | Model plans and subscribers properly. Read coverage from an eligibility response instead of typing it. |
| Real-time eligibility (270/271 transactions), now increasingly automated; Dentrix Ascend's Eligibility Pro and Curve's Eligibility+ in 2026 | None | Check every patient on tomorrow's schedule overnight. Show only exceptions, such as coverage ended or frequency limit reached, on the appointment. |
| Electronic claims (837D) through a clearinghouse, attachments, predeterminations and secondary claims (Open Dental, Dentrix and others) | None | Completing a procedure queues the claim, with a scrub check for missing tooth numbers, surfaces or attachments. Staff send a batch with one click. |
| Electronic remittance (ERA/835) that auto-posts payments (Open Dental integrates ClaimConnect and EDS) | None | Auto-post the clean ones, and put only mismatches in a short worklist. |
| Treatment plan insurance estimates | Demo estimate only | Use real plan data, and show estimates on the plan and in the presentation. |

**Build or connect:** connect. A clearinghouse such as DentalXChange (ClaimConnect) or Vyne handles eligibility, claims and ERA. We own the data model, the scrubbing rules and the worklist. Without CDT codes (gap 3), none of this works.

### 2. Patient communication — severity: high

| Flagship norm | Ours | Frictionless version |
| --- | --- | --- |
| Automated reminders and confirmations by text and email (all, often through Weave or NexHealth) | None | A confirmed reply updates the appointment itself. Staff see only who has not confirmed. |
| Two-way texting from the office number | None | One inbox tied to the patient record. Each message thread opens with the patient's next visit and balance. |
| Digital intake and medical history forms (NexHealth, CareStack, Curve Smart Forms) | Staff type the history | The patient fills the form on their phone before the visit. It lands as a proposed medical history update that the provider approves. |
| Online booking (CareStack, Weave, NexHealth) | None | Offer only the slots the scheduler and the production planner both allow, so a fitting is never booked before the appliance can be ready. |
| Waitlist, ASAP list and short-notice fills (NexHealth Waitlist, Open Dental ASAP) | None | This is the brainstorm's "Fill this opening" bet. Rank candidates by appointment fit and appliance readiness, with the reason for each. |
| Recall campaigns, review requests, text-to-pay | None | Covered under recall and billing below. |
| Patient portal | None | Start with a phone page per visit (forms, confirm, pay, view the presentation), not a full portal. |

**Build or connect:** use a messaging provider (for example Twilio) under a BAA, and build the workflows ourselves, because the value is in the link to the schedule and production. Texting has consent rules (TCPA) that need their own design.

### 3. Clinical — severity: high

| Flagship norm | Ours | Frictionless version |
| --- | --- | --- |
| CDT procedure codes on every procedure, plus fee schedules | Internal codes | Ship the CDT code set and map the catalog to it. A finding proposes the likely codes, so nobody searches a list. The ADA licenses CDT, so budget for it. |
| Perio charting with six-point depths, bleeding, recession, mobility and furcation | None (deferred) | Voice perio from the start. Planet DDS launched AI Voice Perio in February 2026, Dentrix Ascend and Curve have it, and Open Dental offers it through Bola AI. |
| Primary and mixed dentition | Universal 1 to 32 only | Add letters A to T, and allow either numbering system as a display preference. |
| Restorative charting of existing work (fillings, crowns, implants, root canals) with standard symbols | Five flags plus free notes | Keep the notepad. Add more quick flags (wear, fracture, watch, implant, root canal, sealant) and map each to a standard code when there is one. |
| Clinical note templates and auto-notes; ambient AI notes (Curve Notes+, Dentrix Ascend Voice Notes) | Free-text SOAP | Pre-fill the note from what already happened in the visit (findings, procedures, materials, anaesthetic). Optional ambient drafting that the provider signs. |
| E-prescribing, including controlled substances (Curve lists ePrescribe) | None | Connect a partner such as DoseSpot. Check medications against the medical history alerts. |
| Clinical images: 2D X-rays, intraoral photos, imaging bridges to DEXIS or Sidexis | 3D scans only | Bridge to the imaging software. Show X-rays next to the 3D scan on the same tooth. |
| AI X-ray findings (Pearl Second Opinion, Overjet), integrated into many PMS products | None | Partner, never build. These products are FDA-cleared devices. Show their findings as proposals on the chart, never as diagnoses. |
| Consent forms per procedure | Signature on the presentation only | Reuse the presentation signature for procedure consents, attached to the treatment item. |
| Lab case tracking for outside labs, with due dates on appointments (Dentrix Ascend, Open Dental, CareStack) | In-house production only | Treat an outside lab as another "printer" with a turnaround time, so the same planner and risk view cover both. |

### 4. Scheduling and recall — severity: high

| Flagship norm | Ours | Frictionless version |
| --- | --- | --- |
| Recall due dates, a recall list and a hygiene schedule | None | Checkout proposes the next cleaning in the recall interval. One click books it and texts the patient. |
| Hygiene visits with a doctor's exam inside them | One provider per appointment | Let a visit hold a hygienist block and a short doctor block, and show the exam call on the doctor's view. |
| Production goals and block scheduling | None | Reserve blocks for crowns or new patients. The planner already knows which blocks a printer can support. |
| Family appointments booked together | None | Arrives with family accounts. |

### 5. Billing and payments — severity: high

| Flagship norm | Ours | Frictionless version |
| --- | --- | --- |
| Family accounts with a guarantor | Responsible party is text | Link family members to one guarantor and one statement. |
| Statements, aging buckets and collections | Balance only | Text or email statements with a payment link. Aging on the dashboard. |
| Integrated card payments, text-to-pay and wallets (CareStack CS Pay, Weave) | Recorded payments only | Use a payment partner. Accept payment at checkout and in the presentation. |
| Payment plans and patient financing | Recorded on the presentation, not on the ledger | Post the plan to the ledger with scheduled installments. Offer third-party financing as a presentation option. |
| End-of-day reconciliation (day sheet, deposit slip) | None | One "close the day" screen that lists exceptions only. |

### 6. Reporting — severity: medium

Flagship products report production and collections by provider, treatment acceptance, hygiene reappointment, recall effectiveness, AR aging, claims outstanding and new patients. We have a dashboard and an excellent economics page for appliances.

**Frictionless version:** keep a small set of numbers that change behaviour. Each number opens the list of patients behind it, with the action to take, for example "12 accepted treatments not booked: book them".

### 7. Administration, security and compliance — severity: blocking for real data

| Flagship norm | Ours |
| --- | --- |
| Granular roles and permissions (hygienist, assistant, office manager, billing) | Three roles |
| A searchable audit log of who saw and changed what | Actions are attributed, but there is no audit search (deferred in the requirements) |
| MFA, SSO, session policies | Password sign-in |
| SOC 2 Type II (Dentrix Ascend markets it), backups, uptime commitments | A local demo |
| Multi-location, for DSOs (Dentrix Ascend multisite, Denticon) | One practice (deferred) |
| Document storage (IDs, referrals, EOBs) | None (deferred) |

### 8. Platform and access — severity: medium

- **Tablet and phone layouts** are unverified. The chairside presentation and the scan are most valuable on a tablet beside the chair.
- **Speed for heavy users.** There is no global search or keyboard shortcuts. A command bar (type a patient name, an action or a tooth) removes most navigation for front desk staff.
- **A public API and webhooks.** Open Dental publishes an API with event subscriptions. We need an integration boundary before connecting scanners, labs and SprintRay Cloud.

## Friction in what we already have

These are specific to the current product and are mostly small.

1. **Two places record findings.** The dental chart tab and the 3D scan tab use different forms for the same records. Merge them: one chart, with the odontogram and the scan as two views. Selecting tooth 19 on either highlights it on both.
2. **Treatment acceptance has two paths.** The presentation accepts and books in one step. The chart path needs the Treatments tab, then the worklist, then a booking. Use **Accept and book** everywhere.
3. **Visit handoffs bounce between screens.** Check-in, start, record procedure, note and checkout live on different screens for different roles. Give each role a "my day" list of their next actions. Checkout becomes one screen: collect payment, book recall, send the walkout summary.
4. **Payment plans don't reach the ledger.** A plan the patient signed for in the presentation should create the scheduled installments.
5. **Tooth numbers on unlabelled scans.** Real uploads still need the dropdown. The fix is tooth segmentation on upload, by a model trained on data like Teeth3DS or by the scanner's own export. Until then, the odontogram could act as a picker.
6. **Fixed lists.** Conditions and appointment types are fixed in code or seed data. Let the practice add quick flags without a release.
7. **Notes start empty.** The visit already knows its findings, procedures and materials, so the note should start with them.
8. **Settings are spread out.** Practice, directory, appliances, equipment and staff live in different places. A single setup checklist for a new practice would help onboarding.
9. **Patient profile has eight tabs.** Add a summary at the top: alerts, next visit, open treatment, balance, last scan and open production case, each one clickable.
10. **Large scans load in full.** A 20 MB OBJ downloads each time the tab opens. Convert scans to a compressed format (for example Draco-compressed glTF) on upload, and keep the original for export.

## SprintRay: what more of their workflow to bring in

Based on your [research profile](../SprintRay-Research-Profile.md), checked against SprintRay's support pages. The latest cloud release notes found are dated November 1, 2026. Nothing below assumes a public SprintRay API, which remains unverified. Each item should be built behind an adapter, simulated first, the way the printers are now.

| SprintRay piece | What it is | What the PMS adds | Already have |
| --- | --- | --- | --- |
| **Foundation scanner and ScanOS** | SprintRay's own intraoral scanner, with scan capture in the cloud dashboard | A **scan inbox**. A new scan arrives, the PMS proposes the patient and appointment it belongs to, and a person confirms any doubtful match. SprintRay's own Medit guide warns about duplicate patients, so this matching matters. | Scan upload and viewer |
| **Design Suite: AI Studio, SprintRay AI, Signature Design** | AI-assisted, automated or human design of crowns and appliances, with a review and approval step | Order a design from the treatment item. Track design status, revisions and approvals on the case. Show the proposed crown on the patient's own scan in the presentation. | A make-believe design stage |
| **Print Setup and printer queues** | Orientation, supports and nesting; approved designs go to the printer's queue | Our planner picks the printer and time. Send the job to that printer's queue, and read real progress back. | The planner and simulated telemetry |
| **Midas and capsule materials** | Capsule-based printing for definitive restorations, with multi-unit capsules previewed | Track capsules (material, shade, count), and plan with them like resin tanks. | One capsule press type in the seed |
| **Wash and cure (NanoWash, NanoCure, ProWash S, ProCure 2)** | Post-processing devices | Real station states in place of planned times. | Stations and planned steps |
| **Material certificates and lot numbers** | SprintRay shows a material certificate per print job | Record the material, lot and printer on each delivered appliance in the patient's record. Answer "which patients received lot X" in one search. | Resin bottles without lots |
| **Smile Protection** | Protection status on print jobs, activated from the material certificate, with claim filing | Activate at delivery. On a remake, open the original case, design and protection in one place. This is the brainstorm's "Handle a remake in one call" bet. | Reprints |
| **LabConnect and Print & Ship** | Partner labs that accept cases and can route designs back to practice printers; outsourced production | Make "outside lab" in the presentation a real route: send the order, track its status, and compare cost and date with printing here. The economics page already has the comparison. | Lab option in the presentation and economics |
| **SprintRay University and training** | Courses and onboarding | Link completed training to the staff qualifications that the planner already enforces. | Qualifications |
| **Consumables store** | Resins, capsules, tanks | When resin runs low, propose a reorder for a person to approve. | Low-resin warnings |

**The connecting idea:** the PMS knows the patient, the appointment and the money, and SprintRay knows the scan, the design and the print. The product's job is to make the case move between them with no re-typing, and to warn the front desk before a patient's visit is at risk. The parked "disruption agent", which handles a failed print from detection to a drafted patient message for approval, is the natural AI showcase on top of this.

## Proposed order of work

Effort is a rough guess: S is days, M is one to two weeks, L is several weeks.

**Foundations: needed before a real practice could trial it**

| Item | Effort | Why now |
| --- | --- | --- |
| CDT codes and fee schedules | M | Every claim, estimate and report needs them |
| Insurance data model (carriers, plans, subscribers) | M | Unblocks eligibility, claims and real estimates |
| Recall and checkout (book the next cleaning, collect payment) | M | The main revenue loop of a general practice |
| Roles, audit log, MFA | M | Required before real patient data |
| One chart, two views (merge the chart and scan forms) | S | Removes duplicate entry, builds on the work just done |
| Payment plans on the ledger, family accounts, statements | M | Closes the known ledger gap |
| Tablet layouts for presentation, chart and scan | S | Where chairside work actually happens |

**Flagship parity, done with less friction**

| Item | Effort |
| --- | --- |
| Reminders, confirmations, two-way texting (messaging partner) | M |
| Digital intake forms that become proposed history updates | M |
| Eligibility, claims and ERA through a clearinghouse | L |
| Perio charting with voice | L |
| Notes pre-filled from the visit, with optional ambient drafting | M |
| Payment partner: card, text-to-pay, financing | M |
| Outside-lab cases in the same planner and risk view | M |
| Reporting that opens the list behind each number | M |
| Command bar and keyboard shortcuts | S |

**The SprintRay track** (can run alongside, behind adapters)

| Item | Effort |
| --- | --- |
| Scan inbox with patient matching | M |
| Design orders, revisions and approvals on the case | M |
| Material lots and certificates on delivered appliances | S |
| Smile Protection activation and the one-call remake | M |
| LabConnect and Print & Ship as real routes in the presentation | M |
| Disruption agent for failed prints (parked idea) | M |

**Partner, don't build:** the clearinghouse, payments, texting, e-prescribing, AI X-ray reading and the CDT licence. The value we add is in connecting them to the schedule, the chart and production.

## Risks and open questions

- **Real patient data** brings HIPAA obligations, business associate agreements with every partner above, and a security review. The demo uses synthetic data only.
- **AI that suggests diagnoses** can become a regulated medical device. Keep AI to wording, drafting and proposals that a clinician approves, and use FDA-cleared partners for image findings.
- **Teeth3DS** is a research dataset. Check its licence before showing it outside a private demo.
- **SprintRay integration** depends on API access we have not confirmed. Build behind adapters with simulated sources until an official integration exists.
- **Texting and calling patients** need consent records and opt-out handling.
- **Vendor claims.** Most competitor features here come from vendor pages and press releases. They show what the market expects, not how well each one works.

## Sources

Competitor products and features:

- [Open Dental perio charting help](https://opendental.com/help254/perio.html) and [24.2 release highlights (Bola AI voice perio)](https://opendental.blog/software-update-stable-version-24-2-highlights/)
- [Open Dental ERA and clearinghouse tips](https://opendental.blog/boost-efficiency-and-productivity-open-dental-tools)
- [Open Dental lab cases](https://opendental.com/help254/workflowlabcases.html)
- [Dentrix Ascend features](https://dentrixascend.com/features) and [SOC 2](https://dentrixascend.com/features/soc2)
- [Dentrix Ascend lab case tracking release notes](https://learn.dentrixascend.com/release-notes-december-18-2019-prod-347/)
- [Dentrix Ascend: orthodontics, voice perio and eligibility verification at ADSO 2026](https://www.henryscheinone.com/about-us/press-release/dentrix-ascend-launches-orthodontics-voice-perio-and-expanded-eligibility-verification-at-adso-2026/)
- [CareStack platform](https://carestack.com/platform/), [integrations](https://carestack.com/dental-software/integrations) and [lab case management](https://carestack.com/dental-software/features/lab-case-management)
- [Curve Dental](https://curvedental.com/) and [Curve's voice-driven clinical AI suite](https://www.dentistrytoday.com/curve-dental-launches-voice-driven-clinical-ai-suite)
- [Planet DDS AI Voice Perio](https://www.planetdds.com/newsroom/planet-dds-introduces-ai-voice-perio) and [AI Voice Restorative Charting](https://www.planetdds.com/newsroom/ai-voice-restorative-charting/)
- [Becker's: how AI reshaped dentistry in 2026](https://www.beckersdental.com/ai-teledentistry/how-ai-reshaped-dentistry-in-2026-10-updates-to-know/)
- [Weave for dental](https://getweave.com/dental/) and [NexHealth two-way messaging](https://www.nexhealth.com/features/two-way-messaging)
- [Pearl Second Opinion](https://hellopearl.com/products/second-opinion) and [Second Opinion 3D](https://hellopearl.com/news/pearl-launches-second-opinion-3d-bringing-fda-cleared-3d-imaging-ai-to-general-dentists-for-the-first-time)

SprintRay:

- [SprintRay Cloud release notes](https://support.sprintray.com/cloud-release-notes)
- [Design Suite overview](https://support.sprintray.com/en_US/cloud-getting-started/sprintray-design-suite-overview) and [getting started with AI Studio](https://support.sprintray.com/cloud-getting-started/getting-started-with-ai-studio)
- [Cloud Design FAQ](https://support.sprintray.com/cloud-faq) and [What is Print & Ship?](https://support.sprintray.com/s/article/What-is-Print-and-Ship)
- [3DNext 2026 launch coverage](https://dentistry.co.uk/2026/12/10/sprintray-expands-beyond-3d-printing-with-connected-digital-dentistry-platform-unveiled-at-3dnext-2026/)
- [Midas software release notes](https://support.sprintray.com/en_US/midas-release-notes/midas-software-release-notes)
- [SprintRay research profile](../SprintRay-Research-Profile.md) and [product brainstorm](../PMS-Product-Brainstorm.md) in this repository
