# Implementation decisions

- Use Docker Desktop for the local PostgreSQL service. The .NET 10 SDK can be used from an isolated tool directory for development and is supplied by the container build for evaluator startup.
- Use Codex for S01. The selected session model and available allowance are not exposed in the workspace.

## S02 patient workspace

- Generate an immutable patient number at registration. Search matches patient numbers or normalized name terms in any order and ignores case and diacritics.
- Front desk sees the count of active clinical alerts and can manage its own unreviewed patient-reported entries. Administrators can also see the text of active alerts. Active clinical providers can view the full record, revise entries, and confirm clinical review. A revision retains the original entry and records the author and time.
- Weekly hours use practice-local wall time. The availability editor accepts explicitly offset timestamps for individual unavailable periods, and the API stores UTC instants. Booking uses this configuration starting in S03.

## S03 appointment scheduling

- P0 reserves the patient, clinician's existing staff resource, and operatory for the entire appointment. Adjacent intervals can share a boundary. Cancellation and no-show release capacity, and completed visits retain their planned reservation history.
- Booking checks practice hours, provider hours, unavailability, active records, and existing bookings. Rescheduling locks the old and new resources in UUID order. PostgreSQL independently enforces the overlap invariant. Practice-hours and resource configuration updates reject changes that would invalidate an upcoming appointment.
- The assigned active provider starts and completes the clinical visit. Front desk can check in and out. Scheduled and actual timestamps are stored separately.

## S04 dental chart and treatment planning

- Only staff with an active clinical provider mapping can access the dental chart or create treatment proposals. Staff who coordinate scheduling see the procedure, estimated duration, status, and appointment link. Clinical plan names, tooth and finding details, and quoted fees are limited to active clinical providers in the treatment view.
- A finding revision is a new attributed record linked to the previous finding. A resolution keeps the original condition and surfaces, and current chart projections exclude superseded or resolved findings. Examinations are recorded separately.
- Each proposal snapshots the catalog name, fee, and duration. Staff record acceptance, decline, or cancellation as attributed decisions. Catalog changes leave existing quotes intact.
- Treatment assignment and release share the appointment transaction and the patient resource lock. Omitting treatment IDs on reschedule retains the active links. An explicit selection can release or add eligible items. Once an appointment has treatment history, it retains the same patient. Cancellation and no-show retain the historical link and restore scheduled items to the accepted, unscheduled worklist.

## S05 procedure completion and ledger

- The assigned active provider records procedures during an in-treatment visit. A planned procedure uses the accepted quote. An unplanned procedure captures the active catalog fee at completion. An accepted unscheduled item can be linked to the current visit as part of the same transaction.
- Completion, the optional provider-confirmed finding revision, and the charge are committed together. A zero-fee procedure has no charge. A matching request ID returns the original completion, and a unique treatment-item reference blocks a second completion even with a new request ID.
- PostgreSQL enforces one charge per procedure, one reversal per payment, valid source amounts, and immutable posted ledger rows. Staff correct the balance with new attributed entries. Ledger API values are decimal strings, and a negative account balance represents a credit.
- Payments without an explicit date use the recording time. An explicit earlier date is interpreted in the practice timezone, alongside the separate recorded-at timestamp.

## S06 visit notes and dashboard

- Each encounter can have one SOAP note. The assigned active provider drafts and signs it. Active clinicians can read signed notes and append attributed corrections. Draft visibility and edit permissions stay with the author. Signing checks the saved draft version.
- PostgreSQL rejects changes to signed notes and updates or deletes of addenda. The note remains the original signed record after an addendum. Matching addendum retries return the original correction.
- The dashboard groups visits, production, and collections by the practice timezone. Production uses actual completion timestamps. Net collections subtract payment reversals by ledger date. Outstanding totals add positive patient balances. Only administrators receive practice-level financial results.
- The synthetic completed-visit seed uses a separate appointment in a previously open, unreserved slot and stable IDs. It gives the demo a signed note and ledger history while preserving existing records.

## S07a calendar usability

