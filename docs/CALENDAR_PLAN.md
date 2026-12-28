# Calendar: what we have, what a dental office needs, and a simpler plan

Planning only. Nothing here is built yet.

## The short version

The calendar already draws a good day. Columns by provider or operatory, colours by visit type, drag to move, blocks,
check-in flow, production against goal. Where it falls short is **booking the future**, which is most of what a front
desk does all day:

- Find a time always starts from **right now** and looks at most **8 weeks** ahead. You can't say "find me something in
  6 months", which is exactly what booking a cleaning at checkout needs.
- There is no "pick a date and show me what's open that day". You have to look at the grid and work it out.
- When a visit is cancelled or a patient no-shows, it drops off the calendar and nothing reminds anyone to rebook it.
- An empty hole in tomorrow's schedule can't be filled from a list of patients who want to come in sooner.

Every major PMS has an answer for these four. Fixing them is mostly reusing the slot finder we already have, plus one
new booking panel that replaces three separate ones.

## What the calendar does today

| Area | Today |
| --- | --- |
| Views | Day and week. Columns by provider or by operatory. Mini month calendar to jump to a date. |
| Look | Colours by visit type, patient flags, confirmed mark, production per column and a daily goal chip. |
| Changing visits | Drag to move, stretch to change length, on scheduled visits. |
| Blocks | Block a provider's or a room's time. Refused if visits are already there. |
| Find a time | Patient, visit type, length, provider, weekdays, morning / afternoon / custom hours, 2, 4 or 8 weeks. Always starts from now. |
| Booking form | Patient search, provider, operatory, type, start, length, examining doctor and when the exam happens, linked treatment, 5 next openings. |
| To book | Accepted treatment and recall due in the next 30 days, each with Find a time. |
| Day flow | Waiting, in treatment, the rest. Check-in through checkout statuses. |
| Elsewhere | Message agent proposes moves from texts. Printed work books its own fitting. The presentation now shows the soonest times. |

What is missing in the model itself: there's no "unscheduled" state, no confirmation states beyond confirmed or not, no
repeating schedule template, and no link between visits that belong together (prep and seat, extraction and implant).

## What dental offices need, and how the big systems do it

These are the jobs a front desk does with a calendar, roughly by how often:

1. **Pre-appoint the next visit at checkout.** The cleaning in 6 months, the crown seat in 2 weeks. Dentrix's Find New
   Appointment Time and Open Dental's Search for Openings both let you set a start date ("on or after") plus days and
   times. Recall in both systems opens the search already set to the due date.
2. **Answer "what do you have on Thursday?"** on the phone. Pick a day, see the open times for the visit length, for the
   right provider. Most systems show the day and let the person read the gaps. The better cloud ones (Curve, Dentrix
   Ascend) list the openings.
3. **Fill holes.** Dentrix's ASAP List and Quick Fill, and Open Dental's ASAP list, take an open slot and list patients
   who'd come sooner, due recalls and unscheduled treatment that fit the length.
4. **Rebook broken visits.** Both Dentrix and Open Dental keep an Unscheduled List: every cancelled or no-show visit sits
   there until it's rebooked or let go. This is how offices stop losing production.
5. **Confirm tomorrow.** A confirmation list with states like unconfirmed, left message, confirmed, and automatic texts.
6. **Protect the right time for the right work.** Dentrix's Perfect Day Scheduling and Open Dental's blockout types
   reserve, for example, "crown block" mornings so big cases don't get crowded out by small ones.
7. **Book the family together.** Back-to-back or side-by-side visits for a parent and kids.
8. **Multi-visit treatment.** Open Dental's Planned Appointments and Dentrix's treatment-plan scheduling keep the order
   (prep, then seat 2 weeks later) and the gap between visits.
9. **Move a visit to another day without losing it.** The Pinboard in both Dentrix and Open Dental: lift a visit off the
   grid, change days, drop it.
10. **Online booking.** Open Dental's Web Sched and most cloud systems let patients pick from real openings.

I wrote the product details above from what I know of these systems; check them against current docs before quoting
them in the deck.

## Gaps, ranked by how much they matter to a demo and to a real office

