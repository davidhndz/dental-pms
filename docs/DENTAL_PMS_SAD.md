# Dental Practice Management System — Software Architecture Document (SAD)

**Version:** 1.0  
**Status:** Architecture baseline  
**Companion specification:** DENTAL_PMS_LEAN_REQUIREMENTS.md  
**Context:** 72-hour software engineering challenge  
**Scope:** Single-practice, staff-facing Dental PMS with staged in-office manufacturing and scheduling optimization

## 1. Purpose and governing constraints

This document establishes the technical design for implementing the companion SRS. Its decisions are normative. The SRS defines product functionality; this SAD defines its technical realization. Preserve SRS requirements and acceptance identifiers. Implement P0 first, P1 only after the P0 acceptance gate passes, and P2 only after the P1 gate passes.

The application SHALL operate without external services or printers in P0. All data SHALL be synthetic. The system is a demonstration prototype and SHALL NOT represent itself as HIPAA-compliant, clinically validated, device-certified, or production-ready.

Use one repository, one ASP.NET Core application, one browser frontend, one PostgreSQL database, and one deployable application container. Manufacturing is an internal module rather than an external service. Do not scaffold P1/P2 functionality before its delivery gate.

## 2. Architecture decisions

| ID | Decision | Rationale |
|---|---|---|
| ADR-01 | Modular monolith; feature-oriented vertical slices | Cohesive workflows without distributed infrastructure |
| ADR-02 | ASP.NET Core 10, C# 14, Minimal APIs | Typed API contracts, built-in middleware, fast implementation |
| ADR-03 | PostgreSQL 17, EF Core 10, Npgsql EF provider 10 | Transactions, relational constraints, time-range exclusion constraints |
| ADR-04 | One scoped application DbContext derived from IdentityDbContext | Shared unit of work across clinical, scheduling, and ledger operations |
| ADR-05 | React 19 + TypeScript 5 + Vite 7 SPA | Interactive staff workstation without SSR complexity |
| ADR-06 | ASP.NET Core Identity with same-origin secure cookie authentication and antiforgery validation | No browser-managed bearer tokens or custom identity provider |
| ADR-07 | REST/JSON with versioned API groups and OpenAPI contract | Explicit, stable browser/backend interface |
| ADR-08 | Resource registry and transactional reservations with PostgreSQL GiST exclusion constraint | Prevent double bookings across appointments and future fabrication tasks |
| ADR-09 | Synchronous in-process module calls; explicit transactional orchestration | No network boundaries inside the backend |
| ADR-10 | P2 deterministic C# scheduling heuristic behind a pure optimizer interface | Demonstrable feasibility and explanations without solver infrastructure |
| ADR-11 | Docker Compose deployment, compiled SPA served by ASP.NET Core | One-origin evaluator experience and repeatable environment |
| ADR-12 | xUnit, real PostgreSQL integration tests, Playwright | Verify business rules, concurrency, persistence and end-to-end workflows |

## 3. Technology stack

| Concern | Fixed selection |
|---|---|
| Backend runtime / API | .NET 10 LTS SDK and ASP.NET Core Web API, Minimal APIs |
| Backend language | C# 14, nullable reference types enabled |
| Database | PostgreSQL 17, official Docker image |
| ORM / migrations | EF Core 10, Npgsql.EntityFrameworkCore.PostgreSQL 10 |
| Auth / authorization | ASP.NET Core Identity; role-backed permission policies |
| Serialization | System.Text.Json; camelCase names and string enums |
| API documentation | ASP.NET Core OpenAPI |
| Errors | ASP.NET Core ProblemDetails |
| Server logs | Microsoft.Extensions.Logging structured JSON console provider |
| Frontend runtime | Node.js 22 LTS for build/dev; React 19, TypeScript 5 strict mode |
| Build | Vite 7; npm; committed package-lock.json |
| CSS / components | Tailwind CSS 4, shadcn/ui, Lucide icons |
| Routing | React Router 7 |
| Server state | TanStack Query 5 |
| Forms | React Hook Form 7 and Zod 4 |
| Network | Native Fetch wrapped in shared typed API client |
| Calendar | FullCalendar 6 standard React, timeGrid and interaction plugins |
| Odontogram | Original interactive React SVG components |
| Charts | Recharts 3 |
| P1 production timeline | React + CSS Grid, horizontal time axis and resource rows |
| P2 scheduling | In-process deterministic C#, no external optimizer dependency |
| Tests | xUnit, ASP.NET Core WebApplicationFactory, Testcontainers.PostgreSql, Vitest, Playwright |
| Deployment | Docker multi-stage build, Docker Compose v2, GitHub Actions |

