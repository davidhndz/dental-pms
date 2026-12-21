# Dental PMS with in-office 3D printing

A staff-facing dental practice management system for one practice, built so that SprintRay's chairside printing
workflow lives inside the PMS rather than beside it. Chairs, people and printers share one schedule, so a same-day
crown is only promised when a printer, an operator and a finishing station can actually make it.

**Live demo:** <https://pms.davidhndz.com> · Sign in with any account below; the password for the live demo is
shared with reviewers directly. When you run it yourself, the password is set in `.env.example`. All data is
synthetic.

| Username | Role | Good for |
| --- | --- | --- |
| `frontdesk` | Front desk (Jamie Ortiz) | Schedule, check-in, scan inbox, payments |
| `provider` | Dentist (Dr. Morgan Ellis) | Chart, X-rays, 3D scans, presentation, design review, notes |
| `hygienist` | Hygienist (Sam Patel) | Perio charting, X-rays |
| `manager` | Office manager (Casey Nguyen) | Close the day, reports, audit log |
| `billing` | Billing coordinator (Drew Kim) | Claims and accounts |
| `admin` | Administrator (Riley Chen) | Settings, staff, printers, demo controls |

## A five-minute tour

1. **The day at a glance.** Sign in as `frontdesk`. **Today** shows the visits, who is waiting and the tasks for the
   day. Open **Schedule**: appointments are coloured by type with patient flags, each provider column shows booked
   production, and **Find a time** searches openings by weekday and time of day. The **To book** panel lists accepted
   treatment, recall and ASAP patients, each with its own **Find a time**.
2. **A scan arrives.** Open **Scan inbox**. A scan whose name and birth date matched exactly was filed by itself. The
   others wait with the reason in plain words (a typo in the surname, no birth date, a duplicate file), suggested
   patients and a 3D preview. File one with a click.
3. **The chart, the scan and the X-rays are one record.** Sign in as `provider` and open **Patients → Owen
   Takahashi → Chart**. The tooth chart shows his existing work, decay and planned treatment on each surface.
   - Click a tooth on the 3D scan to select it on the chart.
   - Open **X-rays** to see the full-mouth series with tooth numbers.
   - A note on a tooth is the same note on the chart, the scan and the X-ray.
4. **Present and accept in one step.** From the chart, pin a finding on the scan and present the options: printed
   here today, outside lab, or later. Each option shows the insurance estimate and the patient's share. **Accept and
   book** signs, books the visit and orders the print together.
5. **Design review.** Open **Production** and the crown for Imani Brooks (tooth 30). The SprintRay AI design is waiting
   for review: approve it, or send it back with a note and approve revision 2. An approval belongs to the exact
   revision the dentist saw, and nothing prints from an unapproved design.
6. **The printers.** Still on **Production**, the calendar shows each printer's jobs with setup, printing, unload and
   wash-and-cure. As `admin`, the demo strip can fail a print (one-click **Reprint**), run low on resin, or finish a
   design. **Schedule waiting cases** plans everything waiting against its fitting date and shows the plan before
   anything is booked.
