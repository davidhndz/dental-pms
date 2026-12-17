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
