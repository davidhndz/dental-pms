using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Scheduling;

internal sealed class VisitService(PmsDbContext database, ResourceRegistry resources, BookingService bookings,
    TreatmentBooking treatment, TimeProvider clock)
{
    public async Task<IResult> TransitionAsync(Guid id, AppointmentStatus next, VisitActionRequest request,
        HttpContext context, CancellationToken cancellationToken)
    {
        if (!FieldValues.Optional(request.Reason, 200))
        {
            return ApiProblem.Invalid(context, "The cancellation reason must be at most 200 characters.");
        }

        var clinicalAction = next is AppointmentStatus.InTreatment or AppointmentStatus.Completed;
        if (clinicalAction && !context.User.IsInRole(StaffRoles.ClinicalProvider))
        {
            return ApiProblem.Result(context, 403, "Only the assigned clinical provider can start or complete this visit.", "ACCESS_DENIED");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var appointment = await bookings.LockAppointmentAsync(id, cancellationToken);
        if (appointment is null)
        {
            return Results.NotFound();
        }

        var reservations = await bookings.ActiveReservationsAsync(id, cancellationToken);
        foreach (var resourceId in reservations.Select(item => item.ResourceId).Distinct().Order())
        {
            await resources.LockAsync(resourceId, cancellationToken);
        }

        var actor = ApiProblem.ActorId(context);
        if (clinicalAction && !await database.Providers.AnyAsync(item =>
            item.Id == appointment.ProviderId && item.StaffId == actor && item.Active && item.Staff.Active, cancellationToken))
        {
            return ApiProblem.Result(context, 403, "Only the assigned clinical provider can start or complete this visit.", "ACCESS_DENIED");
        }

        if (request.ExpectedVersion != appointment.Version)
        {
            return ApiProblem.Stale(context);
        }

        var previous = appointment.Status;
        var now = clock.GetUtcNow();
        if (!appointment.TryTransition(next, actor, now, FieldValues.TrimmedOrNull(request.Reason)))
        {
            return ApiProblem.Result(context, 409, "That action is unavailable for the current visit status.", "INVALID_APPOINTMENT_STATE");
        }

        if (next is AppointmentStatus.Cancelled or AppointmentStatus.NoShow)
        {
            foreach (var reservation in reservations)
            {
                reservation.Release(now);
            }

            await treatment.ReleaseAsync(id, actor, now, cancellationToken);
        }

        bookings.RecordStatus(appointment, previous, actor, now);
        await database.SaveChangesAsync(cancellationToken);
        var response = await AppointmentQueries.FindAsync(database, id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(response);
    }
}
