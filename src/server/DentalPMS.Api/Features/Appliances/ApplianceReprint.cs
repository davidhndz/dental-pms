using System.Globalization;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Optimization;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Appliances;

/// <summary>
/// One-click recovery for a failed or cancelled print: queue the next attempt with the same estimates and plan it
/// with the same optimizer. If no slot is available the attempt stays queued and the reason is returned.
/// </summary>
internal sealed class ApplianceReprint(
    PmsDbContext database, PlanningSnapshot snapshot, IScheduleOptimizer optimizer, ProductionJobs jobs, TimeProvider clock)
{
    public async Task<IResult> ReprintAsync(Guid failedJobId, ReprintRequest request, HttpContext context, CancellationToken token)
    {
        var actor = ApiProblem.ActorId(context);
        Guid attemptId;
        await using (var transaction = await database.BeginSchedulingWriteAsync(token))
        {
            var failed = await database.PrintJobs.SingleOrDefaultAsync(job => job.Id == failedJobId, token);
            if (failed is null) return Results.NotFound();
            if (failed.Version != request.Version) return ApiProblem.Stale(context);
            if (failed.Status is not (PrintJobStatus.Failed or PrintJobStatus.Cancelled) ||
                await database.PrintJobs.AnyAsync(job => job.FabricationRequirementId == failed.FabricationRequirementId &&
                    job.AttemptNumber > failed.AttemptNumber, token))
                return ProductionJobs.Conflict(context, "Only the latest failed or cancelled attempt can be reprinted.");

            var treatment = await (from requirement in database.FabricationRequirements
                                   join item in database.TreatmentItems on requirement.TreatmentItemId equals item.Id
                                   where requirement.Id == failed.FabricationRequirementId
                                   select item.Status).SingleAsync(token);
            if (treatment is not (TreatmentStatus.Accepted or TreatmentStatus.Scheduled))
                return ProductionJobs.Conflict(context, "The treatment is no longer accepted for production.");

            var attempt = new PrintJob
            {
                Id = Guid.NewGuid(),
                FabricationRequirementId = failed.FabricationRequirementId,
                AttemptNumber = failed.AttemptNumber + 1,
                SetupMinutes = failed.SetupMinutes,
                PrintMinutes = failed.PrintMinutes,
                UnloadMinutes = failed.UnloadMinutes,
                PostProcessMinutes = failed.PostProcessMinutes
            };
            attempt.Initialize(actor, clock.GetUtcNow());
            database.PrintJobs.Add(attempt);
            await database.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            attemptId = attempt.Id;
        }

        var (revision, planning) = await snapshot.CaptureAsync(token);
        var result = optimizer.Optimize(planning, token);
        var plan = result.Plans.FirstOrDefault(item => item.JobId == attemptId);
        if (plan is null)
        {
            var reason = result.Unresolved.FirstOrDefault(item => item.JobId == attemptId)?.Reason
                ?? "No feasible plan was found.";
            return Results.Ok(new { jobId = attemptId, scheduled = false, reason });
        }

        await using var write = await database.BeginSchedulingWriteAsync(token);
        if (revision != await SchedulingRevision.ReadAsync(database, token))
            return Results.Ok(new { jobId = attemptId, scheduled = false, reason = "Availability changed. Review Recommendations." });

        try
        {
            var scheduled = await jobs.ScheduleAsync(attemptId, new PlanJobRequest(plan.Version, Iso(plan.Start), plan.PrinterId,
                plan.StationId, plan.SetupStaffId, plan.UnloadStaffId, plan.PostProcessStaffId,
                new JobEstimates(plan.SetupMinutes, plan.PrintMinutes, plan.UnloadMinutes, plan.PostProcessMinutes),
                Iso(plan.UnloadStart), Iso(plan.PostProcessStart)), false, context, token);
            if (scheduled is not IStatusCodeHttpResult { StatusCode: 200 })
                return Results.Ok(new { jobId = attemptId, scheduled = false, reason = "Availability changed. Review Recommendations." });
        }
        catch (DbUpdateException error) when (ProductionJobs.IsReservationConflict(error))
        {
            return Results.Ok(new { jobId = attemptId, scheduled = false, reason = "Availability changed. Review Recommendations." });
        }

        await write.CommitAsync(token);
        return Results.Ok(new { jobId = attemptId, scheduled = true, reason = (string?)null, readyAt = plan.Ready });
    }

    private static string Iso(DateTimeOffset instant) => instant.ToString("O", CultureInfo.InvariantCulture);
}
