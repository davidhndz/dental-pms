# Dental PMS — Lean Product Requirements

**Context:** 72-hour software engineering challenge for a dental 3D-printing company  
**Product:** Staff-facing, single-practice general dental practice management system  
**Status:** Requirements only; no implementation authorized by this document

## 1. Objective

Build a small but fully functional dental PMS that supports an end-to-end patient workflow. Establish a foundation for differentiating the product through coordinated appointment, provider, staff, and in-office 3D-printing scheduling.

The PMS is the primary deliverable. Printing is a separately scoped extension, not a prerequisite for ordinary dental care or billing. The core application must work without any printers, external services, or printer-specific configuration.

A successful submission demonstrates coherent workflows, persistent data, consistent business rules, and an intuitive staff interface rather than maximum feature count.

## 2. Priorities and scope control

| Priority | Meaning | Delivery gate |
|---|---|---|
| P0 | Working general dental PMS | Complete and demonstrate first |
| P1 | In-office print production and coordinated scheduling | Begin only after the P0 workflow is stable |
| P2 | Optimization and decision support | Attempt only after P1 is functional |

Extension-ready requirements marked **EXT** are part of P0 where explicitly indicated. They require clean relationships and small amounts of useful scheduling data, not a generalized scheduling framework or speculative infrastructure.

Do not build external integrations, advanced clinical modules, or optimization infrastructure merely to prepare for later expansion. Do not introduce a separate application for printing.

All demonstration data must be synthetic. This is a prototype, not a validated clinical or production-compliant system.

## 3. Core workflow (P0)

1. Receptionist registers a patient and records essential medical alerts.
2. Receptionist schedules an appointment with an available provider and operatory.
3. Patient arrives and is checked in.
4. Provider opens the patient chart and records a finding.
5. Provider creates a treatment item from the procedure catalog.
6. Staff records patient acceptance and schedules the treatment.
7. Provider performs and records the procedure and signs a visit note.
8. Procedure completion produces one financial charge and updates applicable chart information.
9. Receptionist records a payment and checks the patient out.
10. Dashboard reflects appointment activity, production, collections, and balances.

The examination and treatment may occur in separate visits or, when appropriate, the same visit. Booking and production must not be confused with clinical completion.

## 4. P0 — Core PMS functionality

### 4.1 Staff access and practice configuration (AUTH, CFG)

- AUTH-01: Authenticate staff and enforce permissions on protected backend operations.
- AUTH-02: Support three roles: administrator, front desk, and clinical provider. Front desk manages patient administration, appointments and payments; clinical providers record findings, authorize treatment and sign notes; administrators manage configuration and reporting. Administrative status alone does not grant clinical signing authority.
- AUTH-03: Securely store credentials; attribute significant changes to the acting user.
- CFG-01: Maintain providers, operatories (chairs or treatment rooms), appointment types, procedure catalog, operating hours, and practice timezone.
- CFG-02: Record provider working hours and unavailable periods. Inactive providers and operatories cannot be booked for new appointments.
- EXT-01: Represent staff identities separately from their scheduling availability and responsibilities so future print operators may be assigned without granting clinical permissions. Initial availability need only be implemented for providers; non-provider staff availability can be added in P1.

Acceptance: A front desk user cannot sign a clinical note. An authorized provider can complete a procedure. Configuration changes preserve historical records. Demo staff accounts are available.

### 4.2 Patient management (PAT)

- PAT-01: Register, search, view, edit and deactivate patient records; preserve historical data.
- PAT-02: Store name, unique identifier, date of birth, contact details, responsible party when applicable, and primary provider.
- PAT-03: Record essential medical history, allergies, medications, and clinician-entered alerts. Display prominent alerts during clinical workflows.
- PAT-04: Provide a patient profile with overview, appointments, dental chart, treatments, notes and billing. Display the next appointment and authorized balance.
- PAT-05: Support a minimal manually entered insurance carrier/member reference if needed; no benefit calculation or claim processing is required.

Acceptance: A receptionist can register a patient and immediately schedule a visit. A provider can open the same patient's profile and see relevant clinical alerts and prior activity.

### 4.3 Appointment scheduling and patient flow (SCH)