Pin resolved dependencies in npm lockfile and .NET package lock/configuration files; use supported patch releases within selected lines. Build with compatible package versions, commit lockfiles, and restore deterministically. Do not use FullCalendar Premium, commercial scheduler components, a Python service, or OR-Tools in the 72-hour implementation. Dependency versions shown are selected major lines, not a verified package lock.

## 4. System and deployment views

```text
Staff browser
    React SPA (feature pages, forms, SVG, calendar)
    TanStack Query / typed Fetch client
              |
              | HTTPS, JSON, session cookie + CSRF token
              v
ASP.NET Core (single application process)
    API /v1 -> auth -> validation -> application handlers
    Patients | Practice | Scheduling | Clinical | Treatments
    Billing | Dashboard | Manufacturing [P1] | Optimizer [P2]
              |
              | EF Core / Npgsql, SQL, transactions
              v
PostgreSQL (one database, persistent Docker volume)
```

The API is the sole authority for state transitions, scheduling rules, authorization, money, clinical records and production readiness. The frontend renders server data and requests operations; it does not independently commit domain state. The database is the durable source of truth. Dashboard and schedule queries use persisted records, not a duplicated analytics store.

### 4.1 Repository layout

```text
DentalPMS/
  docs/
    DENTAL_PMS_LEAN_REQUIREMENTS.md
    DENTAL_PMS_SAD.md
  src/
    server/
      DentalPMS.Api/
        Features/
          Auth/
          Practice/
          Patients/
          Scheduling/
          Clinical/
          Treatments/
          Billing/
          Dashboard/
          Manufacturing/         # P1
          Optimization/          # P2
        Infrastructure/
          Persistence/
            PmsDbContext.cs
            Migrations/
            Seed/
          Identity/
          Middleware/
        Shared/
        Program.cs
        DentalPMS.Api.csproj
      DentalPMS.Tests/
    client/
      src/
        app/                     # router, providers
        components/ui/
        components/shared/
        features/
          auth/
          dashboard/
          patients/
          scheduling/
          clinical/
          treatments/
          billing/
          practice/
          manufacturing/         # P1
        layouts/
        lib/                     # http, query client, date/money helpers
        main.tsx
      package.json
      package-lock.json
  tests/e2e/
  .github/workflows/ci.yml
  Dockerfile
  compose.yaml
  .env.example
  README.md
```

Each backend feature contains its own entities, EF configurations, DTOs, endpoint mapping, validators and application handlers. Use endpoint groups per feature and dependency injection for scoped application services. Keep endpoints thin; handlers coordinate business operations; entities enforce lifecycle transitions; persistence configurations describe storage constraints. Use direct EF Core DbContext access in handlers rather than generic repositories, a mediator package or duplicate DTO-to-entity abstraction layers. Map public DTOs explicitly; never serialize EF entities directly.

## 5. Module ownership and dependencies

| Module | Owns | Dependencies / exposed behavior |
|---|---|---|
| Auth | Identity users, roles, permission policies, account activation and sessions | Identity store; maps authenticated actor to staff ID |
| Practice | Staff, provider designation, operatories, operating hours, timezone, appointment types | Creates resource identities through Scheduling; provider availability managed via Scheduling |
| Patients | Patient record, demographics, responsible party, minimal insurance reference, medical history | Creates patient resource identity through Scheduling; provides patient lookup |
| Scheduling | Resources, recurring availability, exceptions, appointments, reservations, visit timestamps, appointment-treatment association | Reads valid patients/providers/operatories; invokes Treatments to assign or release eligible items |
| Clinical | Tooth examinations/findings, clinical notes, addenda | References patient, appointment and acting provider; applies clinician-confirmed changes requested by Treatments |
| Treatments | Procedure catalog, plans, treatment items, decisions, completed procedures | Reads patient, appointment and catalog; orchestrates Clinical and Billing at completion |
| Billing | Append-only ledger and balance projections | Accepts completed-procedure charge from Treatments; records manual payment and corrective reversal |
| Dashboard | Read-only queries and DTO projections | Reads scheduling, treatments and billing; applies authorization |
| Manufacturing (P1) | Printers, post-processing stations, staff qualifications, fabrication requirements, print jobs and production tasks | Reuses Scheduling reservations; references Treatments and delivery appointments |
| Optimization (P2) | Pure scheduling input/result types and algorithm | Reads immutable planning snapshots through Manufacturing; returns proposals, never writes data |

