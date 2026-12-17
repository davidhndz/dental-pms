using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Scheduling;

internal static class BookingConfiguration
{
    public static IResult HasBookings(HttpContext context)
    {
        return Shared.ApiProblem.Result(context, 409,
            "This change conflicts with an upcoming appointment. Reschedule or cancel that appointment first.",
            "RESOURCE_CONFLICT");
    }

    public static IQueryable<Appointment> Upcoming(PmsDbContext database, DateTimeOffset now)
    {
        return database.Appointments.AsNoTracking().Where(item => item.ScheduledEnd > now &&
            (item.Status == AppointmentStatus.Scheduled || item.Status == AppointmentStatus.CheckedIn ||
                item.Status == AppointmentStatus.InTreatment));
    }

    public static IQueryable<Appointment> UpcomingFor(PmsDbContext database, Guid resourceId, DateTimeOffset now)
    {
        return Upcoming(database, now).Where(item => database.Reservations.Any(reservation =>
            reservation.AppointmentId == item.Id && reservation.ResourceId == resourceId && reservation.ReleasedAt == null));
    }
}