This is the most important shared capability for the PMS and future printing extension.

- SCH-01: Calendar supports daily viewing by provider or operatory, navigation across dates, and appointment creation, editing, cancellation and rescheduling. A weekly view is optional.
- SCH-02: Each appointment records patient, provider, operatory, appointment type, start time, end time, status and optional treatment references.
- SCH-03: Appointment types have configurable default durations. Staff can override the duration for a specific visit.
- SCH-04: Reject overlapping bookings for the same patient, provider or operatory, and bookings outside configured provider availability. Enforce conflicts at the backend, including concurrent booking attempts.
- SCH-05: Use half-open time intervals: two bookings overlap if existing start < requested end AND existing end > requested start. Adjacent bookings are permitted. Cancellation releases reserved capacity; rescheduling excludes the original appointment from its own conflict check.
- SCH-06: Support Scheduled → Checked In → In Treatment → Completed → Checked Out. Also support Cancelled and No Show. Validate status changes and retain actual arrival, treatment start and end times.
- SCH-07: Display today's appointments, waiting patients, and patients in treatment. Clinical completion of a visit does not implicitly complete every planned procedure.
- SCH-08: Link accepted treatment items to appointments; cancellation returns incomplete eligible items to the accepted, unscheduled state.
- EXT-02: Keep scheduled and actual timestamps distinct; preserve resource IDs and treatment associations. Initially reserve the provider, patient and operatory for the full appointment. Do not implement minute-by-minute appointment segmentation in P0.
- EXT-03: A treatment can require a future visit, and appointment time is not the same thing as a treatment deadline. Preserve links so an extension can coordinate earlier production tasks with later delivery appointments.

Acceptance: Staff can create, reschedule and cancel an appointment. Overlapping appointments are rejected; check-in changes the waiting queue. The schedule works without any printers.

### 4.4 Dental chart (CHR)

- CHR-01: Interactive two-dimensional odontogram for the 32 permanent teeth using US Universal tooth numbering. Each tooth is individually selectable.
- CHR-02: Allow clinical providers to record tooth-specific findings, including optional applicable surfaces, condition, note, author and timestamp.
- CHR-03: Support at least documented decay, existing restoration, crown and missing tooth. Distinguish existing findings, planned procedures, completed treatment and unexamined teeth. Unexamined does not imply healthy.
- CHR-04: Allow a selected tooth/finding to initiate a treatment item. Maintain historical findings rather than overwriting them when treatment changes.
- CHR-05: Include an understandable chart legend and patient-right/left orientation; do not rely solely on color.

Acceptance: Provider records a finding on tooth #30, associates a treatment item and later records its completion with an updated chart and retained history.

### 4.5 Procedure catalog and treatment planning (TRT)

- TRT-01: Maintain a small configurable catalog (approximately 8–12 demo procedures) with code, name, fee, duration and tooth/surface applicability where appropriate. Include examinations, cleaning, restoration, crown, extraction and at least one demonstrative appliance-related workflow.
- TRT-02: Create a patient treatment plan containing one or more items referencing a procedure and optionally a tooth, surface and clinical finding. Snapshot the quoted fee.
- TRT-03: Support individual item states: Proposed, Accepted, Scheduled, Completed, Declined and Cancelled. Record patient decisions and the responsible user. Accepted items without appointments are identifiable.
- TRT-04: Schedule accepted items, preserve their appointment references, and allow a provider to record performed procedures. Also allow a provider to record routine unplanned services actually performed during a visit.
- TRT-05: Completion records provider, visit and actual completion time, applies relevant clinician-confirmed chart changes, and generates one charge. Repeated completion must not produce duplicate charges. Related writes must be consistent.
- EXT-04: Catalog identity, procedure duration, patient treatment item and delivery appointment relationships must be stable enough for a future print requirement to reference them. A procedure may optionally require an appliance or fabricated item, but not every instance of that procedure must use printing. In P0, no print dependency or fabrication record is necessary.

Acceptance: Accepted treatment can be booked; completing a billable procedure updates the treatment, clinical history and ledger exactly once. Fees are not posted on proposal or acceptance.