Cross-module writes go through the owning module's explicit application service within the caller's transaction. Read projections join across tables where needed. No module makes HTTP requests to another module. Shared contains only cross-cutting primitives such as time intervals, actor context, error codes and pagination. Dependencies on domain entities are explicit; do not introduce a generic workflow engine or universal entity model.

## 6. Persistence architecture

### 6.1 Database conventions

- Database name: `dental_pms`; one application schema (`public`) for EF domain tables and ASP.NET Identity tables.
- UUID primary keys and explicit foreign keys; restrict deletion of referenced historical records. Use soft deactivation for patients, staff, providers, operatories, printers and catalog items.
- Use snake_case table/column names for domain tables. Identity uses its built-in table mappings.
- Use `timestamptz` and UTC instants for scheduled/actual timestamps, `date` for dates of birth, local `time` for repeating working hours, and integer minutes for durations. API timestamps must include an offset; normalize to UTC. Store practice IANA timezone (seed: America/Los_Angeles). Convert calendar dates and recurring hours in that zone; reject invalid/ambiguous local times unless an explicit offset removes ambiguity.
- Money: C# decimal and PostgreSQL numeric(12,2), USD; API serializes monetary values as decimal strings. No floating-point balance arithmetic. TypeScript displays cents or formatted strings; backend is authoritative.
- Store enums as constrained strings and enforce legal transitions in handlers. Use UUID version tokens on mutable appointment, finding, treatment, draft note, job and configuration records. Client sends expected version on update; conflicting update returns 409.
- Record creator, updater and timestamps on mutable business records; immutable clinical/financial records retain acting user and insertion time. Use injected TimeProvider for testable time.
- Use EF Core migrations for schema and custom SQL constraints. Disable EnsureCreated. All queries use parameterized EF Core expressions or parameterized SQL.

### 6.2 P0 logical tables and constraints

| Table | Principal fields / relationships |
|---|---|
| practice | id (singleton), name, timezone, contact details |
| staff | id, identity_user_id unique FK, name, resource_id unique FK, active |
| provider | id, staff_id unique FK, display_name, active |
| operatory | id, name, resource_id unique FK, active |
| practice_hours | day_of_week, local_start, local_end |
| appointment_type | id, name, default_duration_minutes, active |
| patient | id, resource_id unique FK, first/last name, birth_date, phone, email, responsible_party, primary_provider_id, insurance_carrier/member_reference, active |
| medical_history_entry | patient_id FK, type (condition/allergy/medication/alert), text, active, author_id, timestamp |
| schedulable_resource | id, type (Patient/Staff/Operatory), active |
| resource_availability | resource_id FK, day_of_week, local_start, local_end |
| resource_unavailability | resource_id FK, start_at, end_at, reason |
| appointment | patient_id, provider_id, operatory_id, appointment_type_id, scheduled_start/end, status, actual_arrival/start/end/checkout, cancellation_reason, version |
| appointment_status_event | appointment_id, previous/new status, changed_by, changed_at |
| resource_reservation | resource_id, appointment_id FK, start_at, end_at, released_at |
| appointment_treatment | appointment_id FK, treatment_item_id FK, assigned_at, released_at; unique active association per treatment item |
| tooth_examination | patient_id, tooth_number, provider_id, examined_at |
| tooth_finding | patient_id, tooth_number, condition, surfaces, note, author, recorded_at, supersedes_id, resolved_at, resolved_by, version |
| procedure_catalog | id, unique code, name, fee, duration_minutes, requires_tooth/surface, active |
| treatment_plan | patient_id, provider_id, name, created_at |
| treatment_item | plan_id, catalog_id, optional tooth/surfaces/finding_id, quoted_fee, duration_minutes, status, version |
| treatment_decision | treatment_item_id, decision, recorded_by, recorded_at, quoted_fee_at_decision |
| completed_procedure | patient_id, appointment_id, provider_id, optional unique treatment_item_id, catalog_id, fee_snapshot, tooth/surfaces, completed_at, request_id unique |
| clinical_note | patient_id, appointment_id, author_id, SOAP fields, status, signed_by, signed_at, version |
| clinical_note_addendum | note_id, author_id, content, created_at |
| ledger_transaction | patient_id, type, positive amount, procedure_id nullable, reference_transaction_id nullable, description, payment_method, transaction_at, recorded_by, request_id unique |

All domain tables have UUID IDs except naturally unique singleton/config rows. Foreign keys connect related domain records; validate cross-record patient consistency in application handlers. Each completed planned procedure references a unique treatment item. Every billable completed procedure has exactly one original procedure charge through a partial unique index on ledger_transaction.procedure_id where type = 'ProcedureCharge'. User and author attribution is retained after deactivation. Index patient names/normalized search fields, appointment date/provider/status, treatment plan patient, treatment item status, clinical history patient/time, and ledger patient/time.

