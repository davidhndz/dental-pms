using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Treatments;

internal static class TreatmentWorklist
{
    public static IQueryable<TreatmentWorklistItem> Query(PmsDbContext database, Guid? patientId = null)
    {
        return from item in database.TreatmentItems.AsNoTracking()
               join patient in database.Patients on item.Plan.PatientId equals patient.Id
               where item.Status == TreatmentStatus.Accepted && patient.Active &&
                   (patientId == null || patient.Id == patientId)
               orderby item.UpdatedAt descending, item.Id
               select new TreatmentWorklistItem(item.Id, patient.Id, patient.FirstName + " " + patient.LastName,
                   item.ProcedureName, item.DurationMinutes);
    }
}
