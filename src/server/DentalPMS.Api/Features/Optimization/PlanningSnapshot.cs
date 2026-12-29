using System.Collections.Immutable;
using System.Data;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Materials;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Optimization;

internal sealed class PlanningSnapshot(PmsDbContext database, TimeProvider clock)
{
    /// <summary>
    /// Plan again from now: waiting jobs and jobs planned but not yet started are all up for placement, and their old
    /// bookings are treated as free. Pinned jobs, and jobs about to start, keep their place.
    /// </summary>
    public sealed record Replan(IReadOnlySet<Guid> Pinned, TimeSpan Freeze);

    public async Task<(long Revision, OptimizationRequest Request)> CaptureAsync(
        CancellationToken token, int horizonDays = 7, Replan? replan = null)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var revision = await SchedulingRevision.ReadAsync(database, token);
        var from = clock.GetUtcNow();
        var to = from.AddDays(horizonDays);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        var activeResourceIds = (await database.Resources.Where(item => item.Active)
            .Select(item => item.Id).ToListAsync(token)).ToHashSet();
        var hours = (await database.ResourceAvailability.AsNoTracking().ToListAsync(token)).ToLookup(item => item.ResourceId);
        var qualifications = (await database.StaffQualifications.AsNoTracking().ToListAsync(token)).ToLookup(item => item.StaffId);
        var printers = (await database.Printers.AsNoTracking().Where(item => item.Active).ToListAsync(token))
            .Where(item => activeResourceIds.Contains(item.ResourceId))
            .Select(item => Resource(item.Id, item.ResourceId, item.Name, item.CompatibilityTags,
                item.LoadedResinTag is null ? null : new PrinterResin(item.LoadedResinTag, item.TankMl, item.TankCapacityMl, item.TankExpiresOn)))
            .ToImmutableArray();
        var staff = (await database.Staff.AsNoTracking().Where(item => item.Active).ToListAsync(token))
            .Where(item => activeResourceIds.Contains(item.ResourceId))
            .Select(item => Resource(item.Id, item.ResourceId, item.Name, [])).ToImmutableArray();
        var stations = (await database.PostProcessingStations.AsNoTracking().Where(item => item.Active).ToListAsync(token))
            .Where(item => activeResourceIds.Contains(item.ResourceId))
            .Select(item => Resource(item.Id, item.ResourceId, item.Name, [])).ToImmutableArray();

        var replanning = replan is not null;
        var pinned = replan?.Pinned.ToList() ?? [];
        var since = from;
        var frozenUntil = from + (replan?.Freeze ?? TimeSpan.Zero);
        var jobs = await (from job in database.PrintJobs.AsNoTracking()
                          join requirement in database.FabricationRequirements on job.FabricationRequirementId equals requirement.Id
                          join treatment in database.TreatmentItems on requirement.TreatmentItemId equals treatment.Id
                          join visit in database.Appointments on requirement.DeliveryAppointmentId equals visit.Id into visits
                          from visit in visits.DefaultIfEmpty()
                          where (job.Status == PrintJobStatus.Queued || (replanning && job.Status == PrintJobStatus.Scheduled && job.ActualSetupAt == null &&
                                  !pinned.Contains(job.Id) && !(job.PlannedStart >= since && job.PlannedStart <= frozenUntil))) &&
                              (treatment.Status == TreatmentStatus.Accepted || treatment.Status == TreatmentStatus.Scheduled)
                          select new
                          {
                              Job = job,
                              requirement.RequiredBy,
                              requirement.CompatibilityTag,
                              requirement.InputReadyAt,
                              treatment.ProcedureName,
                              VisitStart = (DateTimeOffset?)visit.ScheduledStart,
                              VisitStatus = (AppointmentStatus?)visit.Status
                          }).ToListAsync(token);