### 6.3 Resource reservation integrity

Create one resource identity for each patient, staff member and operatory. Providers reuse their staff resource; never create another schedulable identity for that provider. A staff member who also operates a printer uses the same resource ID for both roles.

Use half-open intervals [start, end); enforce start < end. Reserve patient, clinical staff and operatory over the full appointment in P0. Exclusion constraints reject overlap even during concurrent writes. Install `btree_gist` via migration:

```sql
CREATE EXTENSION IF NOT EXISTS btree_gist;

ALTER TABLE resource_reservation
ADD CONSTRAINT ck_reservation_interval
CHECK (end_at > start_at);

ALTER TABLE resource_reservation
ADD CONSTRAINT ex_resource_reservation_no_overlap
EXCLUDE USING gist (
  resource_id WITH =,
  tstzrange(start_at, end_at, '[)') WITH &&
)
WHERE (released_at IS NULL);
```

Keep released rows for history. Cancellation, no-show, and rescheduling release superseded reservations; completed appointments retain their historical planned intervals. On reschedule, release old reservations and insert replacements inside one transaction; failed insertion rolls back the release. Lock affected resource registry rows in sorted UUID order before validating working hours, exceptions and active state; configuration writes use the same locks and reject newly introduced conflicts with future bookings. Use the exclusion constraint as final authority. Translate PostgreSQL exclusion violation SQLSTATE 23P01 to HTTP 409 RESOURCE_CONFLICT; include conflict context when available without exposing unauthorized records.

## 7. Core transactional workflows

### 7.1 Appointment booking and patient flow (SCH, EXT)

1. Authenticate actor and verify permission.
2. Validate patient/provider/operatory and treatment item ownership; check active state and duration.
3. Begin transaction. Acquire resource locks; validate practice hours, provider hours, exceptions and current reservations.
4. Insert appointment, reserve all three resources, attach accepted treatment items, record status event.
5. Commit. Return DTO. On failure, roll back all writes.

A calendar availability result is advisory until booking commits. Cancellation and no-show release capacity and return incomplete scheduled items to Accepted. Rescheduling preserves associations. Do not reserve a patient outside office hours; patient availability is represented by existing bookings in P0.

States:

```text
Scheduled -> CheckedIn -> InTreatment -> Completed -> CheckedOut
Scheduled -> Cancelled
Scheduled -> NoShow
CheckedIn -> Cancelled
```

Record actual arrival, treatment start, treatment end and checkout on their corresponding transitions. No direct status editing, no silent backwards transitions. Clinical visit completion does not complete individual procedures. If the actual visit runs over, display overrun against later appointments; do not silently change their planned reservations.

### 7.2 Clinical chart and treatment lifecycle (CHR, TRT)

Store observation, proposed treatment, completed procedure and billing charge as distinct records. Record examination separately from findings; absence of findings never means healthy. Maintain findings as append-only observations with attributed resolution or supersession. Derive SVG display from current findings, examination records, and planned/completed treatment projections.

```text
Proposed -> Accepted -> Scheduled -> Completed
Proposed -> Declined
Proposed/Accepted/Scheduled -> Cancelled
Scheduled -> Accepted (appointment cancellation)
```

Treatment acceptance creates a decision record; quoted fee and duration are snapshotted on the treatment item. Price/procedure changes before completion require renewed acceptance. Prevent scheduling of declined or cancelled items. When completing a performed planned service, the encounter must be InTreatment, belong to the patient and identify its authorized acting provider; the item must be accepted/scheduled for that encounter. A same-visit accepted item is linked to the current encounter within the completion transaction.

A completion handler locks or version-checks the treatment item, records completed procedure, updates treatment status, applies explicitly confirmed tooth chart changes, posts a ledger charge and commits in one transaction. For an unplanned performed service, accept a procedure catalog reference, visit, clinical details and request UUID; snapshot performed-service fee and create completed procedure plus charge in the same transaction. Repeated request UUID with matching payload returns existing result; mismatch returns 409. Unique indexes prevent duplicate completion/charge even under concurrency. A zero-fee performed procedure has no charge.

### 7.3 Clinical documentation (CLN)

Draft notes are editable by their author under the clinical write policy and optimistic concurrency. Signing is an explicit provider action, records signer and timestamp, and closes the note to edits. Signature applies only to the submitted note version. Corrections are separately stored timestamped addenda. All clinical records are provider-attributed. Use application state checks and a database trigger rejecting UPDATE/DELETE on signed notes (except no-op updates); addenda remain separate.