### 4.6 Clinical notes (CLN)

- CLN-01: Create draft visit notes with subjective, objective, assessment and plan fields or an equivalent structured note.
- CLN-02: Associate notes with the patient, encounter and author.
- CLN-03: Authorized clinical providers can sign notes. Preserve signed content; corrections use dated, attributed addenda.

Acceptance: A provider signs a note that persists in the patient's history. Unauthorized signing and direct editing of signed notes are rejected.

### 4.7 Billing (BIL)

- BIL-01: Use a patient ledger containing charges, recorded payments, and corrective adjustments or reversals. Store monetary values with decimal precision.
- BIL-02: Generate one charge for each completed billable procedure using its agreed fee. Do not bill scheduled or merely proposed treatment.
- BIL-03: Front desk records a payment amount, method, date, and user; calculate the patient balance from ledger entries.
- BIL-04: Preserve posted transactions. Corrections require an attributable adjustment/reversal and a reason.
- BIL-05: Display an itemized account history and outstanding balance. Record demo payments only; never collect raw card credentials.

Acceptance: A $250 charge and $100 payment yield a $150 balance. Repeating procedure completion does not duplicate the charge. Reversal restores the appropriate balance.

### 4.8 Dashboard (DSH)

- DSH-01: Show today's schedule, waiting queue, visits in treatment and completed visits.
- DSH-02: For authorized users, show daily completed procedure value (production), recorded net payments (collections), and total outstanding positive balances.
- DSH-03: Provide an actionable list of accepted unscheduled treatment items, linking directly to patient records or scheduling.
- DSH-04: Calculate values from persisted records; never substitute hardcoded demonstration metrics.

Acceptance: Check-in updates patient flow; procedure completion updates production; payment updates collections and balance independently.

## 5. P0 — Required domain boundaries

These are logical relationships rather than mandated tables, frameworks, or deployment structures.

| Concept | Meaning |
|---|---|
| Patient | Shared identity for all care and financial records |
| Staff user | Authenticated actor and role |
| Provider | Clinical resource with availability |
| Operatory | Appointment resource |
| Appointment | Planned patient visit and reserved resources |
| Encounter | Actual visit activity; may initially be represented by appointment timestamps |
| Tooth finding | Clinician-recorded observation |
| Procedure catalog item | Reusable procedure definition, duration and fee |
| Treatment item | Patient-specific planned clinical service |
| Completed procedure | Actual performed service |
| Clinical note | Authored visit documentation |
| Ledger entry | Financial transaction |
| Print job (P1 only) | Production work for a patient treatment item |

A treatment item is not an appointment, a clinical finding, a completed procedure, or a charge. A print job is not a clinical procedure or an appointment. A provider may also operate a printer if assigned the relevant responsibility; that does not mean all print operators are clinical providers.

Preserve IDs, relationships, time intervals and status transitions so the printing extension can consume existing information without moving or duplicating patient records.

## 6. P1 — Differentiator: in-office print workflow

Activate this scope only after the P0 demonstration passes. It is an operational scheduling and tracking extension, not a printer controller, slicer, device validation or clinical design tool.

### 6.1 Production resources (PRN)

- PRN-01: Register one or more printers with name, availability, unavailable/maintenance intervals, and optional compatibility tags.
- PRN-02: Identify staff who are authorized to perform print-related tasks; configure their availability. Reuse existing staff identities.
- PRN-03: Create a fabrication requirement for a specific accepted treatment item. Associate one or more print jobs with that requirement and an optional delivery/fit appointment.
- PRN-04: Capture an operator-entered estimated printer duration, setup duration, post-processing duration, and required-by time or delivery appointment. Estimates are editable and not guaranteed.
- PRN-05: Distinguish active staff work from machine occupancy. A long print need not reserve a staff member for its entire duration.
- PRN-06: Maintain a print job state: Queued, Scheduled, Setup, Printing, Awaiting Unload, Post-Processing, Ready; also support Failed and Cancelled. Record planned and actual times, assigned printer and responsible staff.
- PRN-07: Track prerequisites explicitly: design/input approved or ready, printer compatible, setup before print, print before unloading, required post-processing before readiness. Staff must confirm completion and readiness; clinical suitability is not inferred by software.
- PRN-08: A failed print is retained in history. A replacement job can be queued without treating fabrication or clinical treatment as completed.