- The calendar shows one column per provider or operatory without a paid FullCalendar resource view. Each column is a day of a fixed virtual week (starting 2001-01-01), and only wall-clock time and column index are read back from drag, resize and click events. The real date comes from the page, and the time is converted with the practice timezone. A repeated or skipped local time is rejected before the request. The server still decides hours, conflicts and versions. The view is limited to seven columns.
- Closed and unavailable time is shaded from the practice and provider weekly hours returned with the scheduling options. One-off exceptions are still enforced on save but not yet drawn. The time axis spans practice hours, widened for any appointment outside them.
- Drag and resize reuse the existing reschedule request with the appointment's version. A rejected change reverts on screen and shows the server's reason. Only scheduled appointments are draggable.
- Booking and visit details open in a non-modal side drawer so the calendar stays visible. Appointment type has no default: the old default was the first type alphabetically, which silently booked the wrong type.
- The client caches the CSRF token and refreshes it once after a rejection. The server rejected the original request before running it, so the retry cannot repeat a change.
- Deviation from the SAD: the UI uses hand-written CSS with Tailwind imported, not shadcn/ui components, and no Recharts. Not changed in this sprint.

## S07b week view and next available

- Next-available suggestions come from a read-only search that repeats the booking rules in memory. It does not reserve anything, so booking stays the only authority. It starts from the later of now and the requested time, steps in 15 minutes from each opening time, and returns the first provider and operatory that are free. A skipped or repeated local hour is never suggested.
- The week view shows one provider or operatory and uses real dates, unlike the day view's virtual columns. Days with no practice hours are hidden unless they hold an appointment.

## S13–S15 appliance ordering

- Production and the fitting visit are planned together, because the print must finish before the fitting and the fitting needs an open provider slot afterwards. The plan is a read-only preview. Confirm commits everything in one transaction or nothing, and a stale plan is rejected rather than partly applied.
- Confirming records patient acceptance when the item is still Proposed, and the screen says so. Acceptance is not skipped.
- Uploading a scan counts as input confirmed. Scans are stored in PostgreSQL (`bytea`, 50 MB limit) for the prototype. No object storage.
- Each appliance has one profile (material, workflow tag, durations, buffer). A workflow tag names a validated combination of indication, material, printer and post-processing, so the optimizer is unchanged.
- Equipment and materials are synthetic and modelled on SprintRay product families by label only. Durations are placeholders that administrators edit.
- Reprint reuses the failed attempt's estimates and the same optimizer. If no slot exists the attempt stays queued and says why.

## S16–S18 production board

- Production is organised around the appliance the patient is owed, not around print attempts. One case per treatment item, with a stage in office words. Attempts, requirement versions and workflow tags move into an Advanced section in the case drawer.
- The calendar shows printers only. Staff and station occupancy appear as text on the case ("Unload by Practice Administrator, 3:10 PM"). A resource grid answered no question the office asks.
- The Recommendations tab became one button with a plain preview. The optimizer and its apply endpoint are unchanged. The old confirm checkbox was a client-only step and was dropped; the preview and an explicit Schedule button replace it.
- The board is a read model. Every change still goes through the existing production endpoints, so their rules and tests still apply.
- Showcase data is demo-only (`PMS_SHOWCASE`, default true in Compose, false in the Chromium stack and in tests) so automated scenarios keep a small, stable seed.

## Removing a printer

- `POST /production/printers/{id}/remove` (administrator) needs the caller's own password, checked with the same lockout rules as sign-in. Wrong password returns 403 `PASSWORD_INCORRECT`.
- It is refused with 409 while the printer has scheduled or running jobs, or still holds a failed part that has not been released. Finished and cancelled jobs do not block it.
- A printer that never ran a job is deleted with its hours, unavailable time and resource. One with history is retired (`removed_at`, inactive) and hidden from setup, the board and planning, so past jobs still name the printer they ran on. Migration `AddPrinterRemovedAt`.

## One-step printer clearing and queue advance

- Unloading is no longer a tracked step. The board offers one **Printer cleared** button (`release`) from the moment a print is running. It records the print end, completes the unload task, frees the printer and moves the case to wash and cure. The old `finish-print` and `start-unload` actions still exist for the Advanced forms and older clients. The Unloading stage, its calendar bar and its drawer step are gone; a finished print that nobody has cleared stays in **Printing** with the alert "The print should be done. Unload it, then confirm the printer is cleared."
- Clearing early asks for confirmation in the UI. The server does not block it.
- After a printer is cleared (including after a failed print), the next scheduled job for that printer is moved to the next whole minute through the normal reschedule rules, so staff, station, hours and overlap checks all still apply. If it does not fit, the job keeps its original time. Jobs without a confirmed scan are never moved.
- Starting the print itself still needs a person to load resin and the build plate. `Production:AutoStartNextPrint` (compose `PMS_AUTOSTART`, default true in the demo, false in tests and Chromium) makes the demo do setup and start printing on behalf of the assigned setup operator. It is a demo behaviour, not a statement about real printers.

## S19–S24 the SprintRay layer

