# Dental PMS — Coding and Maintainability Standards

**Version:** 1.0  
**Status:** Proposed engineering standards; no implementation authorized.  
**Applies to:** All agents and contributors implementing DENTAL_PMS_LEAN_REQUIREMENTS.md and DENTAL_PMS_SAD.md.

## 1. Primary rule

Write software as if a developer unfamiliar with the challenge will maintain it next month. Optimize for clarity, correct domain behavior, predictable conventions and meaningful tests. Do not optimize for minimum line count, clever syntax, excessive abstraction or repetitive generated scaffolding.

Use natural, descriptive English names. A reader should understand a method's purpose, data ownership and failure behavior without tracing every call. Prefer simple, explicit control flow and small, cohesive components.

## 2. Repository-wide conventions

- Follow the approved feature-oriented modular monolith structure. Keep files near the feature that owns them.
- Use UTF-8, LF line endings, a final newline and no trailing whitespace.
- C#: four-space indentation, Allman braces, one statement per line.
- TypeScript/TSX: two-space indentation, semicolons, single quotes, trailing commas in multiline structures.
- SQL: four-space indentation, uppercase keywords, snake_case identifiers.
- Keep lines around 100–120 characters; wrap signatures, expressions and JSX when clarity benefits. Do not force awkward wrapping of short readable expressions.
- Blank lines separate logical operations, not every statement. One blank line between methods/related declaration groups. No decorative banners, excessive blank lines or embedded progress notes.
- Use .editorconfig for shared rules, dotnet format for C#, ESLint and Prettier for frontend. Use consistent checked-in configuration rather than manual formatting preferences.
- Maintain compiler warnings discipline; nullable references and TypeScript strict checks remain enabled. Do not silence warnings/errors to achieve a passing build.
- When editing a file, preserve valid local conventions unless they conflict with these rules. Avoid repository-wide churn.

## 3. Naming rules

| Item | Convention | Example |
|---|---|---|
| C# types, public members, enums | PascalCase | AppointmentStatus, CreateAppointmentAsync |
| C# locals and parameters | camelCase | selectedProvider, availableMinutes |
| C# private fields | _camelCase | _dbContext, _timeProvider |
| C# interfaces | I + PascalCase | IScheduleOptimizer |
| C# async methods returning Task/ValueTask | Async suffix | GetPatientAsync |
| C# constants | PascalCase | DefaultPageSize |
| TypeScript types/components | PascalCase | PatientProfile, AppointmentResponse |
| TypeScript functions/variables | camelCase | loadAppointments, selectedTooth |
| React hooks | use + descriptive name | usePatientLedger |
| Frontend constant values | UPPER_SNAKE_CASE for fixed shared constants | MAX_PAGE_SIZE |
| API routes | plural lowercase nouns, kebab-case actions | /treatment-items/{id}/complete |
| JSON fields | camelCase | scheduledStart, quotedFee |
| Database tables/columns | snake_case | resource_reservation, released_at |
| Test names | readable behavior-based descriptions | Booking_WhenProviderIsReserved_ReturnsConflict |

Name variables for domain meaning, not type or implementation detail. Prefer identifiers that include units when relevant: `durationMinutes`, `requiredByUtc`, `quotedFee`, `balanceInCents`. Use Id consistently for identifier suffixes. For collections, plural nouns; for booleans, meaningful predicates (`isActive`, `hasConflict`, `canSignNote`).

| Avoid | Prefer |
|---|---|
| `p`, `pt`, `obj`, `data1` | `patient`, `appointmentRequest` |
| `res` (ambiguous response/resource/result) | `reservation`, `response`, `bookingResult` |
| `doStuff()`, `processData()` | `ReleaseAppointmentReservationsAsync()` |
| `HandleEverything()` | `CompleteProcedureAsync()` |
| `temp`, `val` | `quotedFee`, `availableStartTime` |
| `ScheduleManagerHelper` | `AppointmentBookingService` |
| `a`, `b` in domain comparisons | `existingInterval`, `requestedInterval` |
| `GetInfo()` | `GetPatientProfileAsync()` |

Short names are acceptable in genuinely small, obvious scopes, such as loop index `i` or a conventional lambda parameter like `patient => patient.Id`. Do not use arbitrary abbreviations; accepted domain terms include API, DTO, ID, UTC, SOAP and PMS.

## 4. Readable methods and design

- A method should perform one coherent business operation. Extract a named helper when a block expresses a reusable or independently understandable rule.
- Prefer 10–50 lines for ordinary methods and handlers; longer orchestration is acceptable when keeping a transaction readable. Do not split purely to satisfy a line limit.
- Limit nesting with guard clauses; avoid long ternary chains, nested conditionals, side effects hidden in expressions and unnecessary fluent chains.
- Keep parameters few and meaningful. Use a typed request DTO when an operation naturally needs several fields. Avoid unexplained bool parameters and tuples with unclear positions.
- Prefer named enums, records and domain types to magic strings and numbers. A number with obvious mathematical meaning is fine; business thresholds must have a defined source.
- Use early return for invalid conditions, then express the happy path in order.
- Do not introduce generic base classes, service factories, repository abstractions or interface layers without an immediate use. Interfaces are justified for meaningful boundaries such as IScheduleOptimizer, not every class.
- Keep one primary public type per C# file and match file names to type; co-locate tiny related private/internal types when clearer.
- No invented abstractions for P1/P2 during P0. Reuse time interval and reservation primitives as the SAD specifies.