### 6.2 Coordinated scheduling (PCS)

- PCS-01: Provide a production queue/timeline displaying printer commitments, required-by times, job statuses and staff touch tasks.
- PCS-02: Reserve a compatible printer for its occupation interval, including setup and waiting for unloading where modeled. Prevent double booking.
- PCS-03: Reserve qualified staff only for assigned active tasks, and check against their availability, clinical appointments and other staff tasks. If unloading happens later, show the printer as occupied until the planned release.
- PCS-04: Respect staff and printer operating-hour rules separately. Unattended printing across closed hours is disallowed unless explicitly configured as permitted for the demonstration; actual device safety remains outside application scope.
- PCS-05: Link a fit/delivery appointment to its fabrication requirement. Flag a conflict if the predicted ready time exceeds the appointment time or the job is not ready by the time of the visit.
- PCS-06: Allow authorized staff to reschedule production and review affected patient appointments. Do not silently alter confirmed patient visits.
- PCS-07: Show late, blocked, failed and at-risk production work, with the reason. Clearly distinguish predicted from actual readiness.

Acceptance: A job can be planned against a printer and staff shifts, staff are free for other work during machine-only printing, the next job cannot occupy a still-blocked printer, and a delayed job flags its dependent patient appointment. Ordinary appointments continue to function independently.

## 7. P2 — Resource optimization and decision support

Build only after a functional print workflow exists. Recommendations must be explainable, reviewable and subject to explicit staff approval.

- OPT-01: Recommend feasible start times and resource assignments for queued jobs based on duration, dependencies, staff calendars, printer availability, compatibility, and delivery deadlines.
- OPT-02: Prioritize avoiding missed required-by times. Among feasible alternatives, prefer reduced printer idle time and reduced waiting for staff handoffs; do not pursue utilization at the expense of patient commitments or operating constraints.
- OPT-03: If no feasible option exists, explain the limiting resource or time constraint and identify alternatives for staff review.
- OPT-04: Recalculate suggestions when print duration changes, staff availability changes, a booking changes or a job fails. Preserve manually fixed commitments unless staff approves changes.
- OPT-05: Display predicted completion, deadline slack, printer occupation and active printing time. If showing utilization, define denominator as available configured printer time in the selected period and distinguish printing from setup/unload blocking.
- OPT-06: Return ranked recommendations or a feasible plan; do not claim mathematical global optimality unless independently demonstrated.

An optimization algorithm, AI service or solver is not a requirement for P0 or P1. A deterministic feasible-slot search is sufficient to demonstrate P2.

### Illustrative differentiating demo

Times and durations below are fictional scheduling inputs, not production parameters for any dental device.

| Activity | Planned time | Resource |
|---|---|---|
| Job A setup | 08:00–08:15 | Printer 1 + trained staff |
| Job A autonomous print | 08:15–10:15 | Printer 1 |
| Staff unavailable for unload | 10:15–10:30 | Staff attending another task |
| Job A unload | 10:30–10:40 | Printer 1 + trained staff |
| Job A post-processing | 10:40–11:10 | Staff / separate work area |
| Job B setup and print | 10:40–12:10 | Printer 1; different available staff for setup |
| Patient A delivery visit | 13:00–13:30 | Dentist + operatory |

The printer remains occupied until 10:40, even though printing ends at 10:15. Post-processing can overlap another print when separate staff and work resources are available. The dentist is not reserved throughout production. If Job A's estimated readiness changes to after 13:00, the application flags the delivery visit and gives staff feasible alternatives if available. It must not automatically reschedule the patient or mark an appliance clinically approved.

## 8. Interface scope

| Core navigation | Function |
|---|---|
| Dashboard | Daily operations and summary metrics |
| Schedule | Resource-aware appointment calendar |
| Patients | Search and patient-centered chart/notes/treatment/billing |
| Treatments | Accepted unscheduled treatment worklist |
| Settings | Providers, operatories, hours, procedure catalog |
| Print production (P1) | Print queue, machine timeline, deadlines and staff tasks |

