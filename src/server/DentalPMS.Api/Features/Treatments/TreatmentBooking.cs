using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Treatments;

internal sealed class TreatmentBooking(PmsDbContext database)
{
    // The caller holds the old and new patient resource locks and owns the appointment transaction.
    public async Task<string?> AssignAsync(Guid appointmentId, Guid patientId, Guid[]? requested,
        Guid actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var current = await ActiveLinksAsync(appointmentId, cancellationToken);
        if (await database.AppointmentTreatments.AnyAsync(link =>
            link.AppointmentId == appointmentId && link.Item.Plan.PatientId != patientId, cancellationToken))
        {
            return "An appointment with treatment history must retain its original patient.";
        }

        var wanted = requested?.ToHashSet() ?? current.Select(link => link.TreatmentItemId).ToHashSet();
        var currentById = current.ToDictionary(link => link.TreatmentItemId);
        if (current.Any(link => wanted.Contains(link.TreatmentItemId) &&
            (link.Item.Plan.PatientId != patientId || link.Item.Status != TreatmentStatus.Scheduled)))
        {
            return "Linked treatment must belong to the selected patient and remain scheduled.";
        }

        var newIds = wanted.Where(id => !currentById.ContainsKey(id)).ToArray();
        var items = newIds.Length == 0 ? [] : await database.TreatmentItems
            .Where(item => newIds.Contains(item.Id) && item.Plan.PatientId == patientId && item.Status == TreatmentStatus.Accepted)
            .ToListAsync(cancellationToken);
        if (items.Count != newIds.Length)
        {
            return "A selected treatment is no longer accepted and unscheduled for this patient.";
        }

        foreach (var link in current.Where(link => !wanted.Contains(link.TreatmentItemId)))
        {
            Release(link, actor, now);
        }

        foreach (var item in items)
        {
            item.TryTransition(TreatmentStatus.Scheduled, actor, now);
            database.AppointmentTreatments.Add(new AppointmentTreatment
            {
                Id = Guid.NewGuid(),
                AppointmentId = appointmentId,
                TreatmentItemId = item.Id,
                AssignedAt = now,
                AssignedById = actor
            });
        }

        return null;
    }

    public async Task ReleaseAsync(Guid appointmentId, Guid actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        foreach (var link in await ActiveLinksAsync(appointmentId, cancellationToken))
        {
            if (link.Item.Status == TreatmentStatus.Scheduled)
            {
                Release(link, actor, now);
            }
        }
    }

    private Task<List<AppointmentTreatment>> ActiveLinksAsync(Guid appointmentId, CancellationToken cancellationToken)
    {
        return database.AppointmentTreatments.Where(item => item.AppointmentId == appointmentId && item.ReleasedAt == null)
            .Include(item => item.Item).ThenInclude(item => item.Plan).ToListAsync(cancellationToken);
    }

    private static void Release(AppointmentTreatment link, Guid actor, DateTimeOffset now)
    {
        link.Item.TryTransition(TreatmentStatus.Accepted, actor, now);
        link.Release(actor, now);
    }
}