Illustrative style (not implementation; method is pure and assumes validated intervals):

```csharp
public static bool Overlaps(
    DateTimeOffset existingStart,
    DateTimeOffset existingEnd,
    DateTimeOffset requestedStart,
    DateTimeOffset requestedEnd)
{
    return existingStart < requestedEnd &&
           existingEnd > requestedStart;
}
```

Avoid encoding the same domain rule in multiple unrelated places. The UI can mirror a rule to improve feedback, but backend validation and database constraints remain authoritative.

## 5. C# / ASP.NET Core

- Enable nullable reference types; model optional values explicitly. Do not use null-forgiving operators just to silence the compiler.
- Use `var` when the type is apparent from the initializer; use explicit types when meaning would otherwise be unclear.
- Use modern C# features where they improve readability. Prefer conventional constructors and clear properties over syntactic tricks.
- Use records for immutable request/response DTOs; domain entities hold lifecycle methods and meaningful invariants.
- Keep Minimal API handlers thin. Endpoint mapping handles HTTP concerns; application services coordinate validation and business operations; EF configuration owns persistence mapping.
- Use dependency injection and scoped DbContext/application services. Do not instantiate a new DbContext per module in a multi-module transaction.
- Use async/await for database and network I/O. Pass cancellation tokens through the full request path. Never use .Result, .Wait(), async void (except unavoidable framework events), fire-and-forget database writes, or Task.Run to disguise synchronous I/O.
- Distinguish expected domain failures from unexpected exceptions. Map validation, authorization, state and conflict failures to the SAD's ProblemDetails contract. Log unexpected failures once at the boundary; do not swallow errors.
- Explicitly validate authenticated actor and record relationships before any clinical or billing mutation. Do not trust client-supplied actor IDs, fees, balance or record states.
- Use `TimeProvider` rather than scattering DateTime.Now calls.
- Use structured message templates with meaningful fields. Never log patient contact details, medical history, clinical notes, credential values, raw request bodies or tokens.

Illustrative structure:

```csharp
public async Task<AppointmentResponse> CreateAppointmentAsync(
    CreateAppointmentRequest request,
    CancellationToken cancellationToken)
{
    // Validate the request and reserve all required resources atomically.
    // Return a mapped response only after the transaction succeeds.
}
```

The above is a naming/signature illustration, not a complete compilable handler.

## 6. Database and transaction quality

- Use EF Core migrations and explicit relational constraints. Review generated migration SQL, especially constraints, defaults, nullability, indexes and data-destructive operations.
- Use UUID FKs, UTC instants, half-open intervals, decimal money and status names from SAD. Never use float/double for ledger calculations or JavaScript floating-point arithmetic as a financial authority.
- Use AsNoTracking for read-only projections; select only required fields into DTOs. Avoid N+1 queries, unbounded list queries and loading entire tables unnecessarily.
- Parameterize SQL. No concatenated user inputs in SQL.
- Use one transaction for operation groups with shared invariants, especially booking/rescheduling, procedure completion/chart update/charge and approved production plan application.
- Acquire resource locks in specified order, revalidate availability in the transaction and use the database exclusion constraint as the final concurrent booking guard.
- Idempotent retries and unique constraints protect completed procedures and ledger writes. Handle known constraint errors specifically, not every database error as a conflict.
- Preserve immutable signed notes and posted ledger entries; corrections are separate records. Do not mutate historical quotes or clinical observations.
- Do not make destructive migrations, truncate/reset a database, discard existing rows or remove a persistent volume without explicit user approval. Use a separate disposable test database.
- Seed synthetic records with stable IDs and valid relationships. Seeding is idempotent and must not overwrite user-created data.

## 7. React / TypeScript

- TypeScript strict mode; no `any`, unchecked type assertions, ts-ignore or non-null assertions to mask uncertainty. Narrow unknown input with validation or type guards.
- Use function components and hooks; do not add class components or unnecessary global state.
- Use feature folders for pages, API functions, hooks, components and types. Shared UI remains domain-agnostic; domain-specific components stay in their feature.
- Name components for what they display or do: PatientSearch, AppointmentForm, Odontogram, LedgerTable. Prefer focused components over 500-line pages. Extract components when they have a coherent purpose, not merely because markup repeats twice.
- Use one public component per file by default. Component filenames use PascalCase.tsx; hooks use useName.ts; API files use descriptive kebab-case names.
- TanStack Query owns server state; React Hook Form owns forms; React state owns transient UI state. Do not clone query data into global stores or use effects to synchronize derived values unnecessarily.
- Call hooks consistently and use dependency lists correctly. Prefer derived values over duplicated state.
- A shared typed Fetch client handles API URLs, JSON, CSRF, error parsing and 401/403; feature-specific API functions expose domain operations.
- Query keys include patient, appointment, resource or range identifiers. Invalidate only affected query families after committed success; do not optimistically mutate clinical/financial data.
- Never place patient data or credentials in localStorage. Never include medical data in URLs or browser console logs.
- Each interactive workflow must have loading, empty, success, validation and error states. Keep entered form data on failed submission.
- Use semantic buttons/labels, keyboard navigation, visible focus and textual status labels; color cannot be the only status signal.
- Use original UI and odontogram artwork, consistent spacing, compact information-dense layouts and readable typography. Reuse shadcn components rather than duplicating them.
- No nonfunctional controls. Hide unavailable future features rather than rendering placeholder pages or fake data.

