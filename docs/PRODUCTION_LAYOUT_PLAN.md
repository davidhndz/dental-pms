# Production page: one simple layout

Planning only. Nothing here is built yet.

## Why

Right now the Board tab shows the same jobs four separate times:

- the five count chips;
- "On the printers now";
- the printer timeline;
- the six-column kanban, or its List view.

Each kanban card also repeats the printer, the start time and a sentence of status text. Problems such as a failed print
or a plate waiting to be cleared look like any other card. A person scanning the page can't tell what to do first.

Other industries' schedulers settle on three things, and the new page has the same three:

- a short list of what needs a person now (machine-shop and print-farm dashboards);
- one lane per machine with a "now" line (Formlabs Dashboard, factory Gantt boards);
- one line per job, sorted by when it's needed, with color that ages as the deadline gets close (kitchen ticket screens).

The page should show every job once, use color only for state, and put anything that needs a person at the top.

## The page, top to bottom

### 1. Header line

The line reads "6 of 7 printers busy · next free 3:10 PM", followed by Fill idle printers, then Day/Week and the date
arrows.

- The count chips go.
- Filtering moves to the ready-by list (section 4).

### 2. Needs you

The strip shows 0 to 4 rows. When nothing needs a person it is a single line: "Nothing needs you right now."

Each row is one sentence plus one button. Jobs that need the same action share a row.

| What happened | Row | Button |
| --- | --- | --- |
| Print failed | "Midas A failed · Owen's crown is due 2:40 PM" | Reprint |
| Recovery plan from the agent | "Plan ready: reprint on Midas B, ready 1:55 PM" | Review |
| Prints finished, plate not cleared | "3 printers are done · unload and clear" | Show them |
| Scan not confirmed, fitting soon | "Iris's night guard needs its scan confirmed (fitting 2:00 PM)" | Confirm scan |
| Design waiting | "Imani's crown design is ready to approve" | Review design |
| Needs an order | "3 appliances need ordering" | Show them |
| Will be late | "Avery's denture will be ready after the fitting" | Open |

- **Order:** failed first, then late, then whatever is due soonest.
- **More than 4 rows:** the strip ends with "+2 more". It filters the list below to "Needs you" and leaves the strip at
  4 rows.
- **Show them:** filters the list to those jobs; it does not open a modal.
- **What it replaces:** the "Needs attention" chip, the ScheduleWaiting banner, and the recovery proposal cards above
  the board. Proposals become rows here, and Review opens the existing proposal card in the case drawer.
- **Data:** it comes from `attention`, `stage`, `next`, `readyAt` and `neededBy`, which `/production/board` already
  returns, so the server doesn't change.

### 3. Printer lanes

These are today's lanes, simplified:

- **Lane label:** the printer name, one status word and the time left ("Printing · 1 h 10 m left", "Done · unload",
  "Failed", "Idle · next 3:10 PM"). The resin tank becomes a small bar under the name.
- **Colors:** only four. Printing is teal, planned is gray, needs a hand is amber, failed is red. Wash and cure blocks
  are a lighter gray on the same lane, not a separate color in the legend.
- **On the printers now:** the list is removed, since the lane labels now say the same thing.
- **The red now line stays.** Blocks to its left that aren't done get the amber or red fill, so being overdue shows
  without any text.
- **Clicking a block** opens the case drawer, as it does today. The Clear failed print button moves into the Needs you
  row.
- Week view stays as it is.

### 4. Ready-by list

This replaces the kanban, the Columns/List toggle and the separate list view. There is one row per appliance, grouped
by when it's needed: Today, Tomorrow, This week, Later, Not scheduled.

| Needed | Appliance · patient | Printer | Status | |
| --- | --- | --- | --- | --- |
| 2:00 PM | Night guard · Iris Wells | not planned | Confirm scan (amber) | Confirm |
| 4:15 PM | Night guard · Priya Shah | NanoPrint B | Printing 62% | |
| Tomorrow | Denture · Avery Morales | Pro 2 A | On time | |

- **Status:** one short word or phrase from `stage` and `next`: Order, Confirm scan, Approve design, Scheduled 3:10 PM,
  Printing 62%, Wash and cure, Ready, Failed.
- **Needed time color:** from `readyAt` against `neededBy`, the way kitchen tickets age. It is plain with 2 hours or
  more to spare, amber with under 2 hours, and red when it will be late. A small "ready 1:55 PM" sits underneath.
- **Action column:** at most one button per row, and only when the next step is that row's (the same `actions` object
  used today). The rest of the row opens the case drawer.
- **Above the list:** a search box (patient or appliance) and two toggles, "Needs you" and "Show fitted". Fitted cases
  are hidden by default, so the list stays short.
- **Small screens:** each row stacks into two lines, appliance and patient on top and needed time with status below,
  with no scrolling sideways.
- **Dragging between columns goes away.** The row's button does the same step, which is easier on a tablet.

### What stays the same

- The case drawer.
- The Outside labs and Materials tabs.
- The demo controls.
- Fill idle printers.
- The admin "create a requirement manually" section.

## Build steps

1. **`production-summary.ts`:** pure functions with unit tests.
   - `needsYou(cases, now)` turns cases into grouped rows.
   - `slack(item)` returns ok, tight or late.
   - `statusWord(item)`.
   - `whenGroup(item, zone)` returns Today, Tomorrow and so on.
2. **`NeedsYouStrip.tsx`:** the rows from step 1, wired to the existing `actions`. Recovery proposals come from the
   existing proposal query.
3. **`ReadyByList.tsx`:** the grouped table, search and toggles. It replaces `CaseKanban` and `CaseList` in
   `ProductionBoard.tsx`, and it absorbs `CaseList`'s sort.
4. **`PrinterCalendar.tsx`:**
   - lane labels with status word and time left;
   - the four-color legend;
   - remove `OnThePrinters`;
   - overdue blocks shaded by state.
5. **`ProductionBoard.tsx`:** drop the chips, `ScheduleWaiting`, the layout toggle and the top `ProposalList`, then
   put the parts in the new order. Delete `CaseKanban.tsx`, `kanban.ts` and its test once nothing imports them.
6. **`styles.css`:** remove the kanban and chip styles, and add the strip, list and stacked small-screen rows.
7. **Tests:**
   - Unit tests for step 1.
   - Update `appliance-order.spec.ts` (it looks for the Scheduled column) and `labs-close-day.spec.ts` to read rows
     from the ready-by list.
   - One new browser test: fail a print, the Needs you row appears, Reprint schedules it, and the row leaves.
   - Check at phone and tablet widths with the existing no-sideways-scroll check.
8. **Demo:** run a demo reset first, because the seeded jobs are dated Dec 21–23 and every one looks overdue. If that
   still looks wrong, move the seed's production dates to be relative to today.

The server, the database and the agents don't change. It's about one focused session of client work plus test updates.

## Open questions

- Should Needs you rows be limited to what the signed-in person's role can do? A front desk member can't clear a
  printer. My suggestion is to show every row but only show the button when the role can do the step.
- Keep the week view of the lanes, or drop it for simplicity? My suggestion is to keep it, since it costs nothing to
  leave.
