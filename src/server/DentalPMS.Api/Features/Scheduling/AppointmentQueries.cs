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
                   appointment.ActualCheckout, appointment.CancellationReason, appointment.Version,
                   database.AppointmentTreatments.Where(link => link.AppointmentId == appointment.Id)
                       .OrderBy(link => link.AssignedAt).ThenBy(link => link.Id)
                       .Select(link => new AppointmentTreatmentResponse(link.TreatmentItemId, link.Item.ProcedureName,
                           link.Item.DurationMinutes, link.ReleasedAt == null)).ToList(),
                   appointment.ExamProviderId == null ? null : database.Providers.Where(item => item.Id == appointment.ExamProviderId)
                       .Select(item => new ExamBlock(item.Id, item.DisplayName, appointment.ExamStart!.Value, appointment.ExamEnd!.Value))
                       .FirstOrDefault(),
                   appointment.ConfirmedAt, appointment.ConfirmedVia,
                   new AppointmentFlags(
                       !database.Appointments.Any(earlier => earlier.PatientId == appointment.PatientId &&
                           earlier.Status != AppointmentStatus.Cancelled && earlier.Status != AppointmentStatus.NoShow &&
                           earlier.ScheduledStart < appointment.ScheduledStart),
                       database.MedicalHistory.Count(item => item.PatientId == appointment.PatientId && item.Active &&
                           (item.Type == Patients.MedicalHistoryType.Alert || item.Type == Patients.MedicalHistoryType.Allergy) &&
                           !database.MedicalHistory.Any(next => next.SupersedesId == item.Id)),
                       database.LedgerTransactions.Where(item => item.PatientId == appointment.PatientId).Sum(item =>
                           item.Type == Billing.LedgerKind.ProcedureCharge
                               ? item.Amount - (database.ChargeSettlements.Where(settled => settled.ChargeId == item.Id)
                                   .Select(settled => (decimal?)settled.Amount).FirstOrDefault() ?? item.InsuranceEstimate)
                               : item.Type == Billing.LedgerKind.DebitAdjustment || item.Type == Billing.LedgerKind.PaymentReversal
                                   ? item.Amount
                                   : -item.Amount) > 0,
                       database.EligibilityChecks.Any(check => !check.Active &&
                           database.PatientCoverages.Any(coverage => coverage.Id == check.CoverageId &&
                               coverage.PatientId == appointment.PatientId && coverage.EndedAt == null) &&
                           !database.EligibilityChecks.Any(later => later.CoverageId == check.CoverageId && later.CheckedAt > check.CheckedAt)),
                       database.IntakeSubmissions.Any(item => item.PatientId == appointment.PatientId && item.Status == "Pending")),
                   database.AppointmentTreatments.Where(link => link.AppointmentId == appointment.Id && link.ReleasedAt == null)
                       .Sum(link => (decimal?)link.Item.QuotedFee) ?? 0);
    }

    public static Task<AppointmentResponse?> FindAsync(PmsDbContext database, Guid id, CancellationToken cancellationToken)
    {
        return Project(database, database.Appointments.Where(item => item.Id == id)).SingleOrDefaultAsync(cancellationToken);
    }
}
