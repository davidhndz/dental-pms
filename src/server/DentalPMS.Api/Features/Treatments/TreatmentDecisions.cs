using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Treatments;

internal sealed class TreatmentDecisions(PmsDbContext database, ResourceRegistry resources, TimeProvider clock)
{
    public async Task<IResult> RecordAsync(Guid id, TreatmentStatus next, TreatmentDecisionRequest request,
        HttpContext context, CancellationToken cancellationToken)
    {
        var patientId = await database.TreatmentItems.Where(item => item.Id == id)
            .Select(item => (Guid?)item.Plan.PatientId).SingleOrDefaultAsync(cancellationToken);
        if (patientId is null)
        {
            return Results.NotFound();
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var patient = await PatientEndpoints.LockPatientAsync(patientId.Value, database, resources, cancellationToken);
        if (patient is null || !patient.Active)
        {
            return TreatmentEndpoints.Inactive(context);
        }

        var item = await database.TreatmentItems.SingleAsync(item => item.Id == id, cancellationToken);
        if (request.ExpectedVersion != item.Version)
        {
            return ApiProblem.Stale(context);
        }

        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        if (!item.TryTransition(next, actor, now))
        {
            return ApiProblem.Result(context, 409, "That decision is unavailable for the current treatment status.", "INVALID_TREATMENT_STATE");
        }

        var link = await database.AppointmentTreatments.SingleOrDefaultAsync(row =>
            row.TreatmentItemId == id && row.ReleasedAt == null, cancellationToken);
        if (next == TreatmentStatus.Cancelled)
        {
            link?.Release(actor, now);
        }

        database.TreatmentDecisions.Add(new TreatmentDecision
        {
            Id = Guid.NewGuid(),
            TreatmentItemId = id,
            Decision = next,
            RecordedById = actor,
            RecordedAt = now,
            QuotedFee = item.QuotedFee
        });
        await database.SaveChangesAsync(cancellationToken);
        var clinical = await ClinicalAccess.ProviderIdAsync(context, database, cancellationToken) is not null;
        var response = TreatmentEndpoints.ToResponse(item, clinical, link?.ReleasedAt is null ? link?.AppointmentId : null);
        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(response);
    }
}