| # | Need | We have | Gap |
| --- | --- | --- | --- |
| 1 | Book in 1 week, 1 month, 3, 6 months | Search from now, 8 weeks max | No start date, no look-ahead choices |
| 2 | Pick a date, see open times | Grid only | No list of openings for a chosen day |
| 3 | Recall booked at its due date | Recall in To book, 30 days | Find a time ignores the due date |
| 4 | Rebook cancelled and no-show visits | They vanish | No unscheduled list |
| 5 | Fill an empty slot | Nothing | No ASAP list, no "fill this time" |
| 6 | Confirmation workflow | Confirmed or not | No list, no states, no reminder run |
| 7 | Move to another day | Drag within the view | No pinboard |
| 8 | Linked visits (prep and seat) | Fittings for printed work only | No general sequence |
| 9 | Reserved blocks by type | Plain blocks | No "crown mornings" template |
| 10 | Family booking | One at a time | No back-to-back booking |

## The simpler design: one Book panel

Today there are three ways in (the New appointment form, Find a time, and To book), each with its own fields. Replace
them with one panel that always asks the same three questions.

**1. Who and what.** Patient, then the reason. Picking accepted treatment or a due recall fills in the visit type,
length and provider. Picking a plain visit type works as today.

**2. When.** One row of choices:

`Soonest` · `In 1 week` · `In 2 weeks` · `In 1 month` · `In 3 months` · `In 6 months` · `Pick a date`

- A recall defaults to its due date. A crown seat defaults to the lab's ready date.
- Under it, the same preferences as today, kept small: days of the week, and morning / afternoon / any.
- "Pick a date" opens the month calendar with each day shaded by how open it is, so busy weeks are obvious at a glance.

**3. Choose a time.** Results grouped by day, three or four per day, the provider on each. Picking a date shows every
opening on that day. A "Later" button moves the search forward without starting over. Picking a time books it, or opens
the form if you want to change anything.

The same panel opens from everywhere: the Book button, a To book row, a due recall, an unscheduled visit, the
presentation's soonest times, and the patient's page. Same panel, already filled in.

**The reverse: click an empty slot.** Instead of a blank form, show "Fill this time" with three short lists that fit
the length: patients on the ASAP list, unscheduled visits, and recall or treatment due soon. One click books.

## Build plan, in order

Each phase stands on its own. Phases 1 and 2 are the ones that fix what you noticed.

### Phase 1: book the future (the biggest win, mostly reuse)

- Find a time gets a start date and look-ahead chips: soonest, 1 week, 2 weeks, 1 month, 3 months, 6 months, pick a
  date. The server search already takes a start time; this lifts the 60-day cap and searches a window from the chosen
  start (about 3 weeks by default, with Later to go further).
- Pick a date shows every opening that day for the length and provider.
- Recall rows open Find a time on the due date. Treatment rows use the soonest.
- The month calendar shades days by how much is open.
- Tests: openings start on or after the chosen date; 6 months ahead works; a closed day returns none; the provider
  filter holds.

### Phase 2: one Book panel

- Merge New appointment, Find a time and To book's buttons into the panel above. The booking form stays for edits.
- Every entry point opens it pre-filled.
- Browser test: book a 6-month cleaning in four clicks from the patient's checkout.

### Phase 3: never lose a visit

- Cancelling or a no-show asks "Rebook now or add to unscheduled?". The unscheduled list sits in To book, with the
  reason and a Find a time on each row.
- An ASAP flag on a booked visit ("would come sooner").
- Clicking an empty slot opens Fill this time with ASAP, unscheduled and due patients that fit.

### Phase 4: confirmations

- States: unconfirmed, texted, left message, confirmed. A list for tomorrow, sorted by unconfirmed first.
- One button texts all unconfirmed patients. Replies like "yes" or "C" confirm through the existing messaging, and the
  message agent already handles "can I move it".

### Phase 5: nice to have

- Pinboard: lift a visit off the grid, change days, drop it.
- Block templates by type ("crown mornings", "new patient slots") that Find a time favours.
- Linked visits with a gap ("seat 14 days after prep") for any treatment, not only printed work.
- Family booking back-to-back.
- Online booking from the same openings.

## What I'd do before the next demo

Phases 1 and 2. They're the ones a reviewer will try ("book a cleaning in 6 months", "what's open Thursday?"), they
reuse the slot finder that already powers the presentation and the agents, and they remove screens rather than adding
them. Phase 3 is the strongest story for an office manager (no lost production) and is a good next step after that.