- Printer telemetry is a demo-only simulator (`Demo:PrinterSimulator`, compose `PMS_SIMULATOR`, default true; false in tests and Chromium). It advances running prints by elapsed time times a speed (default 10x), draws resin from the tank, and announces finished or failed prints. It never presses a staff button, and its updates do not bump record versions, so staff are not given stale-version conflicts.
- Resin is tracked per printer tank and per bottle (lot). SprintRay's published 1 kg prices for Die and Model, Surgical Guide, Ceramic Crown and NightGuard Flex are used as about 1,000 mL; every other price, volume per appliance, lab fee, vat life and staff cost is a labelled demo estimate stored in the database and editable.
- Notifications are one row per person, written after the action that caused them is saved. Failing to notify never fails the action. Outside channels (ntfy, Resend) are configured only by environment variables, carry only a separate external text with no patient names or ids, and are off unless configured. SMS was not built: trial accounts only reach verified numbers and US production sending needs carrier registration.
- The Kanban only moves a card by running its next real job action, so every existing rule still applies. A card can be dropped only on the column its next step leads to. Native HTML5 drag and drop is used with a button for keyboard users.
- Design and plan is make-believe: a simulated tool marks a design ready after a few simulated minutes, a clinician approves or asks for changes, and setup is blocked until it is approved. Every design surface says "Simulated design (demo)".
- Economics are computed on read from actual attempts (resin used, staff task minutes, reprints rolled into the case) against a lab-equivalent cost (fee, shipping, rush and remake allowances). Defaults match SprintRay's Pro 2 cost page; consumables per print assume 600 prints a year.
- Resin-aware planning treats a printer as eligible when its tank covers the job and its bottle is in date. Otherwise a refill or swap from the shelf is allowed at +15 setup minutes, and fewer swaps win after lateness.
- A button appears only when the server would accept it. `JobReadiness.Evaluate` mirrors the real action rules (operator, qualification, hours, time off, bookings, printer occupied, design approval, print finished) and returns a plain reason when not ready. `ReadinessContractTests` keeps the board and the actions in step. Resin level is not enforced at setup, so it is not part of readiness.
- The planner runs automatically (`Production:AutoReplan`, compose `PMS_AUTOREPLAN`, default true in the demo, false in tests and Chromium). Delivery deadline is the priority: an urgent case takes the early slot and a case with slack moves back, but no pass may make any job later against its own deadline. Started work, jobs due to start within 10 minutes, and moves under 10 minutes are left alone, and a pass that improves nothing is not applied. Nothing about it is silent: every move is recorded and the setup operator is notified.
- A confirmed order raises the planner signal instead of bumping other cases inside the order transaction. The new case takes its free slot first, then the next pass can pull it earlier and push flexible cases back. The order preview does not yet list which cases would be pushed back.


## S27 chairside presentation

