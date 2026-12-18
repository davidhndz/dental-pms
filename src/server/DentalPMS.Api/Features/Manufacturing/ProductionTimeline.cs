using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Manufacturing;

internal static class ProductionTimeline
{
    internal static async Task<IResult> GetAsync(string from, string to, PmsDbContext database,
        HttpContext context, TimeProvider clock, CancellationToken token)
    {
        if (!ScheduleTime.TryInstant(from, out var start) || !ScheduleTime.TryInstant(to, out var end) ||
            end <= start || end - start > TimeSpan.FromDays(7))
            return ApiProblem.Invalid(context, "Select a timeline interval of up to seven days.");

        var now = clock.GetUtcNow();
        var jobs = await database.PrintJobs.AsNoTracking().ToListAsync(token);
        var tasks = await database.ProductionTasks.AsNoTracking().ToListAsync(token);
        var tasksByJob = tasks.Where(item => item.Status != ProductionTaskStatus.Cancelled).ToLookup(item => item.PrintJobId);
        var printers = await database.Printers.Select(item => new TimelineResource(item.Id, item.ResourceId, item.Name, "Printer")).ToListAsync(token);
        var staff = await database.Staff.Where(item => item.Active || database.ProductionTasks.Any(task => task.StaffId == item.Id))
            .Select(item => new TimelineResource(item.Id, item.ResourceId, item.Name, "Staff")).ToListAsync(token);
        var stations = await database.PostProcessingStations
            .Select(item => new TimelineResource(item.Id, item.ResourceId, item.Name, "Station")).ToListAsync(token);
        var resources = printers.Concat(staff).Concat(stations).OrderBy(item => item.Name).ToArray();
        var printerResources = printers.ToDictionary(item => item.Id, item => item.ResourceId);
        var names = jobs.ToDictionary(item => item.Id, item => $"Attempt {item.AttemptNumber}");
        var staffResources = staff.Select(item => item.ResourceId).ToArray();
        var staffNames = staff.ToDictionary(item => item.Id, item => item.ResourceId);
        var stationResources = stations.ToDictionary(item => item.Id, item => item.ResourceId);
        var occupied = jobs.Where(item => item.PrinterId.HasValue && item.ActualSetupAt.HasValue && !item.ActualReleaseAt.HasValue)
            .ToDictionary(item => item.PrinterId!.Value);
        var activeReservations = await database.Reservations.AsNoTracking().Where(item => item.ReleasedAt == null &&
            item.StartAt < end && item.EndAt > start).ToListAsync(token);

        var blocks = new List<TimelineBlock>();
        void Add(Guid resource, Guid? job, string kind, DateTimeOffset begin, DateTimeOffset finish)
        {
            if (begin < end && finish > start && begin < finish)
                blocks.Add(new(resource, job, kind, job is Guid id ? names[id] : "Clinical appointment", begin, finish));
        }

        foreach (var reservation in activeReservations.Where(item =>
            item.AppointmentId.HasValue && staffResources.Contains(item.ResourceId)))
            Add(reservation.ResourceId, null, "Clinical", reservation.StartAt, reservation.EndAt);

        var estimates = new Dictionary<Guid, DateTimeOffset?>();
        foreach (var job in jobs)
        {
            var currentTasks = tasksByJob[job.Id].ToArray();
            var unload = currentTasks.SingleOrDefault(item => item.Type == ProductionTaskType.Unload);
            var postProcess = currentTasks.SingleOrDefault(item => item.Type == ProductionTaskType.PostProcess);
            var failed = job.Status is PrintJobStatus.Failed or PrintJobStatus.Cancelled;
            var estimatedRelease = EstimateRelease(job, unload, now);
            estimates[job.Id] = failed ? null : EstimateReady(job, postProcess, estimatedRelease, now);
            if (job.PrinterId is Guid printer && printerResources.TryGetValue(printer, out var resource))
            {
                if (!failed && job.PlannedStart is DateTimeOffset planned && unload is not null)
                {
                    Add(resource, job.Id, "Planned occupancy", planned, unload.PlannedEnd);
                    var printStart = planned.AddMinutes(job.SetupMinutes);
                    Add(resource, job.Id, "Planned print", printStart, printStart.AddMinutes(job.PrintMinutes));
                }

                if (job.ActualSetupAt is DateTimeOffset setup)
                {
                    Add(resource, job.Id, "Actual occupancy", setup, job.ActualReleaseAt ?? now);
                    if (job.ActualPrintAt is DateTimeOffset print)
                        Add(resource, job.Id, "Actual print", print, job.ActualPrintEndAt ?? job.ActualReleaseAt ?? now);
                }
            }

            foreach (var task in currentTasks)
            {
                var resourceId = staffNames[task.StaffId];
                var kind = task.Type == ProductionTaskType.PostProcess ? "Post-processing" : task.Type.ToString();
                Add(resourceId, job.Id, kind, task.PlannedStart, task.PlannedEnd);
                if (task.StationId is Guid station) Add(stationResources[station], job.Id, kind, task.PlannedStart, task.PlannedEnd);
                if (task.ActualStart is DateTimeOffset actualStart)
                {
                    Add(resourceId, job.Id, $"Actual {kind.ToLowerInvariant()}", actualStart, task.ActualEnd ?? now);
                    if (task.StationId is Guid actualStation)
                        Add(stationResources[actualStation], job.Id, "Actual post-processing", actualStart, task.ActualEnd ?? now);
                }
            }
        }

        var deliveries = await (from requirement in database.FabricationRequirements.AsNoTracking()
                                join treatment in database.TreatmentItems on requirement.TreatmentItemId equals treatment.Id
                                join visit in database.Appointments on requirement.DeliveryAppointmentId equals visit.Id into visits
                                from visit in visits.DefaultIfEmpty()
                                select new
                                {
                                    requirement.Id,
                                    requirement.RequiredBy,
                                    treatment.ProcedureName,
                                    treatment.Plan.PatientId,
                                    VisitId = (Guid?)visit.Id,
                                    VisitStart = (DateTimeOffset?)visit.ScheduledStart,
                                    VisitStatus = (AppointmentStatus?)visit.Status
                                }).ToListAsync(token);
        var latestJobs = jobs.GroupBy(item => item.FabricationRequirementId).ToDictionary(
            group => group.Key, group => group.MaxBy(item => item.AttemptNumber)!);
        var milestones = new List<DeliveryMilestone>();
        foreach (var delivery in deliveries)
        {
            var visitStart = delivery.VisitStatus is AppointmentStatus.Cancelled or AppointmentStatus.NoShow
                ? null : delivery.VisitStart;
            var deadline = delivery.RequiredBy is DateTimeOffset due && (visitStart is null || due <= visitStart)
                ? due : visitStart;
            latestJobs.TryGetValue(delivery.Id, out var job);
            var predicted = job is null ? null : estimates[job.Id];
            string? risk = null;
            if (deadline is DateTimeOffset limit)
            {
                if (job?.ActualReadyAt is DateTimeOffset actual)
                {
                    if (actual > limit) risk = "Readiness was confirmed after the deadline.";
                }
                else if (limit <= now) risk = "Readiness was not confirmed by the deadline.";
                else if (job is null) risk = "No print attempt has been queued.";
                else if (job.Status is PrintJobStatus.Failed or PrintJobStatus.Cancelled) risk = "The latest attempt ended without a ready item.";
                else if (predicted is null) risk = "No reliable ready time. Check the production plan and unload status.";
                else if (predicted > limit) risk = "Predicted readiness is after the deadline.";
                else if (job.Status == PrintJobStatus.Scheduled &&
                    IsBlocked(job, occupied, tasksByJob, now)) risk = "Another attempt still occupies the assigned printer.";
            }

            milestones.Add(new(delivery.Id, job?.Id, delivery.PatientId, delivery.VisitId, visitStart,
                delivery.ProcedureName, deadline, predicted, job?.ActualReadyAt, risk));
        }

        var alerts = jobs.Select(job =>
        {
            var unload = tasksByJob[job.Id].SingleOrDefault(item => item.Type == ProductionTaskType.Unload);
            string? reason = null;
            if (job.ActualSetupAt.HasValue && !job.ActualReleaseAt.HasValue)
            {
                if (job.Status is PrintJobStatus.Failed or PrintJobStatus.Cancelled)
                    reason = "Printer remains occupied until physical release is confirmed.";
                else if (unload is not null && now >= unload.PlannedEnd)
                    reason = "Unload is late. Printer remains occupied until physical release.";
            }
            else if (job.Status == PrintJobStatus.Scheduled && IsBlocked(job, occupied, tasksByJob, now))
                reason = "Blocked by an attempt still occupying the assigned printer.";
            else if (job.Status == PrintJobStatus.Scheduled && job.PlannedStart <= now)
                reason = "Setup has not started at the planned time.";
            return new { job.Id, job.FabricationRequirementId, job.AttemptNumber, job.Status, Reason = reason };
        }).Where(item => item.Reason is not null).ToArray();

        return Results.Ok(new { now, resources, blocks, milestones, alerts });
    }