        var replanned = jobs.Select(row => row.Job.Id).ToList();
        var replannedTasks = replanning
            ? await database.ProductionTasks.Where(task => replanned.Contains(task.PrintJobId)).Select(task => task.Id).ToListAsync(token)
            : [];
        var fixedPrinterBookings = (await database.Reservations.Where(item => item.PrintJobId != null &&
            item.ReleasedAt == null && item.StartAt < to && item.EndAt > from &&
            !replanned.Contains(item.PrintJobId.Value))
            .Select(item => new PlanningInterval(item.ResourceId, item.StartAt, item.EndAt)).ToListAsync(token)).ToImmutableArray();
        var busy = await database.Reservations.Where(item => item.ReleasedAt == null && item.StartAt < to && item.EndAt > from &&
            !(item.PrintJobId != null && replanned.Contains(item.PrintJobId.Value)) &&
            !(item.ProductionTaskId != null && replannedTasks.Contains(item.ProductionTaskId.Value)))
            .Select(item => new PlanningInterval(item.ResourceId, item.StartAt, item.EndAt)).ToListAsync(token);
        busy.AddRange(await database.ResourceUnavailability.Where(item => item.StartAt < to && item.EndAt > from)
            .Select(item => new PlanningInterval(item.ResourceId, item.StartAt, item.EndAt)).ToListAsync(token));
        // A printer still holding a part is unavailable until the part is released. A job on its way to a known
        // release frees the printer then; one with no reliable release (failed, or unload overdue) blocks the horizon.
        var now = from;
        var holding = await (from job in database.PrintJobs.AsNoTracking()
                             join printer in database.Printers on job.PrinterId equals printer.Id
                             where job.ActualSetupAt != null && job.ActualReleaseAt == null
                             select new { Job = job, printer.ResourceId }).ToListAsync(token);
        var holdingIds = holding.Select(item => item.Job.Id).ToList();
        var unloads = (await database.ProductionTasks.AsNoTracking().Where(task => holdingIds.Contains(task.PrintJobId) &&
            task.Type == ProductionTaskType.Unload && task.Status != ProductionTaskStatus.Cancelled).ToListAsync(token))
            .ToLookup(task => task.PrintJobId);
        foreach (var item in holding)
        {
            var release = ProductionTimeline.EstimateRelease(item.Job, unloads[item.Job.Id].SingleOrDefault(), now);
            busy.Add(new PlanningInterval(item.ResourceId, from, release is DateTimeOffset known && known < to ? known : to));
        }

        var today = DateOnly.FromDateTime(from.UtcDateTime);
        var shelf = (await database.ResinLots.AsNoTracking().Where(item => item.ExpiresOn >= today && item.RemainingMl > 0)
            .ToListAsync(token)).GroupBy(item => item.ResinTag).ToImmutableDictionary(group => group.Key, group => group.Sum(item => item.RemainingMl));
        var resinNames = await database.ResinTypes.AsNoTracking().ToDictionaryAsync(item => item.Tag, item => item.Name, token);
        var resinPerAppliance = await (from requirement in database.FabricationRequirements.AsNoTracking()
                                       join treatment in database.TreatmentItems on requirement.TreatmentItemId equals treatment.Id
                                       join profile in database.ApplianceProfiles on treatment.CatalogId equals profile.Id
                                       select new { requirement.Id, profile.ResinMl }).ToDictionaryAsync(item => item.Id, item => item.ResinMl, token);

        var queue = jobs.Select(row =>
        {
            var visit = row.VisitStatus is AppointmentStatus.Cancelled or AppointmentStatus.NoShow ? null : row.VisitStart;
            var deadline = row.RequiredBy is DateTimeOffset due && (visit is null || due <= visit) ? due : visit;
            var job = row.Job;
            return new PlanningJob(job.Id, job.Version, $"{row.ProcedureName} · Attempt {job.AttemptNumber}",
                row.CompatibilityTag, deadline, row.InputReadyAt.HasValue,
                // Without the time an earlier plan added for a resin swap; this plan decides again whether it needs one.
                job.SetupMinutes - job.ResinSwapMinutes, job.PrintMinutes, job.UnloadMinutes, job.PostProcessMinutes,
                resinPerAppliance.GetValueOrDefault(job.FabricationRequirementId), resinNames.GetValueOrDefault(row.CompatibilityTag));
        }).ToImmutableArray();

        await transaction.CommitAsync(token);
        return (revision, new(from, to, zone, queue, printers, staff, stations, busy.ToImmutableArray(), fixedPrinterBookings, shelf));

        PlanningResource Resource(Guid id, Guid resourceId, string name, string[] tags, PrinterResin? resin = null)
        {
            ImmutableHashSet<string> Tags(ProductionTaskType type) => qualifications[id].Where(item => item.TaskType == type)
                .Select(item => item.CompatibilityTag).ToImmutableHashSet();

            return new(id, resourceId, name, hours[resourceId]
                .Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToImmutableArray(),
                tags.ToImmutableHashSet(), Tags(ProductionTaskType.Setup), Tags(ProductionTaskType.Unload), Tags(ProductionTaskType.PostProcess), resin);
        }
    }
}