- The doctor diagnoses. Nothing in the software proposes a finding; a pin is a spot the doctor clicked, and the tooth number is the doctor's choice because scans are not split into teeth.
- Money is deterministic. Fees, the demo benefits estimate and payment splits are computed by `BenefitEstimator` and `PaymentPlans`. Insurance is synthetic, labelled "Demo benefits", and every estimate says it is not a guarantee. Payment plans are in-house splits with no interest and no lender; the chosen plan is recorded on the presentation and nothing is charged.
- Ready times are not estimated separately. The same-day option calls the order planner, and accept re-plans and refuses with the new time if it moved by more than five minutes.
- The agent only writes words. `PresentationWriter` uses the fixed template unless `Agent:Provider` is `anthropic` (the Docker default) and `ANTHROPIC_API_KEY` is set, so adding the key is enough. The Claude path hosts its own tool loop (the SDK's tool runner) because the tools are in-process reads, every call is recorded here, and the screen needs a quick answer. The tools see an age band and item keys, never names, numbers or record ids. `DraftGuard` rejects any dollar amount, percentage or clock time that is not one the system computed, plus pressure words and contact details; a rejected draft falls back to the template and the reason is shown.
- The key is read only from the environment (`PMS_ANTHROPIC_API_KEY` in a local `.env`, which git ignores). It is never logged, stored or returned; `/health/ready` reports only the mode. A daily run cap (`Agent:MaxRunsPerDay`, default 100, shared by presentations and both agents) limits spend. Use synthetic patients only with the API.
- The model defaults to Claude Sonnet 5.5 (about six cents a presentation); Haiku 5.5 or Opus 5.5 is one setting away (`PMS_AGENT_MODEL`).
- Accept is one call. Same-day items go through the existing order confirmation first (one transaction each, skipped if already ordered); then the other choices, the signature and the decision are saved together.

## S28 one chart, two views

- The dental chart and the 3D scan are one **Chart** tab. Both views share the selected tooth, and every note is written with the same form (`ToothNoteForm`) into the same `tooth_finding` record. A pin on a scan is only where that note sits on the mesh.
- On a labelled scan a click always chooses a tooth. A new note is pinned where the doctor clicked, or else on top of the tooth (the triangle furthest along the tooth's average outward normal). On an unlabelled scan the tooth comes from the odontogram, and a click places the pin while the note form is open; a note can also stay on the chart with no pin.
- Primary teeth use the Universal letters A to T, stored as 101 to 120, so every table keeps one integer tooth number with one shared check (`ToothNotation.ColumnCheck`). The chart opens with primary teeth under 6, mixed to 12 and permanent after, and can be switched.
- Conditions are a fixed list with clinical meaning (ten, including fracture, wear, watch, implant, root canal and sealant). Crown, missing, implant and root canal cover the whole tooth and take no surfaces. The practice chooses which conditions show as quick flags and in what order (`practice.chart_flags`); hiding a flag never invalidates findings already recorded with it. A note never needs a flag.

## S29 procedure codes and fee schedules

- The catalog uses real CDT codes (a D and four digits) wherever one exists, with plain names written for this project. Work with no CDT code, such as an appliance delivery visit, uses a short in-house code (letters, digits and dashes, not starting with D and a digit, so it can never be mistaken for CDT). This is a demo, not a practice system, so no licensed ADA descriptor file is loaded; a real practice would import its own.
- Codes that come in families are listed once. A composite is entered as D2391 and the system picks D2391 to D2394 by surface count, or D2330 to D2335 on a front tooth; amalgam works the same way. The exact code is saved on the treatment item and the completed procedure (`procedure_code`) and shown on the ledger charge, so later catalog edits never change what was quoted or billed.
- A fee schedule replaces the office fee for the patients assigned to it; a procedure left off the schedule keeps the office fee. The patient's fee is taken when treatment is proposed (`quoted_fee`) and when unplanned work is completed, as before. The demo has one synthetic in-network schedule at about 80% of office fees; no real insurer's fees are used.
- Suggested procedures are plain rules from the flagged condition and surface count (decay on one or two surfaces: a filling first; three or more: a crown first; wear: a night guard). They only order the catalog for one tap; the doctor still chooses, and nothing is proposed without the doctor's tap.
- Benefit categories now come only from CDT ranges, with occlusal guards (D9944, D9945) treated as major work. In-house codes are not covered.

## S30 insurance data model

- Insurance is three records: a **carrier** (with the payer ID a clearinghouse needs), a **plan** that holds the coverage rules (annual maximum, deductible, preventive/basic/major percentages, frequency limits and optional contracted fees), and a patient's **coverage** (primary or secondary, subscriber, member ID, and what has been used this benefit year). Many patients share one plan, so its rules are typed once.
- This replaces the per-patient demo benefits table. The migration turns each distinct set of old demo values into a plan under a "Demo benefits" carrier and gives each patient primary coverage on it, then drops the old table. The patient's old free-text carrier and member fields stay in the database but are no longer shown or edited.
- Adding coverage at a rank replaces the coverage that held it; the old row is kept with an end date. Ending the primary moves a current secondary up to primary.
- Estimates are plain code. A secondary plan pays what it would have paid alone, up to what the primary left (standard coordination of benefits). A plan's items are estimated in order, so earlier items use up the deductible and annual maximum for later ones. Frequency limits count completed procedures in the window plus earlier items in the same estimate.
- A patient's own fee schedule wins; otherwise their primary plan's contracted fees apply; otherwise office fees. The fee is fixed when treatment is proposed, so ending insurance later changes who pays, not the fee.
- Front desk and administrators change insurance; everyone who sees the patient can read it. The demo carriers and employers are made up.

## S31 families and a complete ledger

- A family is a guarantor and the patients who name them (`patient.guarantor_id`). There is no separate household record: one level only, so the guarantor never has a guarantor and a dependant is never a guarantor. Each patient keeps their own ledger; the family account and statement add them up.
- What insurance is expected to pay is fixed on each procedure charge when the procedure is completed (`insurance_estimate`), from the same estimator as the treatment plan. Insurance payments are ordinary payments with the method Insurance. Insurance pending is the expected total less insurance paid; the rest of the balance is the patient's. Real claims and remittances (S37) will replace the estimate with the carrier's answer.
- Aging applies only to the patient's share. Credits pay the oldest charges first, and the age is counted from the charge date in the practice's timezone. Nothing is stored: balances, aging and installment status are worked out from the ledger each time, so they can never drift from it.
- A payment plan records only when the patient will pay; the charges are already on the ledger, so a plan never adds to the balance. Payments recorded after a plan starts go to its installments in order, so staff never pick an installment. No interest, no lender, no automatic charging.
- Statements are a print-friendly page. "Save as PDF" is the browser's print dialog, so there is no PDF library to maintain.

## S32 recall and checkout

- A recall type is a name, an interval in months, the procedure codes that count as doing it, and the visit type to book. A patient has at most one due date per recall type. Completing any listed code sets that date one interval after the completion day; an older completion entered late never moves a later date back. Due dates can also be set by hand, and paused.
- The recall list is worked out on request: overdue and due-soon recalls for active patients, without paused ones, and patients with any future scheduled visit drop off by default. There is no separate "contacted" status yet; messaging (S35) will add reminders and replies.
- A doctor's exam inside a hygiene visit is an extra reservation on the appointment for the examining doctor's resource, covering only the exam minutes. The same overlap rules apply, so the doctor cannot be double-booked during the exam but stays free for the rest of the visit. Rescheduling or cancelling the visit releases it with the others.
- Checkout is one read endpoint that gathers what the desk needs; payment, booking and checking out still go through their own endpoints, so their rules and permissions are unchanged. The next-cleaning suggestions start two weeks before the due date (never earlier than tomorrow) and use the normal slot finder.

## S33 roles, audit and sign-in security

- Permissions are the authorization policies, and one table on the server (`Permissions.Matrix`) lists which roles hold each. Endpoints keep naming policies, the client reads the person's permissions from the session, and adding a role means one row per permission. Clinical writing still also needs a provider designation, so a role alone never lets someone sign clinical records.
- Hygienists are treating providers: they can be scheduled, start and complete visits, and chart when they have a provider designation. Assistants read clinical records only.
- The audit log records after each request: every change (any non-GET API call) every read of a patient's record (a GET whose route or query names the patient, or opens something of theirs by its own ID, such as a scan or X-ray), and every refused request. It stores the route template rather than the URL, so no free text or query values are kept, and there is no endpoint to edit or delete entries. Lists that name no patient are not logged, to keep the log about record access.
- Authenticator sign-in uses the standard TOTP support in ASP.NET Identity (30-second, six-digit codes). The password and code are checked in one sign-in request; there is no half-signed-in session. Eight recovery codes are shown once when it is turned on. Turning it on or off renews the person's own sign-in and signs out their other sessions. An administrator reset for a lost phone is not built yet.

## S34 my day and summary

- My day is built from existing records on each request, not a separate task table, so a task disappears the moment its cause is fixed (the note is signed, the print is replaced). Treating staff see their own column; everyone else sees the whole practice.
- The patient summary follows the same permissions as the screens it summarises: balances only for payment roles, alert text only for clinical roles (others see the count).
- The command bar searches through the existing patient search, so it adds no new data access.

## S35 messaging

- Messages go through one sender interface. Only a simulated sender exists, which marks messages delivered without sending them anywhere; a real texting provider (and its incoming-message webhook) needs your approval and its own account. The simulate-reply endpoint stands in for that webhook.
- Consent is checked on every send, automatic or manual. A STOP reply is honoured on that channel until the patient replies START, and staff cannot switch texting back on for them; the opt-out confirmation itself is the one message sent after a STOP.
- A C reply confirms the visit the most recent reminder was about, or else the patient's next unconfirmed visit. Confirmation is stored on the appointment and cleared when its time changes, so a moved visit is reminded and confirmed again.
- Reminders run in the app on a timer (off unless `Messaging:Reminders:Enabled`), and each visit gets at most one, so the pass is safe to run often. Message templates are fixed wording for now.

## S36 intake and visit page

- The visit page uses a link per visit instead of a patient portal account. The token has 192 bits of randomness; only its SHA-256 hash is stored, it expires two days after the visit, and staff can revoke it. Pages are not cached and send no referrer.
- Intake never writes to the record by itself: it is stored as a submission that staff accept item by item. Health history needs a treating provider because it becomes clinical record; contact details and text consent can be accepted by any staff member, and a STOP is still honoured.
- Online payment on the visit page comes with S38. Until then the page shows the balance and says to pay at the visit.

## S37 claims

- Claims and eligibility go through one clearinghouse interface. Only a simulated one exists, with fixed rules written in code and docs; connecting a real clearinghouse sandbox needs your approval.
- A claim is built from posted procedure charges and the completed procedures behind them, so tooth, surfaces and codes come from the clinical record, not retyped. Each charge is on at most one open claim per plan. Voiding a draft keeps its lines under the void claim, so those charges are not billed again automatically and their insurance share moves to the patient. Every claim change (build, send, receive, accept, void) takes one practice-wide lock, so a double click or the worker running at the same time can never post a payment twice.
- Posted ledger rows are immutable (a database trigger enforces it), so when a claim closes the actual insurance share of each charge is written to a separate `charge_settlement` row: paid amounts of closed claims plus estimates of claims still open. Balances use it in place of the charge's estimate, which moves any shortfall to the patient without editing history.
- Exact payments post with no one touching them; any difference waits for a person, following the rule that the system proposes and a person approves.
- Eligibility answers are stored, so the exceptions list shows what the payer said and when.

## S38 card payments

- Card payments go through one processor interface with only a simulated processor. A real one (for example a payment provider's test mode) is an outside connection that needs your approval. A real processor would also take the card in its own hosted field, so the number would never reach this server at all; the simulated form posts it only so the flow can be shown, and the server keeps only brand and last four.
- An approved card and its ledger payment are saved together, so a payment can't exist without its ledger row or the other way round. The desk request carries the same request ID as every other ledger post, so a retry returns the first answer.
- Pay links store only a hash of the token, like visit links, and can be paid once.
- Patient financing is not built: it involves a lending partner and credit decisions, which the original plan ruled out without your approval.

## UI overhaul

- Confirming an appliance order (and the chairside accept that uses it) no longer rejects the plan just because the global scheduling revision moved. Running printers change print jobs every few seconds, so that check made orders fail again and again on a busy practice. The chosen print slot and fitting time are still re-checked under the scheduling lock, and a real clash still returns STALE_PROPOSAL with nothing saved.
- Find a time spreads each day's choices at least an hour apart (or the visit length, if longer), so three choices are useful rather than 9:00, 9:15 and 9:30.
- The "New" badge on the calendar marks a patient's first appointment: no earlier visit that was kept or is still booked.

## S39 perio charting

- A perio exam stores six sites per tooth (distofacial, facial, mesiofacial, then the lingual three) as one JSON document, with bleeding, suppuration, recession, mobility and furcation. A whole-mouth chart is read and saved as one unit, so a single row keeps saves simple and atomic.
- Anyone with clinical access can enter readings (an assistant often records what the hygienist calls out). Only a provider or hygienist can finalize, and a finalized exam cannot change. A patient has at most one draft, enforced by a unique index.
- A new exam carries over missing teeth from the last finalized one and compares against it: each site shows the old depth, red when 2 mm or more worse. The summary only shows changes once the new exam covers at least 90% of the sites the last one did, so a half-charted mouth doesn't read as an improvement.
- Keyboard entry follows the usual probing path (upper facial, upper lingual, lower lingual, lower facial) and skips missing teeth. B and S mark bleeding and suppuration on the site just entered. The chart saves itself shortly after typing stops.
- Voice perio charting is separate and needs approval.

## S39b X-rays and photos

- 2D images (bitewing, periapical, panoramic, photo, other) are stored like scans: the bytes in the database, checked as PNG or JPEG by their first bytes, at most 20 MB. The file never changes; type, teeth, date taken, notes and pixel size can be corrected. Files are served with a long private cache, since the bytes are immutable.
- Notes and measurements are saved separately from the image, in coordinates from 0 to 1, so they stay put at any zoom. Only their author can remove one; others add their own rather than edit someone else's reading. Adding them needs clinical access; uploading and tagging is open to the front desk too (claims and referrals).
- Measurements show millimetres when the image's pixel size is known, otherwise pixels. Brightness, contrast, invert and zoom only change the display.
- The full-mouth series is a simplified 9-slot layout (panoramic, three upper periapicals, two bitewings, three lower periapicals), filled with the newest image per slot from the latest 30-day set; every image is also in the list below it. The slot comes from the image's type and tagged teeth.
- A chart note can cite the image it was read from (`image_id` on the finding, which must belong to the same patient). The chart's tooth panel lists the X-rays that show the selected tooth.
- Demo: Owen Takahashi and Jordan Ellison get synthetic placeholder radiographs drawn at seed time. Files in `scan-library/xrays/` (PNG or JPEG; names containing pan, bw or pa set the type) replace Owen's placeholders when present. They stay out of git like the scans; check each dataset's licence first.
- DICOM import and an AI second opinion are still approval items.

## S40 pre-filled notes

- "Fill from visit" asks the server for a SOAP draft; nothing is saved until the provider saves the draft, and signing works as before. The draft is put into the editor without losing typed text: empty sections take it, others keep their text with the draft below, and filling twice doesn't repeat it.
- What goes in: medical alerts (Subjective); examined teeth, chart notes, the finalized perio exam and images from the visit window (Objective); current conditions (Assessment); procedures completed at the appointment with CDT codes, appliances delivered at it with their material, treatment still planned, and the next booked visit (Plan).
- The visit window runs from 4 hours before arrival (or the scheduled start) to 12 hours after checkout (or the scheduled end), so things charted just before or after the visit still count. Procedures and appliances use the appointment link itself.
- Templates add starting text per section, first in each section. The appointment type's template is chosen automatically; the provider can pick another or none. Each section stays within the note's 4,000-character limit, with a visible "shortened" marker if a long visit is cut.
- Templates are kept by dentists, hygienists and administrators (Settings → Note templates); assistants and other clinical staff can use them. Names are unique.
- Surfaces use the chart shorthand (Mesial + Occlusal = MO). The next visit's date is the practice's local date.
- Ambient AI note drafting is separate and needs approval.

## Unreadable request bodies

- A body that can't be read (broken JSON, an unknown choice such as a surface name the API doesn't know) now returns 400 VALIDATION_ERROR with "The request couldn't be read." instead of a 500, and it's no longer written to the error log as a server failure. Every other exception is still a 500.

## S41 outside labs, close the day, follow-up lists, scan compression

- A lab case moves To send → Sent → Received → Delivered, or Cancelled before delivery; any other step is a 409. The due date is the lab's turnaround in working days at 9 AM practice time, counted from creation and reset when the case is actually sent. The lab can only change before it's sent.
- Risk is worked out when read, never stored: overdue from the lab; due back less than a day before the fitting; or not sent two days after it was accepted. Received work has no risk.
- Close the day shows exceptions only. Items about the day itself block a quiet close (open visits, visits never marked, treated visits without a signed note, draft claims); tomorrow's items (unconfirmed visits, declined cards, lab risk) don't. Closing anyway needs a note, and the totals and open count are saved with who closed it. One close per day, enforced by a unique index.
- Day boundaries are the practice's local midnight. A payment reversal counts against the method of the payment it reverses.
- Follow-up lists are computed on request and capped at 50 rows each, with the full count shown. They need View reports.
- Scans are gzip-compressed at rest only when that saves 10% or more; size and checksum still describe the original file. Browsers that send Accept-Encoding: gzip get the stored bytes as they are, others get them unpacked. Existing scans stay as they were.

## X-rays tied to the chart and 3D scan

- Notes pinned on an X-ray come in two kinds. A tooth note is a chart finding with the image and a spot (0–1 across and down), so it's the same record on the chart, the 3D scan and the film. An image note stays on the X-ray only, for things that aren't about one tooth. Writing tooth notes needs chart access, like any finding.
- A spot needs both coordinates and an image of the same patient. Amending a note keeps its image and spot.
- Demo films come from DenPAR, whose sheet lists each film's teeth in FDI numbering. Rows with baby teeth or typos (11 of 1,000) are skipped. For each of ten regions, the film covering most of the region's teeth and fewest missing teeth is picked, deterministically, and never reused for the second patient.
- The scale of the demo films is set to about 0.035 mm per pixel, typical for a periapical sensor, and marked approximate in the notes.


## S42 Scan inbox

- **Auto-filing is strict:** an exact name and birth date, no second candidate scoring 60 or more, and no duplicate file. Anything less waits for a person, because a scan filed to the wrong patient is a clinical risk. A missed auto-file only costs a click.
- **Match scores are shown in words** (strong, possible, weak), with the reason, never as a number.
- **The file is checked for duplicates by SHA-256** against filed scans and other waiting scans. A scanner resend is caught earlier, by the scanner's own scan id.
- **The scan inbox needs ManageAppointments.** The simulate button is for administrators only and exists only for the demo.

## S43 Design orders

- **Revisions build on the existing design status.** They sit on top of the existing `FabricationRequirement.Design` status (Designing, Review, Approved), which already holds back printer setup, so the print gate didn't change.
- **Approval names a revision number.** That way an approval can't land on a design the dentist never saw. The old request without a number still approves the newest revision, for older callers.
- **Cases from before revisions existed** get a revision 1 that matches their state, the first time they're read.
- **Service turnarounds and fees are illustrative.** They're not SprintRay prices, and they're labelled as simulated.
- **Showing the designed crown on the patient's scan** still needs approval, and isn't built.

## S44 Tooth chart redesign

- **Rendered pictures, under the AGPL.** The first version drew teeth as hand-made SVG shapes; they looked too geometric. The chart now uses pictures rendered from Open Dental's tooth models, taken from OpenPMS Dental (AGPL v3 or later). The rendered pictures are committed and credited under the AGPL (`src/client/public/teeth/NOTICE.md`), with the tool that made them in `tools/tooth-chart/`. This was chosen over keeping the models out of git because it is simpler; the trade-off is that the tooth pictures, and so the project they ship in, carry AGPL obligations if this code is ever reused commercially.
- **Pictures plus masks, not 3D in the browser.** Each tooth is rendered once into strips: the tooth, the crown alone, and one mask per surface. The browser only layers images and colours, so the chart stays a light, flat chart. What to draw is still decided by unit-tested code (`tooth-drawing.ts`).
- **Colours follow common charting practice.** Red is planned and blue is existing. Orange is used for problems such as decay, so they don't look like planned work.
- **The chart's treatment list now includes each procedure's code and surfaces.** That lets a planned filling be drawn on the right surfaces.

## S45 Agents that propose, people approve

- **The agent proposes, the server decides.** Code picks every time and printer: the production optimizer previews a reprint without saving, and the slot finder finds fittings and openings. The model only does two narrow jobs: read what a patient's text asks for, as fixed values (intent, days, time of day, hours, minutes late), and word the staff reason and the patient reply. With no API key, keyword rules and templates do both.
- **Nothing happens until a person applies it.** A proposal holds one to three options, each a list of typed steps (move, cancel, reprint, note) plus a reply. Applying runs each step through the same service a person uses (booking, visit status, reprint, messaging), so permissions, locks, booking rules and the audit log are unchanged. Applying needs the schedule permission.
- **Proposals go stale on their own.** Each records the version of every visit and print it read. Applying checks them first and refuses with a clear message if anything changed; applying one suggestion closes the patient's others that read the same records. Suggestions also expire after 24 hours (`Agents:ProposalHours`).
- **Order of steps:** reprints first, then schedule changes, the text last, and only if every step worked. A fitting moves only once the reprint has a print time before it. A failed step stops the rest and is recorded with what was already done.
- **Replies are held to the plan.** `ReplyGuard` allows only the one day and time the option holds, and no prices, links, pressure words or unknown placeholders. A model reply that breaks a rule is discarded and the template is used; staff edits are checked the same way. Replies use `{first_name}`, filled in on sending, so the model never sees names.
- **Privacy:** the model sees the text with names, phone numbers and emails removed, the next visit's type and time, and computed times. It never sees the calendar or other patients.
- **Handled once:** `agent_trigger` records each failed print and patient text an agent has looked at. Questions, confirmations and unclear texts are left to the front desk, as before. Patients who replied STOP get no suggestion.
- **Models:** the scheduling and recovery agents use Claude Haiku 5.5 (`Agents:Model`, `PMS_AGENTS_MODEL`): reading a text or wording a short reply costs a fraction of a cent. Presentations keep Sonnet 5.5 (`Agent:Model`, `PMS_AGENT_MODEL`), since they explain treatment to patients.
- **Background work:** a worker runs both agents when a print fails or a text arrives, and every 20 seconds (`Agents:Enabled`, on in Docker). `POST /api/v1/agent/run` (admin) runs them at once for tests.

## Fixes from the interview review (2026-12-24)

- **Moving a visit carries its doctor's exam.** The calendar's drag sends the exam with the new time, the same number of minutes in. A missing exam still means "no exam" to the server.
- **A timeout never stops the app.** A request that times out throws the same exception type as a shutdown, and an error that escapes a background service stops the app. Workers now end only when the app is stopping. A scan whose labelling times out three times is left unlabelled until a restart.
- **Ordering an appliance checks resin**, with the same rule as every other plan: enough in a compatible tank, or on the shelf at +15 setup minutes. It doesn't yet subtract what already-scheduled jobs will use.
- **The extra swap time is stored apart** (`print_job.resin_swap_minutes`), so planning a job again starts from its own setup time. Jobs planned before this keep the setup time they had.
- **The audit log sits before authorization**, so refusals are recorded. A request that crashes is recorded with its error status.
