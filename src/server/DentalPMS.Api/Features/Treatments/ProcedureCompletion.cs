using System.Globalization;
using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DentalPMS.Api.Features.Treatments;

internal sealed class ProcedureCompletion(PmsDbContext database, BookingService bookings, ResourceRegistry resources, TimeProvider clock)
{
    public Task<IResult> PlannedAsync(Guid id, CompletePlannedRequest request, HttpContext context, CancellationToken token)
    {
        return CompleteAsync(new Submission(request.RequestId, request.AppointmentId, id, request.ExpectedVersion,
            null, null, [], request.ChartChange), context, token);
    }

    public Task<IResult> UnplannedAsync(Guid id, CompleteUnplannedRequest request, HttpContext context, CancellationToken token)
    {
        return CompleteAsync(new Submission(request.RequestId, id, null, null, request.CatalogId,
            request.ToothNumber, (request.Surfaces ?? []).Order().ToArray(), request.ChartChange), context, token);
    }

    private async Task<IResult> CompleteAsync(Submission request, HttpContext context, CancellationToken token)
    {
        if (request.RequestId == Guid.Empty)
        {
            return ApiProblem.Invalid(context, "A request ID is required.");
        }

        var fingerprint = RequestIdentity.Fingerprint(request);
        var actor = ApiProblem.ActorId(context);
        await using var transaction = await database.BeginSchedulingWriteAsync(token);
        await RequestIdentity.LockAsync(database, "procedure", request.RequestId, token);
        var appointment = await bookings.LockAppointmentAsync(request.AppointmentId, token);
        if (appointment is null)
        {
            return Results.NotFound();
        }

        foreach (var resource in (await bookings.ActiveReservationsAsync(appointment.Id, token))
            .Select(item => item.ResourceId).Distinct().Order())
        {
            await resources.LockAsync(resource, token);
        }

        if (await ClinicalAccess.ProviderIdAsync(context, database, token) != appointment.ProviderId)
        {
            return Denied(context);
        }

        var previous = await database.CompletedProcedures.AsNoTracking()
            .SingleOrDefaultAsync(item => item.RequestId == request.RequestId, token);
        if (previous is not null)
        {
            if (previous.RecordedById != actor || previous.RequestFingerprint != fingerprint)
            {
                return RequestIdentity.Mismatch(context);
            }

            var priorCharge = await database.LedgerTransactions.AsNoTracking().Where(item => item.ProcedureId == previous.Id)
                .Select(item => (Guid?)item.Id).SingleOrDefaultAsync(token);
            return Results.Ok(Response(previous, priorCharge));
        }

        if (appointment.Status != AppointmentStatus.InTreatment ||
            !await database.Patients.AnyAsync(item => item.Id == appointment.PatientId && item.Active, token))
        {
            return ApiProblem.Result(context, 409, "Use an active visit currently in treatment.", "INVALID_APPOINTMENT_STATE");
        }

        var now = clock.GetUtcNow();
        ProcedureDetails details;
        if (request.ItemId is Guid itemId)
        {
            var item = await database.TreatmentItems.SingleOrDefaultAsync(row =>
                row.Id == itemId && row.Plan.PatientId == appointment.PatientId, token);
            if (item is null)
            {
                return Results.NotFound();
            }

            if (item.Version != request.ExpectedVersion)
            {
                return ApiProblem.Stale(context);
            }

            var link = await database.AppointmentTreatments.AsNoTracking()
                .SingleOrDefaultAsync(row => row.TreatmentItemId == item.Id && row.ReleasedAt == null, token);
            if (item.Status == TreatmentStatus.Accepted && link is null)
            {
                item.TryTransition(TreatmentStatus.Scheduled, actor, now);
                database.AppointmentTreatments.Add(new AppointmentTreatment
                {
                    Id = Guid.NewGuid(),
                    AppointmentId = appointment.Id,
                    TreatmentItemId = item.Id,
                    AssignedAt = now,
                    AssignedById = actor
                });
            }
            else if (item.Status != TreatmentStatus.Scheduled || link?.AppointmentId != appointment.Id)
            {
                return ApiProblem.Result(context, 409, "The selected treatment must be accepted or linked to this visit.",
                    "INVALID_TREATMENT_STATE");
            }

            item.TryTransition(TreatmentStatus.Completed, actor, now);
            details = new ProcedureDetails(item.CatalogId, item.ProcedureName, item.ProcedureCode, item.QuotedFee, item.ToothNumber, item.Surfaces);
        }
        else
        {
            var catalog = await database.Procedures.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == request.CatalogId && item.Active, token);
            if (catalog is null || (catalog.RequiresTooth && request.Tooth is null) ||
                (request.Tooth is int tooth && !ToothNotation.ValidNumber(tooth)) ||
                (catalog.RequiresSurface && request.Surfaces.Length == 0) ||
                !ToothNotation.ValidSurfaces(request.Tooth, request.Surfaces))
            {
                return ApiProblem.Invalid(context, "Select an active procedure and supply its required tooth and surfaces.");
            }

            var fee = await FeeLookup.ForPatientAsync(database, appointment.PatientId, token);
            details = new ProcedureDetails(catalog.Id, catalog.Name, CdtCodes.Resolve(catalog.Code, request.Tooth, request.Surfaces),
                fee(catalog), request.Tooth, request.Surfaces);
        }