### 7.4 Billing (BIL)

Ledger rows are immutable after insertion; use a database trigger rejecting UPDATE/DELETE. Types: ProcedureCharge, Payment, DebitAdjustment, CreditAdjustment, PaymentReversal. Amounts are positive; transaction type supplies sign. Reversal references original payment; a unique partial index prevents reversing a payment twice. Reversal amount equals original amount. Adjustments require reason. Payments and manual adjustments accept a stable request UUID and return original result on matching retry.

```text
Balance = SUM(charges + debit adjustments + payment reversals
              - payments - credit adjustments)
```

Do not clamp individual balances to zero; negative balances represent patient credits. Dashboard outstanding balance sums positive account balances only. Production uses completed billable procedure fee and actual completion date. Collections use payments minus payment reversals by transaction date, not treatment estimates or charges. Record money only; never store card credentials or communicate with a payment gateway.

## 8. API contract

All application routes are prefixed `/api/v1`. Use JSON request/response DTOs, camelCase, string enums, UTC ISO 8601 timestamps and UUIDs. GET lists support date filters or pagination (`page`, `pageSize`, default 25, maximum 100). Calendar uses `from` inclusive, `to` exclusive. Mutations use cancellation tokens and explicit validation; all entity IDs are checked against required relationships. Use OpenAPI to describe endpoints and DTOs. Authentication/CSRF endpoints are same-origin.

| Area | Method and path (relative to /api/v1) |
|---|---|
| Identity | GET /auth/csrf; POST /auth/login; GET /auth/me; POST /auth/logout |
| Practice | GET/PUT /practice; GET/POST/PUT /staff, /providers, /operatories, /appointment-types, /procedures with ID on updates; GET/PUT /resources/{id}/availability |
| Patients | GET/POST /patients; GET/PUT /patients/{id}; POST /patients/{id}/deactivate; GET/POST /patients/{id}/medical-history; PUT /patients/{id}/medical-history/{entryId} |
| Scheduling | GET/POST /appointments; GET/PUT /appointments/{id}; GET /availability; POST /appointments/{id}/check-in, /start, /complete, /check-out, /cancel, /no-show |
| Chart | GET /patients/{id}/chart; POST /patients/{id}/examinations; POST /patients/{id}/findings; POST /findings/{id}/amend |
| Treatments | GET /patients/{id}/treatment-plans; POST /treatment-plans; POST /treatment-plans/{id}/items; POST /treatment-items/{id}/accept, /decline, /cancel, /complete; GET /treatment-items/unscheduled; POST /appointments/{id}/performed-procedures |
| Notes | GET /patients/{id}/clinical-notes; POST /clinical-notes; PUT /clinical-notes/{id}; POST /clinical-notes/{id}/sign, /addenda |
| Billing | GET /patients/{id}/ledger; POST /patients/{id}/payments, /adjustments; POST /ledger/{id}/reverse |
| Dashboard | GET /dashboard?date=YYYY-MM-DD |

An appointment create/reschedule payload includes patientId, providerId, operatoryId, appointmentTypeId, scheduledStart, durationMinutes, treatmentItemIds, and expectedVersion for reschedule. Server computes scheduledEnd. Return 201 for new resources, 200 for actions with resulting DTO, 204 for no-content operations.

ProblemDetails responses contain status, title, detail, code, traceId and field errors where applicable. 400 for validation, 401 unauthenticated, 403 unauthorized, 404 absent/inaccessible record, 409 conflict or invalid state, 500 internal error. No stack traces or sensitive data in public errors. Example:

```json
{
  "status": 409,
  "title": "Scheduling conflict",
  "code": "RESOURCE_CONFLICT",
  "detail": "The requested provider is unavailable.",
  "traceId": "example-trace"
}
```

## 9. Authentication and authorization

Identity stores password hashes and staff-linked accounts. Seed Administrator, FrontDesk and ClinicalProvider accounts; no public registration. Admin manages/deactivates staff accounts. Authenticate using Identity SignInManager. Enable password lockout and session expiry (8-hour maximum; no persistent remember-me). Revalidate account active status and authorization on each request. Persist data-protection keys in a dedicated volume.

HTTPS deployment uses Secure and HttpOnly auth cookie, SameSite=Lax. Use ASP.NET Core antiforgery token endpoint and an X-CSRF-TOKEN request header for all unsafe HTTP methods including login/logout. Vite proxies same-origin API requests during development. Do not put auth tokens or patient data in localStorage. Clear TanStack Query cache at logout. Restrict API endpoints by default; explicitly allow anonymous login, CSRF and minimal health probes. In production avoid exposed API docs; enable OpenAPI in development/demo configuration only.