7. **Agents that propose, people approve.** As `frontdesk`, open **Messages**: a patient asked by text to move a
   visit to Tuesday afternoon, and right after the text is a suggested change with matching openings and a reply.
   Pick one and press **Apply**: the visit moves and the text is sent. As `manager`, **Production** shows a recovery
   plan for a failed crown print: where the reprint goes, when it's ready, and, since that's after the fitting, the
   nearest fitting times with a text to the patient. **Today** lists both. Code picks every time; the model (or the
   practice's rules when no API key is set) only reads the text and words the reply, and nothing happens until a
   person applies it.
8. **Getting paid.** As `frontdesk` or `billing`, open a patient's **Billing**: a family ledger with insurance and
   patient portions, card payments that can't double-charge, and claims that move from sent to paid. As `manager`,
   **Close the day** lists only what needs attention.

Also there: perio charting by keyboard with comparison to the last exam (`hygienist`), visit notes pre-filled from
what happened in the visit, outside lab cases with due dates, staff and patient messages, intake forms, recall, an
audit log, and the cost of printing in the office against sending to a lab (**Economics**, `admin`).

## AI tooth segmentation

A real machine-learning model labels each tooth on incoming scans.

- **In the scan inbox:** every scan that arrives is labelled by the model in the background (about 4 s each), before
  anyone files it. **Show 3D** colours each tooth, and filing the scan puts the labelled scan on the patient's record,
  so clicking a tooth on it lines up with the tooth chart, that tooth's X-rays and the shared notes. Try
  **Scan inbox → Simulate a scan**, wait a few seconds, then file it.
- **On a patient's chart:** a scan that didn't come through the inbox can be labelled with **Segment with AI** under
  the 3D scan, for example on **Patients → Owen Takahashi → Chart** as `provider`.

- **Model:** iMeshSegNet (Wu et al., IEEE TMI 2022) with the checkpoint its authors trained on Teeth3DS. It runs on the
  CPU in its own container (`services/segmenter`), about 3–8 seconds and at most about 1.7 GB per jaw.
- **What you see:** each tooth in its own colour, a switch between the expert's labels and the model's, the time
  taken, and how closely the two agree: tooth outlines (Dice, teeth vs gum), tooth numbers (mean Dice per tooth),
  triangles labelled the same, and any tooth found but numbered differently.
- **Expert labels as the reference:** the demo's Teeth3DS scans come with an expert's labels. The
  record uses the model's labels, and the expert's are kept only to score the model against.
- **Honest scoring:** the demo's Teeth3DS scans were part of the model's training data, and the viewer says so. The
  authors report Dice 0.914 on Teeth3DS's 600 held-out test scans. Scans from the official test lists are marked as
  held out.
- **Licences:** the model code is MIT (credited in `services/segmenter`); the checkpoint is downloaded at build time,
  never committed, and was trained on Teeth3DS (CC BY-NC-ND 4.0, non-commercial).

## What is real and what is simulated

The brief asked for a working PMS without external integrations, so every outside system is simulated inside the
app and labelled as such:

| Simulated | How it behaves |
| --- | --- |
| Printers and finishing stations | Report progress and resin use, finish by themselves (10x speed by default), and can fail |
| Design services (AI Studio, SprintRay AI, Signature Design) | Return a design after a delay; times and fees are illustrative, not SprintRay prices |
| Scanner | **Simulate a scan** (front desk, clinical staff or admin) sends a new scan through the inbox |
| Clearinghouse and eligibility | Claims move through sent, received and paid on a schedule |
| Card processing | Accepts only published test card numbers |
| Texting and email | Messages appear in the app; nothing leaves it unless you configure ntfy or Resend |
| Claude for the agents | Without `PMS_ANTHROPIC_API_KEY`, keyword rules read patients' texts and templates word the replies; with a key, Claude does both, checked against the same rules |

Everything else is real: the database, business rules, permissions, audit trail, scheduling constraints and planner.

## Architecture

```mermaid
flowchart LR
  UI["React client<br/>(TypeScript, Vite, TanStack Query)"] -->|JSON over HTTPS, CSRF| API["ASP.NET Core API (.NET 10)"]
  API --> DB[("PostgreSQL 17")]
  API --> SIM["Simulators<br/>printers, designs, claims, messages"]
  API --> PLAN["Production planner<br/>and optimizer"]
```

- One container serves the API and the built client; PostgreSQL runs beside it.
- **One schedule for everything.** Appointments, print jobs and staff tasks are rows in one reservation table with a
  database overlap constraint. Two bookings can't hold the same chair, person or printer, whichever screen they come
  from.
- **Rules live on the server.** For example: one charge per completed procedure, approvals tied to a design
  revision, request IDs so a double tap never pays twice, and version checks on every edit.
- **The planner proposes; staff decide.** A plan is shown before it's applied, and it expires if anything it
  depended on changes.
- Design notes: [decisions](docs/DECISIONS.md), [architecture](docs/DENTAL_PMS_SAD.md),
  [progress by sprint](docs/PROGRESS.md), and a [comparison with flagship systems](docs/PMS_REVIEW_FINAL.md).

## Run it locally

With Docker running, from the repository root:

```sh
docker compose up --build
```

Open <http://localhost:8080>. The first build and seed take a few minutes. Copy `.env.example` to `.env` to change
the port or passwords. `docker compose down --volumes` resets the demo.

**Optional datasets.** The real 3D scans and X-rays are not in the repository because of their licences. Without
them, the app uses its built-in placeholders and everything still works. To add them, see
[scan-library/README.md](scan-library/README.md).

**Optional settings** (in `.env`):

| Setting | Effect |
| --- | --- |
| `PMS_SIM_SPEED` | Printer simulation speed (default 10) |
| `PMS_SHOWCASE=false` | A small seed instead of about thirty patients in production |
| `PMS_AUTOSTART=false` | Don't start the next print automatically |
| `PMS_ANTHROPIC_API_KEY` | Let Claude word patient messages; without it, standard wording is used |
| `PMS_NTFY_TOPIC`, `PMS_RESEND_*` | Send staff alerts to a phone or email (never with patient names) |

## Tests

| Suite | Count | Run |
| --- | --- | --- |
| Backend (xUnit, real PostgreSQL in Testcontainers) | 219 | `cd src/server && dotnet test` |
| Client (Vitest, typecheck, ESLint) | 47 | `cd src/client && npm ci && npm run typecheck && npm run lint && npm run test` |
| Browser (Playwright, Chromium, against a fresh Docker demo; phone and tablet widths too) | 32 | `cd tests/e2e && npm ci && npx playwright install chromium && npx playwright test` |

The browser tests start their own Compose project on port 18080 (`PMS_E2E_PORT` to change it).
`.github/workflows/ci.yml` runs all three.

For client development, run `npm run dev` in `src/client`; Vite proxies `/api` to a backend on
`http://localhost:5000`.

## Credits and licences

- **Tooth chart pictures:** rendered from Open Dental's tooth models as published in
  [OpenPMS Dental](https://github.com/Marysville-Dental-Center/OpenPMS-Dental), under the GNU AGPL v3 or later. See
  [NOTICE](src/client/public/teeth/NOTICE.md) and [the render tool](tools/tooth-chart/README.md).
- **3D scans:** [Teeth3DS](https://crns-smartvision.github.io/teeth3ds/) (research licence, downloaded separately,
  not redistributed).
- **X-rays:** DenPAR, Rasnayaka et al., *Scientific Data* 12, 1615 (2025), doi:10.1038/s41597-025-05906-9, CC BY 4.0.
- **Procedure codes:** CDT codes are used for demonstration only.

This is a prototype with synthetic data, not a validated clinical system.

## Copyright

© 2026 David Hernandez. All rights reserved, except the third-party parts credited above, which keep their own
licences. The code is public so it can be read and evaluated; no licence is granted to copy, modify or use it
otherwise.
