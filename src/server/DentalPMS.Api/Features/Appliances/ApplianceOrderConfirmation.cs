using System.Globalization;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DentalPMS.Api.Features.Appliances;

/// <summary>
/// Turns a reviewed order plan into real records in one transaction: patient acceptance, the fabrication order, the
/// reserved production schedule and the delivery visit. Any failure rolls back every part and asks the caller to re-plan.
/// </summary>
internal sealed class ApplianceOrderConfirmation(
    PmsDbContext database, ApplianceOrderPlanner planner, ProductionJobs jobs, BookingService bookings,
    ResourceRegistry resources, IMemoryCache memory, TimeProvider clock, ScheduleSignal signal)
{
    public async Task<IResult> ConfirmAsync(Guid planId, ConfirmOrderRequest request, HttpContext context, CancellationToken token)
    {
        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        await using var transaction = await database.BeginSchedulingWriteAsync(token);
        var stored = planner.Get(actor, planId);
        if (stored is null) return Stale(context);

        var plan = stored.Plan;
        if (stored.Job is null || plan.Production is null || plan.Delivery.Count == 0)
            return ApiProblem.Invalid(context, "This plan has no feasible schedule to confirm.");

        // No blanket check against the scheduling revision: the demo's printers change print jobs every few seconds,
        // which would make every order stale. The chosen print slot and fitting time are re-checked below under the
        // scheduling lock, and a real clash still returns STALE_PROPOSAL with nothing saved.
        if (plan.Risk is not null && !request.AcceptRisk)
            return ApiProblem.Invalid(context, "Confirm the warning on this plan to continue.");

        var index = request.DeliveryIndex ?? 0;
        if (index < 0 || index >= plan.Delivery.Count) return ApiProblem.Invalid(context, "Choose one of the suggested fitting times.");

        var patient = await PatientEndpoints.LockPatientAsync(plan.PatientId, database, resources, token);
        var item = await database.TreatmentItems.Include(row => row.Plan).SingleOrDefaultAsync(row => row.Id == plan.TreatmentItemId, token);
        var profile = await database.ApplianceProfiles.SingleOrDefaultAsync(row => row.Id == plan.ProfileId, token);
        if (patient is not { Active: true } || item is null || profile is null ||
            item.Status is not (TreatmentStatus.Proposed or TreatmentStatus.Accepted))
            return Stale(context);

        if (await database.FabricationRequirements.AnyAsync(row => row.TreatmentItemId == item.Id, token))
            return ProductionJobs.Conflict(context, "This treatment already has a fabrication order.");

        try
        {
            if (item.Status == TreatmentStatus.Proposed)
            {
                item.TryTransition(TreatmentStatus.Accepted, actor, now);
                database.TreatmentDecisions.Add(new TreatmentDecision
                {
                    Id = Guid.NewGuid(),
                    TreatmentItemId = item.Id,
                    Decision = TreatmentStatus.Accepted,
                    RecordedById = actor,
                    RecordedAt = now,
                    QuotedFee = item.QuotedFee
                });
            }

            var requirement = new FabricationRequirement
            {
                Id = Guid.NewGuid(),
                TreatmentItemId = item.Id,
                CompatibilityTag = profile.CompatibilityTag,
                RequiredBy = plan.NeededBy,
                InputReadyAt = now,
                InputReadyById = actor,
                ScanId = plan.ScanId,
                Design = profile.NeedsDesign ? DesignStatus.Designing : DesignStatus.None,
                DesignStartedAt = profile.NeedsDesign ? now : null
            };
            requirement.Initialize(actor, now);
            var job = new PrintJob
            {
                Id = Guid.NewGuid(),
                FabricationRequirementId = requirement.Id,
                AttemptNumber = 1,
                SetupMinutes = profile.SetupMinutes,
                PrintMinutes = profile.PrintMinutes,
                UnloadMinutes = profile.UnloadMinutes,
                PostProcessMinutes = profile.PostProcessMinutes
            };
            job.Initialize(actor, now);
            database.FabricationRequirements.Add(requirement);
            database.PrintJobs.Add(job);
            await database.SaveChangesAsync(token);

            var chosen = stored.Job;
            var scheduled = await jobs.ScheduleAsync(job.Id, new PlanJobRequest(job.Version, Iso(chosen.Start), chosen.PrinterId,
                chosen.StationId, chosen.SetupStaffId, chosen.UnloadStaffId, chosen.PostProcessStaffId,
                new JobEstimates(profile.SetupMinutes, profile.PrintMinutes, profile.UnloadMinutes, profile.PostProcessMinutes),
                Iso(chosen.UnloadStart), Iso(chosen.PostProcessStart)), false, context, token);
            if (scheduled is not IStatusCodeHttpResult { StatusCode: 200 }) return Stale(context);

            var slot = plan.Delivery[index];
            var booked = await bookings.SaveAsync(null, new AppointmentRequest(patient.Id, slot.ProviderId, slot.OperatoryId,
                profile.DeliveryAppointmentTypeId, Iso(slot.Start), null, null, [item.Id]), context, token);
            if (booked is not IStatusCodeHttpResult { StatusCode: 201 } || booked is not IValueHttpResult { Value: AppointmentResponse visit })
                return Stale(context);

            requirement.DeliveryAppointmentId = visit.Id;
            requirement.MarkChanged(actor, now);
            await database.SaveChangesAsync(token);
            memory.Remove(ApplianceOrderPlanner.Key(actor, planId));
            await transaction.CommitAsync(token);
            // A new order may be due sooner than work already planned; the planner reorders by delivery deadline.
            signal.Raise();
            return Results.Ok(new
            {
                requirementId = requirement.Id,
                jobId = job.Id,
                appointmentId = visit.Id,
                readyAt = plan.Production.Ready,
                fittingStart = slot.Start
            });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Stale(context);
        }
        catch (DbUpdateException error) when (ProductionJobs.IsReservationConflict(error))
        {
            return Stale(context);
        }
    }

    private static string Iso(DateTimeOffset instant) => instant.ToString("O", CultureInfo.InvariantCulture);

    private static IResult Stale(HttpContext context) => ApiProblem.Result(context, 409,
        "Availability changed while you were reviewing. Review the updated plan.", "STALE_PROPOSAL");
}