| Policy group | Administrator | FrontDesk | ClinicalProvider |
|---|---|---|---|
| Staff/practice configuration | Yes | No | No |
| Patient demographics/search | Yes | Yes | Yes |
| Appointment and check-in/out management | Yes | Yes | Yes |
| Begin/complete clinical encounter | No | No | Yes |
| Relevant medical alerts | Yes | Limited alert summary | Yes |
| Record patient-reported conditions, allergies and medications | Yes | Yes | Yes |
| Author clinical alert / confirm reviewed history | No | No | Yes |
| Full medical/clinical records | No unless clinical role | No | Yes |
| Clinical findings, treatment authorization, procedure completion, note signature | No | No | Yes |
| Record treatment decision / scheduling | Yes | Yes | Yes |
| Ledger and payment recording | Yes | Yes | No |
| Practice financial reporting | Yes | No | No |
| Manufacturing planning (P1) | Yes | Yes | Yes |

Backend applies granular policies, not role names embedded in UI logic. ClinicalProvider permissions require an active provider mapping. FrontDesk sees only clinical context necessary to schedule (treatment service, estimated duration, acceptance status), not clinical findings or notes. P1 production execution requires assigned staff responsibility and qualification independent of application authorization.

## 10. Frontend application structure

Use one React SPA, route-based feature modules, one app shell and patient workspace layout. Browser routes:

- /login
- /dashboard
- /schedule
- /patients
- /patients/:id (overview, medical, appointments, chart, treatments, notes, billing tabs)
- /treatments (unscheduled worklist)
- /settings
- /manufacturing (P1)
- /manufacturing/optimization (P2)

Store remote records in TanStack Query; form data in React Hook Form; temporary selection, modal and view state in React state. Use Zod for client form validation and backend validators for authoritative validation. Shared Fetch wrapper attaches CSRF header, serializes request, parses typed responses and ProblemDetails, and handles 401/403. No Redux, Axios, global event bus, offline cache or optimistic financial/clinical mutations.

Use patient-scoped query keys and invalidate affected chart, treatments, appointments, ledger and dashboard queries after committed mutations. Poll schedule/dashboard/production views every 30 seconds while visible and refresh on window focus; no WebSocket service. A reservation conflict returns user to the form without discarding input. Render a visible loading, empty and error state. Respect authorized tabs and data; backend still enforces access.

Calendar: FullCalendar standard timeGrid daily view, provider/operatory filters, date navigation, create/edit/cancel dialogs, slot selection via interaction plugin. Do not implement a premium resource-column view. Odontogram: original SVG upper/lower arches with all 32 permanent teeth, keyboard-selectable tooth/surface controls, status legend and historical panel. Derive visual styling from clinical/treatment state rather than persisting display colors. Dashboard: summary cards, today's schedule, patient flow and authorized production/collection chart derived from API.

## 11. P1 manufacturing architecture

P1 adds Manufacturing and extends Scheduling without modifying the P0 clinical or billing lifecycle.

| Table | Fields / relationships |
|---|---|
| printer | resource_id FK, name, compatibility tags, active |
| post_processing_station | resource_id FK, name, active |
| staff_qualification | staff_id, task_type, compatibility tag |
| fabrication_requirement | treatment_item_id, nullable delivery_appointment_id, required_by, input_ready_at/by, compatibility_tag, readiness status |
| print_job | fabrication_requirement_id, attempt_number, status, printer_id, setup/print/unload/postprocess estimated minutes, predicted_ready_at, actual_setup_at, actual_release_at, actual_ready_at, version |
| production_task | print_job_id, type, planned start/end, assigned staff/station, actual start/end, status |

Add Printer and PostProcessingStation resource types. Extend reservation with nullable print_job_id and production_task_id FKs plus CHECK exactly one owner (appointment, print job, task). All resource bookings use existing exclusion constraint. A job owns one continuous printer interval from setup start through unload end, including machine-only printing and waiting for unload. Setup/unload/postprocess tasks own their separate staff reservations; postprocess also reserves station. Do not reserve printer for postprocess. Validate compatibility, availability and dependencies in one transaction. Print/station hours are independent from staff calendars; closed-hours printing disabled in prototype.

States: Queued -> Scheduled -> Setup -> Printing -> AwaitingUnload -> PostProcessing -> Ready. Failed/Cancelled transitions retain attempt history. Operator confirms every transition; input must be ready before setup; actual unload precedes postprocess and explicit readiness confirmation. No inference of clinical approval. Failed or cancelled in-progress jobs hold the printer until operator confirms physical release. Enforce one occupied job per printer by a partial unique index on printer_id where actual_setup_at IS NOT NULL AND actual_release_at IS NULL. Never start a second job on an occupied machine even if its planned reservation is free.