Example naming and layout:

```tsx
type AppointmentSummaryProps = {
  patientName: string;
  providerName: string;
  status: AppointmentStatus;
};

export function AppointmentSummary({
  patientName,
  providerName,
  status,
}: AppointmentSummaryProps) {
  return (
    <article>
      <h3>{patientName}</h3>
      <p>{providerName}</p>
      <StatusBadge status={status} />
    </article>
  );
}
```

## 8. Comments and documentation

Comments explain **why** a decision exists, not what a clearly named line does.

Good:

```csharp
// Keep the printer reserved until unloading completes.
// The estimated printing end does not release physical capacity.
```

Avoid:

```csharp
// Increment the counter by one.
counter++;
```

- Document non-obvious constraints, transaction boundaries, concurrency protection, timezones, idempotency and optimizer limitations.
- Use XML documentation for public contracts or complex domain algorithms when useful; avoid mechanically documenting every getter and property.
- Do not include agent chatter, development timestamps, apologetic comments, implementation transcript or excessive section banners in source.
- TODO items must reference a tracked task ID and must not substitute for required behavior. Remove completed TODOs before release.
- Maintain README startup instructions and architecture decisions where they matter. Do not duplicate the SRS/SAD into every feature.

## 9. Testing standards

- Test externally observable behavior and important invariants rather than implementation details.
- Use arrange–act–assert with descriptive fixtures and deterministic data; use TimeProvider/test clocks.
- Tests must be independent, repeatable and not require a network or production database.
- Backend integration tests use real PostgreSQL with Testcontainers, migrations and actual authentication/authorization; never substitute in-memory EF for database constraint tests.
- Verify success and failure: overlapping reservations, concurrent inserts, rollback, duplicate completion, signed-note edit rejection, unauthorized endpoints, disabled accounts and stale optimizer approval.
- Use focused Vitest checks for interval visualization, chart interactions, formatters and component behavior. Playwright verifies user workflows across roles.
- Prefer names that state scenario and expected outcome. One test should demonstrate one behavior, while setup helpers remain readable.
- Do not weaken or delete a test simply because it fails. Correct the underlying issue or record the actual unresolved failure.
- Use synthetic fixtures, no external credentials. Never claim a test passed if it was not executed.

## 10. Formatting and verification commands

During S01 establish checked-in scripts/configuration consistent with SAD and these standards. Use root-relative documented commands; replace paths with actual repo location only if required.

| Check | Expected command |
|---|---|
| C# formatting | `dotnet format --verify-no-changes` from server solution |
| Backend build | `dotnet build --configuration Release` |
| Backend tests | `dotnet test --configuration Release` |
| Frontend install | `npm ci` |
| Frontend lint | `npm run lint` |
| Frontend formatting | `npm run format:check` |
| Type check | `npm run typecheck` |
| Frontend unit tests | `npm run test` (non-watch) |
| Frontend build | `npm run build` |
| E2E | `npx playwright test` from configured E2E workspace |
| Demo startup | `docker compose up --build` |

New scripts must have clear names and exit nonzero on failure. During a sprint run targeted checks; at phase gates and release run the complete relevant suite. Report failing or not-run checks honestly. Do not spend quota on formatting unrelated files.

## 11. Definition of code review readiness

Before handing off any task or sprint, inspect the diff and verify:

- [ ] Feature matches the SRS and architecture decisions; no unauthorized scope or dependency.
- [ ] Names are natural, specific and consistent across C#, TypeScript and database.
- [ ] Whitespace, formatting and method/component boundaries are readable.
- [ ] No unnecessary abstractions, repeated logic, dead code or hidden side effects.
- [ ] Backend checks auth, relationships, validation, concurrency and transaction boundaries.
- [ ] UI reflects committed data, meaningful errors and role-aware access.
- [ ] Unit/integration/E2E coverage is appropriate; actual results recorded.
- [ ] Migrations preserve required records and correctly enforce constraints.
- [ ] No secrets, real patient data, sensitive logs or hardcoded demo metrics.
- [ ] README and progress records describe any relevant changes or remaining issues.
- [ ] No fake success, placeholder workflow or misleading product claim.

If code is incomplete, preserve a named checkpoint and report the limitation. Do not pretend completion to satisfy a sprint goal.

**Standard:** The source should be straightforward enough that a new engineer can explain its behavior, extend it safely, and debug failures without reconstructing the original agent session.
