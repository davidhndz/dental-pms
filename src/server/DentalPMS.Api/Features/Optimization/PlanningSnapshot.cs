using System.Collections.Immutable;
using System.Data;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Optimization;

internal sealed class PlanningSnapshot(PmsDbContext database, TimeProvider clock)
{
    public async Task<(long Revision, OptimizationRequest Request)> CaptureAsync(CancellationToken token, int horizonDays = 7)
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
            .Select(item => Resource(item.Id, item.ResourceId, item.Name, item.CompatibilityTags)).ToImmutableArray();
        var staff = (await database.Staff.AsNoTracking().Where(item => item.Active).ToListAsync(token))
            .Where(item => activeResourceIds.Contains(item.ResourceId))
            .Select(item => Resource(item.Id, item.ResourceId, item.Name, [])).ToImmutableArray();
        var stations = (await database.PostProcessingStations.AsNoTracking().Where(item => item.Active).ToListAsync(token))
            .Where(item => activeResourceIds.Contains(item.ResourceId))
            .Select(item => Resource(item.Id, item.ResourceId, item.Name, [])).ToImmutableArray();

        var fixedPrinterBookings = (await database.Reservations.Where(item => item.PrintJobId != null &&
            item.ReleasedAt == null && item.StartAt < to && item.EndAt > from)
            .Select(item => new PlanningInterval(item.ResourceId, item.StartAt, item.EndAt)).ToListAsync(token)).ToImmutableArray();
        var busy = await database.Reservations.Where(item => item.ReleasedAt == null && item.StartAt < to && item.EndAt > from)
            .Select(item => new PlanningInterval(item.ResourceId, item.StartAt, item.EndAt)).ToListAsync(token);
        busy.AddRange(await database.ResourceUnavailability.Where(item => item.StartAt < to && item.EndAt > from)
            .Select(item => new PlanningInterval(item.ResourceId, item.StartAt, item.EndAt)).ToListAsync(token));
        var occupied = await (from job in database.PrintJobs
                              join printer in database.Printers on job.PrinterId equals printer.Id
                              where job.ActualSetupAt != null && job.ActualReleaseAt == null
                              select printer.ResourceId).ToListAsync(token);
        busy.AddRange(occupied.Distinct().Select(id => new PlanningInterval(id, from, to)));

        var jobs = await (from job in database.PrintJobs.AsNoTracking()
                          join requirement in database.FabricationRequirements on job.FabricationRequirementId equals requirement.Id
                          join treatment in database.TreatmentItems on requirement.TreatmentItemId equals treatment.Id
                          join visit in database.Appointments on requirement.DeliveryAppointmentId equals visit.Id into visits
                          from visit in visits.DefaultIfEmpty()
                          where job.Status == PrintJobStatus.Queued &&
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

        var queue = jobs.Select(row =>
        {
            var visit = row.VisitStatus is AppointmentStatus.Cancelled or AppointmentStatus.NoShow ? null : row.VisitStart;
            var deadline = row.RequiredBy is DateTimeOffset due && (visit is null || due <= visit) ? due : visit;
            var job = row.Job;
            return new PlanningJob(job.Id, job.Version, $"{row.ProcedureName} · Attempt {job.AttemptNumber}",
                row.CompatibilityTag, deadline, row.InputReadyAt.HasValue,
                job.SetupMinutes, job.PrintMinutes, job.UnloadMinutes, job.PostProcessMinutes);
        }).ToImmutableArray();

        await transaction.CommitAsync(token);
        return (revision, new(from, to, zone, queue, printers, staff, stations, busy.ToImmutableArray(), fixedPrinterBookings));

        PlanningResource Resource(Guid id, Guid resourceId, string name, string[] tags)
        {
            ImmutableHashSet<string> Tags(ProductionTaskType type) => qualifications[id].Where(item => item.TaskType == type)
                .Select(item => item.CompatibilityTag).ToImmutableHashSet();

            return new(id, resourceId, name, hours[resourceId]
                .Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToImmutableArray(),
                tags.ToImmutableHashSet(), Tags(ProductionTaskType.Setup), Tags(ProductionTaskType.Unload), Tags(ProductionTaskType.PostProcess));
        }
    }
}
