# SprintRay PMS agent handoff

Use this file to record active work and handoffs across coding agents. Before editing overlapping files, check the active entries and coordinate with David. Add the branch or checkout, scope, verification, and anything the next agent needs to pick up. Keep secrets and patient data out of this file.

| Agent | Status | Scope | Checkout |
| --- | --- | --- | --- |
| Codex | Implemented and verified locally | S08 manufacturing foundations, including the production API, migration, queue, setup, and demo | `main`, starting at `9ab19d6` |
| Codex | Implemented and verified locally | S09 production timeline, delayed unload, and delivery risk | `main` |
| Codex | Implemented and verified locally | S10 optimizer, revision migration, and proposal review | `main` |
| Codex | Verified locally, source archive prepared | S11 release verification and source handoff | Working tree from S10 |

Verification covered 30 PostgreSQL tests, the 13 existing Chromium scenarios, the new production Chromium scenario, and 10 frontend unit tests. No hosted CI run was performed.

## Open follow-ups

- S07 next-available search can return times beyond its busy-data cutoff. The booking transaction still rejects conflicts.
- S07 next-available results can stay visible after the patient, duration, or resource filters change.

## S08 integration notes

- The workstation entry point is `/production`. API requests use `/api/v1/production`.
- Manufacturing persists planned work in the shared resource reservations table. A separate database index enforces actual printer occupancy, including failed and cancelled attempts awaiting physical release.
- Changes touch the existing scheduling reservation mapping, the database model snapshot, API registration, shell navigation, and demo seeding. Coordinate before editing those files or generating another migration.
- S09 owns the coordinated timeline and at-risk delivery reporting. Keep the first version of S08 migration immutable once another checkout has applied it.

## S09 handoff

- Production now has a Timeline view and optional delayed unload. Scope touched only manufacturing code, local styles, the production tests, and docs. No new migration.
- B01–B03 passed locally. David subsequently approved S10/P2.

## S10 handoff

- The optimizer is under `Features/Optimization`. The shared manual scheduler also handles atomic proposal apply and optional delayed post-processing.
- The revision migration adds a singleton row and triggers on planning inputs. Acquire the revision before taking resource locks in new planning transactions. Proposals are ephemeral and belong to the generating staff member.
- C01–C02 passed locally. S11 is the release and regression checkpoint.

## S11 handoff

- The S10 release candidate passed clean-source installs, the complete local test suite, and Compose restart and reseed persistence.
- Chromium is serial because the scenarios share one scheduling revision. The archive is intended for review before any external submission or push.
