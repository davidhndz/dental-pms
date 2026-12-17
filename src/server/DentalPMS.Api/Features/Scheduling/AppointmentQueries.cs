using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Scheduling;

internal static class AppointmentQueries
{
    public static IQueryable<AppointmentResponse> Project(PmsDbContext database, IQueryable<Appointment> appointments)
    {
        return from appointment in appointments.AsNoTracking()
               join patient in database.Patients on appointment.PatientId equals patient.Id
               join provider in database.Providers on appointment.ProviderId equals provider.Id
               join room in database.Operatories on appointment.OperatoryId equals room.Id
               join type in database.AppointmentTypes on appointment.AppointmentTypeId equals type.Id
               select new AppointmentResponse(
                   appointment.Id, appointment.PatientId, patient.FirstName + " " + patient.LastName,
                   appointment.ProviderId, provider.DisplayName, appointment.OperatoryId, room.Name,
                   appointment.AppointmentTypeId, type.Name, appointment.ScheduledStart, appointment.ScheduledEnd,
                   appointment.Status, appointment.ActualArrival, appointment.ActualStart, appointment.ActualEnd,
                   appointment.ActualCheckout, appointment.CancellationReason, appointment.Version);
    }

    public static Task<AppointmentResponse?> FindAsync(PmsDbContext database, Guid id, CancellationToken cancellationToken)
    {
        return Project(database, database.Appointments.Where(item => item.Id == id)).SingleOrDefaultAsync(cancellationToken);
    }
}