        ToothFinding? finding = null;
        if (request.ChartChange is not null)
        {
            if (details.Tooth is not int tooth)
            {
                return ApiProblem.Invalid(context, "A chart change requires a tooth on the performed procedure.");
            }

            finding = await ProcedureChartChanges.StageAsync(database, appointment.PatientId, tooth, details.Surfaces,
                request.ChartChange, actor, now, token);
            if (finding is null)
            {
                return ApiProblem.Result(context, 409, "Confirm a valid chart change and select a current finding when resolving it.",
                    "CHART_CHANGE_UNAVAILABLE");
            }
        }

        var completed = new CompletedProcedure
        {
            Id = Guid.NewGuid(),
            PatientId = appointment.PatientId,
            AppointmentId = appointment.Id,
            ProviderId = appointment.ProviderId,
            RecordedById = actor,
            TreatmentItemId = request.ItemId,
            CatalogId = details.CatalogId,
            ProcedureName = details.Name,
            ProcedureCode = details.Code,
            Fee = details.Fee,
            ToothNumber = details.Tooth,
            Surfaces = details.Surfaces,
            ChartFindingId = finding?.Id,
            CompletedAt = now,
            RequestId = request.RequestId,
            RequestFingerprint = fingerprint
        };
        database.CompletedProcedures.Add(completed);
        // What insurance is expected to pay is fixed on the charge now, so the balance splits into insurance and patient.
        var insurance = completed.Fee == 0 ? 0 :
            (await Insurance.BenefitLedger.ForPatientAsync(database, completed.PatientId, now, token)).Next(completed.Fee, completed.ProcedureCode)
            .InsurancePays;
        var charge = StageCharge(completed, insurance);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        await Recall.RecallUpdates.ApplyAsync(database, completed.PatientId, completed.ProcedureCode,
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime), actor, now, token);
        try
        {
            await database.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName:
                "IX_completed_procedure_treatment_item_id" or "ux_ledger_procedure_charge"
        })
        {
            return ApiProblem.Result(context, 409, "The selected treatment already has a completed procedure.", "PROCEDURE_ALREADY_COMPLETED");
        }

        // Paperwork as a side effect: an insured procedure queues its claim straight away. A failure here never
        // undoes the completed work; the claims page and the nightly pass build anything missed.
        try
        {
            await context.RequestServices.GetRequiredService<Claims.ClaimService>().BuildAsync(completed.PatientId, token);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            context.RequestServices.GetRequiredService<ILogger<ProcedureCompletion>>().LogWarning(error, "Unable to queue the claim.");
        }

        return Results.Ok(Response(completed, charge));
    }

    private Guid? StageCharge(CompletedProcedure procedure, decimal insurance)
    {
        if (procedure.Fee == 0)
        {
            return null;
        }

        var charge = new LedgerTransaction
        {
            Id = Guid.NewGuid(),
            PatientId = procedure.PatientId,
            ProcedureId = procedure.Id,
            Amount = procedure.Fee,
            InsuranceEstimate = Math.Min(insurance, procedure.Fee),
            Type = LedgerKind.ProcedureCharge,
            Description = procedure.ProcedureCode.Length > 0
                ? $"{procedure.ProcedureCode} {procedure.ProcedureName}"
                : procedure.ProcedureName,
            TransactionAt = procedure.CompletedAt,
            RecordedAt = procedure.CompletedAt,
            RecordedById = procedure.RecordedById,
            RequestId = Guid.NewGuid(),
            RequestFingerprint = RequestIdentity.Fingerprint(procedure.Id)
        };
        database.LedgerTransactions.Add(charge);
        return charge.Id;
    }

    internal static CompletedProcedureResponse Response(CompletedProcedure item, Guid? chargeId) =>
        new(item.Id, item.ProcedureName, item.ToothNumber, item.Fee.ToString("0.00", CultureInfo.InvariantCulture),
            item.TreatmentItemId, item.CompletedAt, item.ChartFindingId, chargeId, item.ProcedureCode);

    internal static IResult Denied(HttpContext context) =>
        ApiProblem.Result(context, 403, "Only the assigned active clinical provider can complete a procedure on this visit.", "ACCESS_DENIED");

    private sealed record Submission(Guid RequestId, Guid AppointmentId, Guid? ItemId, Guid? ExpectedVersion,
        Guid? CatalogId, int? Tooth, ToothSurface[] Surfaces, ProcedureChartChange? ChartChange);
    private sealed record ProcedureDetails(Guid CatalogId, string Name, string Code, decimal Fee, int? Tooth, ToothSurface[] Surfaces);
}
