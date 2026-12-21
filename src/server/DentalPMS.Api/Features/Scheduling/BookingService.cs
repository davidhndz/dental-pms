using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DentalPMS.Api.Features.Scheduling;

internal sealed class BookingService(
    PmsDbContext database, ResourceRegistry resources, TreatmentBooking treatment, TimeProvider clock)
{
    public async Task<IResult> SaveAsync(
        Guid? id, AppointmentRequest request, HttpContext context, CancellationToken cancellationToken)
    {
        if (!ValidRequest(request, out var start))
        {
            return ApiProblem.Invalid(context, "Enter a valid start time, duration, and distinct treatment items.");
        }

        // Callers that already hold a scheduling transaction (such as appliance ordering) book inside it, so a later
        // failure rolls the appointment back together with their other writes.
        await using var transaction = database.Database.CurrentTransaction is null
            ? await database.BeginSchedulingWriteAsync(cancellationToken) : null;
        Appointment? appointment = null;
        var previousReservations = new List<ResourceReservation>();
        if (id is Guid existingId)
        {
            appointment = await LockAppointmentAsync(existingId, cancellationToken);
            if (appointment is null)
            {
                return Results.NotFound();
            }

            if (appointment.Version != request.ExpectedVersion)
            {
                return ApiProblem.Stale(context);
            }

            if (appointment.Status != AppointmentStatus.Scheduled)
            {
                return ApiProblem.Result(context, 409, "Only scheduled appointments can be rescheduled.", "INVALID_APPOINTMENT_STATE");
            }

            previousReservations = await ActiveReservationsAsync(existingId, cancellationToken);
        }

        // Practice configuration takes an exclusive lock on the same row before editing hours or the timezone.
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT id FROM practice WHERE id = {PracticeProfile.SingletonId} FOR SHARE", cancellationToken);
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT id FROM appointment_type WHERE id = {request.AppointmentTypeId} FOR SHARE", cancellationToken);

        var bookingResources = await LookupResourcesAsync(request, cancellationToken);
        if (bookingResources is null)
        {
            return ApiProblem.Invalid(context, "Select an existing patient, provider, and operatory.");
        }

        Guid? examResource = null;
        if (request.ExamProviderId is Guid examProvider)
        {
            examResource = await database.Providers.Where(item => item.Id == examProvider && item.Active && item.Staff.Active)
                .Select(item => (Guid?)item.Staff.ResourceId).SingleOrDefaultAsync(cancellationToken);
            if (examResource is null || examProvider == request.ProviderId)
            {
                return ApiProblem.Invalid(context, "Choose another active provider for the exam.");
            }
        }

        // Reschedules serialize on both the old and new resources before releasing either slot.
        var toLock = bookingResources.All.Concat(previousReservations.Select(item => item.ResourceId));
        if (examResource is Guid examLock) toLock = toLock.Append(examLock);
        foreach (var resourceId in toLock.Distinct().Order())
        {
            await resources.LockAsync(resourceId, cancellationToken);
        }

        var type = await database.AppointmentTypes.AsNoTracking().SingleOrDefaultAsync(
            item => item.Id == request.AppointmentTypeId && item.Active, cancellationToken);
        if (type is null || !await ResourcesAreActiveAsync(request, bookingResources, cancellationToken))
        {
            return Conflict(context, "A selected patient, provider, operatory, or appointment type is inactive.");
        }

        var end = start.AddMinutes(request.DurationMinutes ?? type.DefaultDurationMinutes);
        var conflict = await CheckSlotAsync(bookingResources, start, end, id, cancellationToken);
        if (conflict is not null)
        {
            return Conflict(context, conflict);
        }

        DateTimeOffset? examStart = null, examEnd = null;
        if (examResource is Guid examId)
        {
            var minutes = request.ExamMinutes ?? 10;
            if (request.ExamOffsetMinutes is not int offset || offset < 0 || minutes is < 5 or > 60 ||
                start.AddMinutes(offset + minutes) > end)
            {
                return ApiProblem.Invalid(context, "The exam must fit inside the visit.");
            }

            examStart = start.AddMinutes(offset);
            examEnd = examStart.Value.AddMinutes(minutes);
            var examConflict = await CheckExamAsync(examId, examStart.Value, examEnd.Value, id, cancellationToken);
            if (examConflict is not null)
            {
                return Conflict(context, examConflict);
            }
        }

        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        var isNew = appointment is null;
        appointment ??= new Appointment { Id = Guid.NewGuid() };
        if (isNew)
        {
            appointment.Initialize(actor, now);
            database.Appointments.Add(appointment);
            RecordStatus(appointment, null, actor, now);
        }
        else
        {
            // The exclusion constraint is checked per statement. Persist releases before inserting replacements.
            foreach (var reservation in previousReservations)
            {
                reservation.Release(now);
            }

            await database.SaveChangesAsync(cancellationToken);
            appointment.MarkChanged(actor, now);
        }

        appointment.PatientId = request.PatientId;
        appointment.ProviderId = request.ProviderId;
        appointment.OperatoryId = request.OperatoryId;
        appointment.AppointmentTypeId = request.AppointmentTypeId;
        if (appointment.ScheduledStart != start)
        {
            // A confirmation is for a time; a moved visit needs confirming again.
            appointment.ConfirmedAt = null;
            appointment.ConfirmedVia = null;

            // A part that was due exactly at the fitting is due at the new fitting time. Without this a fitting moved
            // later (for a late print) still counted as late against the old time.
            var previousStart = appointment.ScheduledStart;
            foreach (var due in await database.FabricationRequirements
                         .Where(item => item.DeliveryAppointmentId == appointment.Id && item.RequiredBy == previousStart)
                         .ToListAsync(cancellationToken))
            {
                due.RequiredBy = start;
                due.MarkChanged(actor, now);
            }
        }

        appointment.ScheduledStart = start;
        appointment.ScheduledEnd = end;
        appointment.ExamProviderId = examResource is null ? null : request.ExamProviderId;
        appointment.ExamStart = examStart;
        appointment.ExamEnd = examEnd;
        var treatmentConflict = await treatment.AssignAsync(
            appointment.Id, request.PatientId, request.TreatmentItemIds, actor, now, cancellationToken);
        if (treatmentConflict is not null)
        {
            return ApiProblem.Result(context, 409, treatmentConflict, "TREATMENT_UNAVAILABLE");
        }

        foreach (var resourceId in bookingResources.All)
        {
            database.Reservations.Add(new ResourceReservation
            {
                Id = Guid.NewGuid(),
                AppointmentId = appointment.Id,
                ResourceId = resourceId,
                StartAt = start,
                EndAt = end
            });
        }

        if (examResource is Guid examReservation)
        {
            database.Reservations.Add(new ResourceReservation
            {
                Id = Guid.NewGuid(),
                AppointmentId = appointment.Id,
                ResourceId = examReservation,
                StartAt = examStart!.Value,
                EndAt = examEnd!.Value
            });
        }

        AppointmentResponse? result;
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            result = await AppointmentQueries.FindAsync(database, appointment.Id, cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.ExclusionViolation, ConstraintName: "ex_resource_reservation_no_overlap" })
        {
            return Conflict(context, "A selected resource was booked by another request. Choose a different slot.");
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ux_active_appointment_treatment" })
        {
            return ApiProblem.Result(context, 409, "A selected treatment is already linked to another appointment.", "TREATMENT_UNAVAILABLE");
        }

        return isNew ? Results.Created($"/api/v1/appointments/{appointment.Id}", result) : Results.Ok(result);
    }

    public async Task<IResult> CheckAvailabilityAsync(
        AppointmentRequest request, Guid? excluding, HttpContext context, CancellationToken cancellationToken)
    {
        if (!ValidRequest(request, out var start))
        {
            return ApiProblem.Invalid(context, "Enter a start time with a UTC offset and a valid duration.");
        }

        var bookingResources = await LookupResourcesAsync(request, cancellationToken);
        var appointmentType = await database.AppointmentTypes.AsNoTracking().SingleOrDefaultAsync(
            item => item.Id == request.AppointmentTypeId && item.Active, cancellationToken);
        if (bookingResources is null || appointmentType is null ||
            !await ResourcesAreActiveAsync(request, bookingResources, cancellationToken))
        {
            return Results.Ok(new { available = false, reason = "A selected resource or appointment type is unavailable." });
        }

        var end = start.AddMinutes(request.DurationMinutes ?? appointmentType.DefaultDurationMinutes);
        var reason = await CheckSlotAsync(bookingResources, start, end, excluding, cancellationToken);
        return Results.Ok(new { available = reason is null, reason, scheduledEnd = end });
    }

    public async Task<Appointment?> LockAppointmentAsync(Guid id, CancellationToken cancellationToken)
    {
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT id FROM appointment WHERE id = {id} FOR UPDATE", cancellationToken);
        return await database.Appointments.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
    }

    public Task<List<ResourceReservation>> ActiveReservationsAsync(Guid id, CancellationToken cancellationToken)
    {
        return database.Reservations.Where(item => item.AppointmentId == id && item.ReleasedAt == null)
            .ToListAsync(cancellationToken);
    }

    public void RecordStatus(Appointment appointment, AppointmentStatus? previous, Guid actor, DateTimeOffset now)
    {
        database.AppointmentEvents.Add(new AppointmentStatusEvent
        {
            Id = Guid.NewGuid(),
            AppointmentId = appointment.Id,
            PreviousStatus = previous,
            NewStatus = appointment.Status,
            ChangedById = actor,
            ChangedAt = now
        });
    }

    private static bool ValidRequest(AppointmentRequest request, out DateTimeOffset start)
    {
        return ScheduleTime.TryInstant(request.ScheduledStart, out start) &&
            start >= DateTimeOffset.MinValue.AddDays(1) &&
            start <= DateTimeOffset.MaxValue.AddDays(-1) &&
            request.DurationMinutes is not (< 1 or > 1440) &&
            (request.TreatmentItemIds is null || (request.TreatmentItemIds.Length <= 50 &&
                request.TreatmentItemIds.Distinct().Count() == request.TreatmentItemIds.Length));
    }

    private async Task<BookingResources?> LookupResourcesAsync(AppointmentRequest request, CancellationToken cancellationToken)
    {
        var patient = await database.Patients.Where(item => item.Id == request.PatientId)
            .Select(item => (Guid?)item.ResourceId).SingleOrDefaultAsync(cancellationToken);
        var provider = await database.Providers.Where(item => item.Id == request.ProviderId)
            .Select(item => (Guid?)item.Staff.ResourceId).SingleOrDefaultAsync(cancellationToken);
        var room = await database.Operatories.Where(item => item.Id == request.OperatoryId)
            .Select(item => (Guid?)item.ResourceId).SingleOrDefaultAsync(cancellationToken);
        return patient is Guid patientId && provider is Guid providerId && room is Guid roomId
            ? new BookingResources(patientId, providerId, roomId) : null;
    }

    private async Task<bool> ResourcesAreActiveAsync(
        AppointmentRequest request, BookingResources booking, CancellationToken cancellationToken)
    {
        return await database.Resources.CountAsync(item => booking.All.Contains(item.Id) && item.Active, cancellationToken) == 3 &&
            await database.Patients.AnyAsync(item => item.Id == request.PatientId && item.Active, cancellationToken) &&
            await database.Providers.AnyAsync(item => item.Id == request.ProviderId && item.Active && item.Staff.Active, cancellationToken) &&
            await database.Operatories.AnyAsync(item => item.Id == request.OperatoryId && item.Active, cancellationToken);
    }

    private async Task<string?> CheckSlotAsync(
        BookingResources booking, DateTimeOffset start, DateTimeOffset end, Guid? excluding, CancellationToken cancellationToken)
    {
        var timezone = await database.Practice.Select(item => item.Timezone).SingleAsync(cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timezone);
        var hours = await database.PracticeHours.Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd))
            .ToListAsync(cancellationToken);
        if (!ScheduleTime.Covers(hours, start, end, zone))
        {
            return "The appointment falls outside practice hours.";
        }

        var providerHours = await database.ResourceAvailability.Where(item => item.ResourceId == booking.Provider)
            .Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToListAsync(cancellationToken);
        if (!ScheduleTime.Covers(providerHours, start, end, zone) ||
            await database.ResourceUnavailability.AnyAsync(item =>
                booking.All.Contains(item.ResourceId) && item.StartAt < end && item.EndAt > start, cancellationToken))
        {
            return "A selected resource is unavailable during that time.";
        }

        var conflicts = await database.Reservations.Where(item => booking.All.Contains(item.ResourceId) &&
                item.ReleasedAt == null && (excluding == null || item.AppointmentId != excluding) && item.StartAt < end && item.EndAt > start)
            .Select(item => item.ResourceId).Distinct().ToListAsync(cancellationToken);
        if (conflicts.Contains(booking.Patient)) return "This patient already has an appointment during that time.";
        if (conflicts.Contains(booking.Provider)) return "This provider already has an appointment during that time.";
        if (conflicts.Contains(booking.Operatory)) return "This operatory is already booked during that time.";
        return null;
    }

    /// <summary>The examining doctor must be working and free for the exam minutes only, not the whole visit.</summary>
    private async Task<string?> CheckExamAsync(Guid resource, DateTimeOffset start, DateTimeOffset end, Guid? excluding,
        CancellationToken cancellationToken)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(cancellationToken));
        var hours = await database.ResourceAvailability.Where(item => item.ResourceId == resource)
            .Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToListAsync(cancellationToken);
        if (!ScheduleTime.Covers(hours, start, end, zone) || await database.ResourceUnavailability.AnyAsync(item =>
                item.ResourceId == resource && item.StartAt < end && item.EndAt > start, cancellationToken))
        {
            return "The examining doctor is not working at that time.";
        }

        return await database.Reservations.AnyAsync(item => item.ResourceId == resource && item.ReleasedAt == null &&
                (excluding == null || item.AppointmentId != excluding) && item.StartAt < end && item.EndAt > start, cancellationToken)
            ? "The examining doctor is busy at that time."
            : null;
    }

    private static IResult Conflict(HttpContext context, string reason)
    {
        return ApiProblem.Result(context, 409, reason, "RESOURCE_CONFLICT");
    }

    private sealed record BookingResources(Guid Patient, Guid Provider, Guid Operatory)
    {
        public Guid[] All { get; } = [Patient, Provider, Operatory];
    }
}