Billing can remain inside the patient profile; a separate reporting suite is unnecessary. Prioritize the patient workspace, the calendar and the print production timeline over extra pages. Show authorization-aware controls, validation, loading/empty/error states and clear status indicators.

## 9. Data integrity and security

- Persist core data and preserve record history; use synthetic demonstration information.
- Enforce authentication and role-based access at the backend, not only in the interface.
- Validate dates, references, lifecycle transitions, monetary inputs and resource conflicts.
- Make repeated procedure completion safe; guarantee consistency between clinical completion and billing.
- Attribute clinical, scheduling and financial actions to staff. Full audit search UI is deferred.
- Keep secrets out of source control. Avoid logging sensitive information unnecessarily.
- Do not implement autonomous diagnosis, fabrication approval, or clinical decision-making.
- Do not claim HIPAA compliance, medical-device validation, or production readiness.

## 10. Acceptance gates

| ID | Scenario | Required result |
|---|---|---|
| A01 | Register patient, search and book | Records persist and are linked |
| A02 | Attempt provider/chair/patient double booking | Conflicting booking rejected |
| A03 | Check in and begin visit | Queue and statuses update |
| A04 | Chart a finding, propose and accept treatment | Persistent clinical history and accepted unscheduled item |
| A05 | Schedule and cancel accepted treatment | Item returns to unscheduled worklist |
| A06 | Complete a $250 service twice | One completed service and exactly one $250 charge |
| A07 | Sign note, attempt modification | Signed content preserved; addendum available |
| A08 | Record $100 payment | $150 balance; correct collections and unchanged production |
| A09 | Attempt unauthorized clinical signing | Backend rejects operation |
| A10 | Restart application | Records and metrics remain consistent |
| B01 (P1) | Plan two print jobs on one printer | No overlapping printer occupation |
| B02 (P1) | Operator busy at print end | Delayed unload blocks printer; clinical calendar respected |
| B03 (P1) | Production cannot meet delivery appointment | Visible risk with reason; patient booking remains unchanged |
| C01 (P2) | Compare possible print slots | Feasible recommendation with predicted readiness and explanation |
| C02 (P2) | Job fails or staff becomes unavailable | Recommendation updates; unresolved conflicts shown |

P0 is complete only when A01–A10 pass and the core workflow can be demonstrated without printers. P1 and P2 are independently evaluated and may be omitted if time expires.

## 11. Seed data

Provide enough synthetic data to make core workflows immediately usable: roughly 10–15 patients, two clinical providers, one front desk staff member, one administrator, two or three operatories, 8–12 procedure types, a populated daily schedule, and a few chart findings, treatment items, signed notes and ledger entries. For P1, add two printers, staff availability, a handful of jobs with different durations and deadlines, and at least one patient delivery appointment. All metrics derive from those records.

## 12. Explicitly deferred

- Full insurance management, benefits estimation, eligibility and claims.
- Advanced periodontal or primary dentition charting; clinical image management.
- Advanced analytics, patient portal, reminders, recall campaigns, document upload and general waitlists.
- Multi-location/multi-tenant operation, inventory, payroll and external accounting.
- Actual payment processing, printer APIs, remote printer control, hardware telemetry, slicing, CAD/STL editing, device-specific process settings, batching or material inventory.
- Automated clinical recommendations and autonomous appointment changes.

## 13. Execution boundaries for agents

- Implement P0 before activating P1 or P2, preserving the stated extension boundaries.
- Prefer functioning vertical workflows and tested business rules over breadth or simulated screens.
- Preserve requirement IDs and identify assumptions rather than inventing clinical or device rules.
- Keep the printer extension integrated with the core patient, treatment, staff and appointment records.
- Do not add a technology stack, architecture pattern, third-party integration or new feature merely because it could be useful later.
- If the 72-hour constraint requires a cut, remove P2 first, then P1 complexity, then optional P0 presentation depth; preserve the P0 acceptance workflow.

**Product distinction:** A dental PMS that coordinates care delivery with in-office manufacturing capacity, rather than a printer dashboard or generic scheduling application with unrelated dental screens.