Maintain planned and actual times independently. When actual readiness or expected release exceeds planned time, show blocked/at-risk future jobs and affected delivery visits. Do not overwrite adjacent reservations to hide real conflicts; authorized staff must reschedule future work before starting it. A delayed printer remains physically unavailable. A failed attempt stays historical and replacement starts as new queued job. Delivery risk is Ready status not confirmed by appointment start, or predicted readiness later than required_by (or earlier active delivery appointment start, when linked). Keep accepted treatment status unchanged by manufacturing.

P1 API:
- GET/POST /printers; PUT /printers/{id}
- GET/POST /post-processing-stations; GET/PUT /staff/{id}/qualifications
- GET/POST /fabrication-requirements; PUT /fabrication-requirements/{id}; POST /fabrication-requirements/{id}/confirm-input
- GET/POST /print-jobs; GET /print-jobs/{id}; POST /print-jobs/{id}/schedule, /reschedule, /advance, /fail, /cancel, /release
- GET /production/timeline?from=&to=

The production timeline uses CSS Grid with time axis, printers/staff/stations rows, occupied intervals and milestones; render required-by/appointment risk separately. All durations are operator-entered demo estimates.

## 12. P2 deterministic optimization

P2 adds a pure C# optimizer with immutable input and output records, not a separate deployed service.

```csharp
public interface IScheduleOptimizer
{
    OptimizationResult Optimize(
        OptimizationRequest request,
        CancellationToken cancellationToken);
}
```

Request: eligible queued jobs, duration estimates, compatibility/qualifications, resource availability, existing reservations, confirmed appointments, required-by times, planning window and snapshot revision. Result: one proposed plan, per-job planned resource intervals, predicted readiness, slack, unresolved reasons and aggregate metrics. No DbContext, network calls or persistence in optimizer.

Algorithm: earliest-deadline-first job ordering, stable UUID tie-break; finite seven-day planning horizon starting now, 5-minute candidate-start increments, durations in whole minutes. For each queued input-ready job, enumerate compatible printer/staff/station combinations and candidate setup starts. Determine printing end, earliest feasible unload, and earliest feasible postprocess respecting preceding tasks, contiguous printer occupation, available hours, qualifications, current bookings and already selected proposals. Hard constraints reject overlaps, incompatibility and precedence violations. Score feasible candidates lexicographically: missed deadline indicator, lateness in minutes, blocked printer waiting minutes, predicted ready time, stable IDs. Choose best candidate, add its reservations to working snapshot, then continue. A late-but-feasible candidate is explicitly flagged; infeasible jobs return a reason. Stop at a five-second computation budget, retaining feasible proposals and labeling unprocessed jobs. Do not claim global optimality.

Add a singleton scheduling_revision row in P2. Each planning-relevant mutation locks/increments this revision within its transaction (acquire before resource locks). Capture input and revision in one repeatable-read snapshot. Plan approval uses server-generated proposal ID bound to actor and snapshot revision with ten-minute expiration, stored in memory for this single-process prototype. POST /production/recommendations calculates proposal; POST /production/recommendations/{id}/apply locks the revision row, verifies proposal revision, validates approval, versions, live reservations, job states, qualifications, deadlines and resource availability, then commits all proposed assignments atomically or returns 409 STALE_PROPOSAL. Never move confirmed clinical appointments or existing fixed production commitments. On changes or failure, mark stale recommendations and allow user to regenerate.

Display deadline slack (deadline minus predicted readiness), predicted vs actual readiness, scheduled printer occupation minutes, active print minutes and occupation ratio (scheduled occupied minutes intersecting configured available printer time divided by available minutes). No utilization ratio when denominator is zero.

## 13. Runtime, deployment and operations

