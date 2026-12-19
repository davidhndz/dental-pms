# Dental PMS

A staff-facing dental practice management prototype for one practice. The release candidate includes the patient and visit workflow, manufacturing scheduling and delivery risk, and an operator-approved production optimizer.

## Run the demo

From the repository root with Docker Desktop or Docker Engine and Compose v2 running:

```sh
docker compose up --build
```

Open [Dental PMS](http://localhost:8080). Compose binds the application to loopback and keeps PostgreSQL on its internal network. The one-shot migration service applies the database schema and seeds staff accounts before the app starts.

| Username | Role |
| --- | --- |
| `admin` | Administrator |
| `frontdesk` | Front desk |
| `provider`, `provider2` | Clinical providers |
| `hygienist` | Hygienist |
| `assistant` | Dental assistant (reads the chart) |
| `manager` | Office manager (audit log, reports) |
| `billing` | Billing coordinator |

The synthetic demo password is `DentalDemo!2026` for the seeded accounts. Copy `.env.example` to `.env` to change the local port or the seed settings before initial startup. Existing accounts retain their passwords if you change the seed configuration later. Use HTTPS and your own credentials for any nonlocal deployment.

Sign in as `frontdesk` to register a patient or search for `garcia`. Open Ana García's profile to see the alert count. Sign in as `provider` to see the alert details and medical history. Sign in as `admin` to edit practice hours, provider availability, operatories, appointment types, staff accounts, and the procedure catalog.

In **Schedule**, switch the columns between providers and operatories, click a slot or choose **Book appointment**, and search for an active patient in the side drawer. Once a patient is chosen, click any open spot on the calendar to see the appointment as a dashed draft block; click elsewhere, drag or stretch the draft, or change the form to adjust it, and nothing is booked until you choose **Confirm appointment**. Drag a scheduled appointment to another time or column, or drag its bottom edge to change its length. Hatched areas are closed or unavailable. Switch to **Week** to see one provider or operatory across the week. In the drawer, choose a patient and appointment type, then **Find next available** to fill in a suggested time. To try the visit handoff, book with Dr. Morgan Ellis, check the patient in as `frontdesk`, and sign in as `provider` to start and complete the visit. Return to `frontdesk` to check out. The patient's profile shows their next booking and recent visits. Demo bookings, when first seeded, use the practice's configured hours on the current or next open weekday.

As `provider`, open a patient's **Dental chart**, mark tooth #30 examined, add a finding, and propose a procedure from that finding. In the patient's **Treatments** tab, record the patient's acceptance. Open the **Treatments** worklist to book the accepted item. Cancelling the appointment or marking it no show releases the treatment to that worklist.

Once a visit is in treatment, the assigned provider can choose **Record procedure** from the visit. If the service is billable, saving completion posts one charge at the recorded fee. Authorized front-desk staff can open **Billing** on the patient profile to record demo payments, make adjustments, or reverse a payment with a reason. A $250 charge and $100 payment result in a $150 balance.

Open **Visit note** from an encounter as its assigned provider. Save the SOAP draft and sign the version you reviewed. The patient’s **Notes** tab shows signed notes and their dated addenda. **Dashboard** shows appointments, patient flow, and accepted treatment awaiting booking. Sign in as `admin` to see production, net collections, and outstanding balances. Iris Wells has a synthetic completed visit with linked chart, note, treatment, and ledger records when a suitable demo slot is available.

Open **Production** to see every appliance the practice owes and where it is. The calendar shows each printer's jobs by day or week, with setup, printing, unload, and wash-and-cure steps and a line for the current time. Below it, cases are grouped by what needs attention, what still needs an order, what is in production, and what is ready for fitting. Choose a case to see its steps, scan, and fitting visit. Staff who own the next step get one button for it; when a print is done, **Printer cleared** unloads it, frees the printer and moves the next waiting job up (in the demo the next print also starts by itself; set `PMS_AUTOSTART=false` to turn that off), and a failed print has a one-click **Reprint**. **Schedule waiting cases** lets the system plan every waiting case and shows the result before anything is booked. The seeded demo fills Production with about thirty synthetic patients at every stage. Set `PMS_SHOWCASE=false` before first start for a small seed. As `admin`, use **Equipment and staff** to manage printers, finishing stations, qualifications, hours, and unavailable time. Manual requirement and job forms are under **Advanced** in a case. The demo records operator actions without sending commands to a printer. In the Docker demo the printers are simulated: running prints report progress and resin use, finish by themselves, and raise low-resin and expiry warnings, and an admin can change the speed (`PMS_SIM_SPEED`, default 10x), pause, or trigger a finished print, low resin, a failure or a ready design from the demo strip on Production. The **Materials** tab shows tanks, bottles and printer activity and lets staff refill or replace a vat. The case board is a Kanban (drag a card to its next column or press its button) with a **List** toggle. The bell in the header shows notifications for the signed-in person. For real phone or email alerts, set `PMS_NTFY_TOPIC` (a long random topic) or `PMS_RESEND_API_KEY`, `PMS_RESEND_FROM` and `PMS_RESEND_TO` before start; nothing leaves the app otherwise, and those messages never contain patient names. As `admin`, **Economics** shows what each appliance costs to make against a lab, with SprintRay's published prices where they exist and labelled estimates elsewhere.

In **Production → Timeline**, choose a date to see printers, staff, and stations. The printer lane shows both continuous occupation and active printing. When an operator is busy at print completion, enter a later unload time in the job plan to hold the printer through that wait. Review delivery deadlines and risk reasons in the timeline, then return to the corresponding queue item to reschedule production.

In **Production → Recommendations**, confirm the job’s input in the queue, then generate a plan. Compare the proposed printer and staff assignments, deadline slack, and printer time. Select **Confirm these assignments** and **Apply proposal** to schedule the recommended work. Proposals expire after ten minutes and need to be regenerated after a planning change. The optimizer schedules queued work across a seven-day window, checks setup starts in five-minute increments, and searches for up to five seconds. Results are best among the slots it evaluated. Printer occupation uses configured weekly hours at whole-minute resolution. A printer still occupied by an active or failed job is excluded until physical release.

Liveness is available at `/health/live`, readiness at `/health/ready`, and the local demo OpenAPI document at `/openapi/v1.json`. `docker compose down` stops the demo and preserves the database and cookie keys in named volumes. To start a separate empty demo, pass a new Compose project name and a free port. `docker compose down --volumes` deletes the data and keys for the selected project. Use it only when intentionally resetting disposable demo data.

## Architecture and limits

The React client and ASP.NET Core API run in one application container backed by PostgreSQL. Clinical appointments and manufacturing tasks use the same reservation table with an overlap constraint. Actual printer occupancy is tracked independently so a failed attempt can hold a printer until physical release. Optimizer proposals require staff approval and expire when their planning revision changes.

The demo uses synthetic records. Payments and printing are recorded by the application as simulated workflows. Server-side booking validation remains the final authority for every appointment. The optimizer searches a finite window and compares eligible options within a time budget. Hosted CI and tablet layouts have not been verified for this release candidate.

## Verify locally

Requires the .NET 10 SDK, Node.js 22.13 or newer within major 22, and Docker for the PostgreSQL integration tests.

```sh
cd src/server
dotnet restore --locked-mode
dotnet format --verify-no-changes --no-restore
dotnet build -c Release --no-restore
dotnet test -c Release --no-build
```

```sh
cd src/client
npm ci
npm run lint
npm run format:check
npm run test
npm run build
```

Browser tests start a disposable Compose project on port 18080, with a fresh database and separate volumes. Set `PMS_E2E_PORT` if that port is occupied.

```sh
cd tests/e2e
npm ci
npx playwright install chromium
npx playwright test
```

For a local frontend development server, run `npm run dev` in `src/client`. Vite proxies API requests to a backend listening on `http://localhost:5000`. Set `ConnectionStrings__Pms` to a reachable development database and `Demo__LoopbackHttp=true` for local HTTP. Run `dotnet run --project src/server/DentalPMS.Api -- --migrate` from the repository root to apply migrations. Set `Demo__Password` for that process if you want synthetic staff seeded. Run the API without `--migrate` to serve requests.

See [progress](docs/PROGRESS.md), [requirements](docs/DENTAL_PMS_LEAN_REQUIREMENTS.md), and the [implementation plan](docs/IMPLEMENTATION_PLAN.md) for the phase gates. S07 is the full P0 verification gate.