    private static bool IsBlocked(PrintJob job, Dictionary<Guid, PrintJob> occupied,
        ILookup<Guid, ProductionTask> tasks, DateTimeOffset now)
    {
        if (job.PrinterId is not Guid printer || !occupied.TryGetValue(printer, out var occupant) || occupant.Id == job.Id)
            return false;

        var release = EstimateRelease(occupant, tasks[occupant.Id].SingleOrDefault(item => item.Type == ProductionTaskType.Unload), now);
        return release is null || release > job.PlannedStart;
    }

    internal static DateTimeOffset? EstimateRelease(PrintJob job, ProductionTask? unload, DateTimeOffset now)
    {
        if (job.ActualReleaseAt.HasValue) return job.ActualReleaseAt;
        if (job.Status is PrintJobStatus.Failed or PrintJobStatus.Cancelled || unload is null) return null;
        if (job.Status == PrintJobStatus.AwaitingUnload && unload.ActualStart is null && now >= unload.PlannedEnd) return null;
        if (unload.ActualStart is DateTimeOffset started) return Max(now, started.AddMinutes(job.UnloadMinutes));
        var setupEnd = job.ActualSetupAt is DateTimeOffset setup
            ? Max(now, setup.AddMinutes(job.SetupMinutes))
            : Max(now, job.PlannedStart ?? now).AddMinutes(job.SetupMinutes);
        var printEnd = job.ActualPrintEndAt ?? job.ActualPrintAt?.AddMinutes(job.PrintMinutes) ??
            setupEnd.AddMinutes(job.PrintMinutes);
        return Max(Max(now, printEnd), unload.PlannedStart).AddMinutes(job.UnloadMinutes);
    }

    internal static DateTimeOffset? EstimateReady(PrintJob job, ProductionTask? task, DateTimeOffset? release, DateTimeOffset now)
    {
        if (job.ActualReadyAt.HasValue) return job.PredictedReadyAt;
        if (task?.ActualStart is DateTimeOffset started) return Max(now, started.AddMinutes(job.PostProcessMinutes));
        if (task is null || release is null) return null;

        return Max(Max(now, release.Value), task.PlannedStart).AddMinutes(job.PostProcessMinutes);
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    private sealed record TimelineResource(Guid Id, Guid ResourceId, string Name, string Kind);
    private sealed record TimelineBlock(Guid ResourceId, Guid? JobId, string Kind, string Label, DateTimeOffset Start, DateTimeOffset End);
    private sealed record DeliveryMilestone(Guid RequirementId, Guid? JobId, Guid PatientId, Guid? VisitId,
        DateTimeOffset? VisitStart, string ProcedureName, DateTimeOffset? Deadline, DateTimeOffset? PredictedReady,
        DateTimeOffset? ActualReady, string? Risk);
}