- Development: ASP.NET Core on localhost:5000, Vite on localhost:5173 with /api proxy, PostgreSQL on localhost:5432. Bind database development port to loopback only.
- Demo Compose deployment: one app container serves API and Vite-built static assets (SPA fallback excludes /api and health routes), one PostgreSQL container and a one-shot migration/seeding service using the application image. Database stays on internal Compose network; named volume persists rows and data-protection keys.
- Multi-stage Dockerfile uses Node 22 build for npm ci/npm run build, .NET 10 SDK for restore/publish and ASP.NET Core 10 runtime image for execution. No Node runtime in final image.
- Evaluator startup: `docker compose up --build`; database health gate, apply migrations once, perform idempotent demo seed, then start app. Demo binding is loopback; HTTPS is required for any non-local network deployment. Explicit local demo cookie exception only for loopback HTTP. Document local access port and demo credentials; secrets/config via .env (ignored) and .env.example.
- Seed relative to practice-local current date, with stable IDs, 10–15 fake patients, two providers, admin/front desk, two or three chairs, 8–12 demo procedures and coherent linked appointment/clinical/ledger records; add P1 seed only after P1 is implemented. Seed never overwrites user-created records.
- GET /health/live returns process liveness, /health/ready checks database/migration readiness without leaking details.
- Structured logging: request trace ID, route, duration, status, operation, entity ID and outcome; never log request bodies, note content, insurance identifiers, passwords, cookies or tokens.
- GitHub Actions restores pinned dependencies, builds frontend/backend, runs unit/integration tests and Playwright core flow against Compose; no cloud infrastructure dependency. README documents setup, environment, demo accounts, tests, migration and reset commands.

## 14. Verification and traceability

| SRS gate | Required verification |
|---|---|
| A01 | Playwright patient registration/search/booking; verify persisted relationships |
| A02 | PostgreSQL integration tests overlap provider/patient/chair, adjacent time allowed, two concurrent conflicting inserts: one succeeds |
| A03 | Workflow integration test actual timestamps and waiting queue |
| A04 | Chart component/unit tests and API integration finding/acceptance/worklist |
| A05 | Cancel accepted scheduled item; verify released capacity and restored accepted state |
| A06 | Concurrent duplicate completion integration test and forced failure rollback: one performed record and one charge |
| A07 | Signed-note update rejected; addendum retained |
| A08 | $250 charge/$100 payment = $150; reversal and dashboard calculations |
| A09 | Unauthenticated/unauthorized clinical write/signature, CSRF failure, disabled user rejection |
| A10 | Compose restart without reseeding/overwriting existing data; verify persisted records and metrics |
| B01 | Two overlapping printer reservations rejected by PostgreSQL |
| B02 | Shared staff resource constraint and delayed-unload/physical machine occupation, station contention |
| B03 | Fabrication delay flags patient appointment; no automatic reschedule |
| C01 | Optimizer deterministic fixture with expected deadline, precedence, interval and qualification feasibility |
| C02 | Failed attempt/staff exception invalidates old proposal; stale apply rejected atomically |

Unit tests cover interval math, lifecycle states, money, timezone conversion and optimizer scoring. Integration tests use WebApplicationFactory with real PostgreSQL via Testcontainers, run migrations and verify authorization, database constraints, transactions and concurrency; no EF in-memory substitute. Core Playwright scenario runs receptionist registration/scheduling, clinical provider exam/treatment/signature, front-desk payment and checkout. P1/P2 test fixtures only enter after respective gate.

## 15. Implementation gates and explicit exclusions

1. Foundation: repository, Compose, migrations, Identity, app shell.
2. P0: practice/patients -> reservation-backed scheduling -> clinical chart/treatment/notes -> billing/dashboard -> acceptance A01–A10.
3. P1: manufacturing data and shared-reservation booking -> timeline and readiness risks -> B01–B03.
4. P2: immutable scheduling snapshot, deterministic recommendations, reviewed atomic apply -> C01–C02.

Do not introduce microservices, Kubernetes, Redis, message brokers, GraphQL, event sourcing, mediator/CQRS infrastructure, multiple databases, separate Python services, LLMs, commercial scheduler licenses, actual printer control or telemetry, or claims/payment integrations. The prototype does not model physical safety, clinical device compatibility validation or real production process settings. The shared reservation model is the sole proactive extensibility investment; all other deferred capabilities remain outside P0.

## 16. Technical references

Reference documentation underpinning adopted design decisions:

- [.NET support lifecycle](https://learn.microsoft.com/en-us/dotnet/core/releases-and-support)
- [EF Core 10](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-10.0/whatsnew)
- [Npgsql EF Core 10](https://www.npgsql.org/efcore/release-notes/10.0.html)
- [PostgreSQL 17 range types and exclusion constraints](https://www.postgresql.org/docs/17/rangetypes.html)
- [FullCalendar standard and Premium plugin distinction](https://fullcalendar.io/docs/plugin-index)
- [ASP.NET Core antiforgery protection](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery)
- [Job-shop scheduling concepts](https://developers.google.com/optimization/scheduling/job_shop)

These are architecture decisions, not implementation evidence. This SAD fixes the technical baseline; no source code, schema migration, deployment or test execution is authorized or represented as completed by this document.
