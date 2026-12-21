using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Manufacturing;

/// <summary>
/// One read model for the Production page: every appliance the practice owes, where it is, how far along it is,
/// and the printer calendar. It only reads; every change still goes through the existing production endpoints.
/// </summary>
internal static class ProductionBoard
{
    private static readonly TimeSpan FittedWindow = TimeSpan.FromDays(7);

    internal static async Task<IResult> GetAsync(string from, string to, PmsDbContext database,
        HttpContext context, TimeProvider clock, CancellationToken token)
    {
        if (!ScheduleTime.TryInstant(from, out var start) || !ScheduleTime.TryInstant(to, out var end) ||
            end <= start || end - start > TimeSpan.FromDays(8))
            return ApiProblem.Invalid(context, "Select a calendar interval of up to eight days.");

        var now = clock.GetUtcNow();
        var profileIds = await database.ApplianceProfiles.Select(item => item.Id).ToListAsync(token);
        var ordered = await database.FabricationRequirements.Select(item => item.TreatmentItemId).ToListAsync(token);
        var items = await (from item in database.TreatmentItems.AsNoTracking()
                           join plan in database.TreatmentPlans on item.PlanId equals plan.Id
                           join patient in database.Patients on plan.PatientId equals patient.Id
                           where (profileIds.Contains(item.CatalogId) || ordered.Contains(item.Id)) && item.Status != TreatmentStatus.Declined &&
                               item.Status != TreatmentStatus.Cancelled
                           select new
                           {
                               item.Id,
                               item.ProcedureName,
                               item.ToothNumber,
                               item.Status,
                               PatientId = patient.Id,
                               PatientName = patient.FirstName + " " + patient.LastName
                           }).ToListAsync(token);
        var allRequirements = await database.FabricationRequirements.AsNoTracking().ToListAsync(token);
        // The API allows more than one requirement per treatment; the board follows the newest.
        var requirements = allRequirements.GroupBy(item => item.TreatmentItemId)
            .ToDictionary(group => group.Key, group => group.MaxBy(item => item.CreatedAt)!);
        var jobs = await database.PrintJobs.AsNoTracking().ToListAsync(token);
        var latest = jobs.GroupBy(job => job.FabricationRequirementId)
            .ToDictionary(group => group.Key, group => group.MaxBy(job => job.AttemptNumber)!);
        var tasks = (await database.ProductionTasks.AsNoTracking().ToListAsync(token))
            .Where(task => task.Status != ProductionTaskStatus.Cancelled).ToLookup(task => task.PrintJobId);
        var printers = await database.Printers.AsNoTracking().OrderBy(item => item.Name).ToListAsync(token);
        var resinNames = await database.ResinTypes.AsNoTracking().ToDictionaryAsync(item => item.Tag, item => item.Name, token);
        var staff = await database.Staff.AsNoTracking().ToDictionaryAsync(item => item.Id, item => item.Name, token);
        var stations = await database.PostProcessingStations.AsNoTracking().ToDictionaryAsync(item => item.Id, item => item.Name, token);
        var scans = await database.PatientScans.AsNoTracking().Select(item => new { item.Id, item.FileName })
            .ToDictionaryAsync(item => item.Id, item => item.FileName, token);
        var visits = await database.Appointments.AsNoTracking()
            .Select(item => new { item.Id, item.ScheduledStart, item.Status }).ToDictionaryAsync(item => item.Id, token);
        var printerNames = printers.ToDictionary(item => item.Id, item => item.Name);
        var me = ApiProblem.ActorId(context);
        var facts = await ReadinessFacts.LoadAsync(database, now, token);
        var recent = now.AddDays(-1);
        var moves = (await database.ScheduleChanges.AsNoTracking().Where(item => item.At >= recent && item.FromStart != null)
            .OrderByDescending(item => item.At).ToListAsync(token)).GroupBy(item => item.PrintJobId)
            .ToDictionary(group => group.Key, group => group.First());
        var qualified = (await database.StaffQualifications.AsNoTracking().Where(item => item.StaffId == me).ToListAsync(token))
            .Select(item => (item.TaskType, item.CompatibilityTag)).ToHashSet();
        var occupied = jobs.Where(job => job.PrinterId.HasValue && job.ActualSetupAt.HasValue && !job.ActualReleaseAt.HasValue)
            .ToDictionary(job => job.PrinterId!.Value);
        var requirementItems = allRequirements.ToDictionary(item => item.Id, item => item.TreatmentItemId);

        var cases = new List<object>();
        var labels = new Dictionary<Guid, string>();
        foreach (var item in items)
        {
            requirements.TryGetValue(item.Id, out var requirement);
            if (requirement is null && item.Status is not (TreatmentStatus.Proposed or TreatmentStatus.Accepted)) continue;

            var job = requirement is not null && latest.TryGetValue(requirement.Id, out var found) ? found : null;
            var jobTasks = job is null ? [] : tasks[job.Id].OrderBy(task => task.PlannedStart).ToArray();
            var unload = jobTasks.SingleOrDefault(task => task.Type == ProductionTaskType.Unload);
            var finishing = jobTasks.SingleOrDefault(task => task.Type == ProductionTaskType.PostProcess);
            var visit = requirement?.DeliveryAppointmentId is Guid visitId && visits.TryGetValue(visitId, out var v) ? v : null;
            var visitLive = visit is not null && visit.Status is not (AppointmentStatus.Cancelled or AppointmentStatus.NoShow);
            var fitted = visit is not null && visit.Status is AppointmentStatus.Completed or AppointmentStatus.CheckedOut;
            var stage = StageOf(requirement, job, fitted);
            if (stage == "Fitted" && now - visit!.ScheduledStart > FittedWindow) continue;

            var release = job is null ? null : ProductionTimeline.EstimateRelease(job, unload, now);
            var ready = job is null ? null : job.ActualReadyAt ?? ProductionTimeline.EstimateReady(job, finishing, release, now);
            var fittingStart = visitLive || fitted ? visit?.ScheduledStart : null;
            var deadline = requirement?.RequiredBy is DateTimeOffset due && (fittingStart is null || due <= fittingStart)
                ? due : fittingStart;
            var risk = Risk(stage, job, ready, deadline, now);
            var attention = requirement?.Design == DesignStatus.Review
                ? "The simulated design is ready. Review and approve it before setup."
                : Attention(stage, job, unload, requirement, occupied, tasks, now) ?? risk;
            var assigned = job?.PrinterId is Guid printerId ? printers.FirstOrDefault(row => row.Id == printerId) : null;
            var next = NextAction(job, jobTasks, staff, requirement, item.Status, assigned, me, qualified, occupied, facts, now);
            var total = job is null ? 0 : job.SetupMinutes + job.PrintMinutes + job.UnloadMinutes + job.PostProcessMinutes;

            labels[item.Id] = $"{item.ProcedureName}, {item.PatientName}";
            cases.Add(new
            {
                id = item.Id,
                requirementId = requirement?.Id,
                requirementVersion = requirement?.Version,
                inputReady = requirement?.InputReadyAt is not null,
                design = requirement is null ? "None" : requirement.Design.ToString(),
                patientId = item.PatientId,
                patientName = item.PatientName,
                appliance = item.ProcedureName,
                toothNumber = item.ToothNumber,
                treatmentStatus = item.Status.ToString(),
                stage,
                progress = Progress(stage, job, finishing, total, now),
                telemetryPercent = stage == "Printing" ? PrintPercent(job, now) : null,
                resinUsedMl = job is null || job.ResinUsedMl <= 0 ? (decimal?)null : Math.Round(job.ResinUsedMl, 1),
                printer = job?.PrinterId is Guid printer && printerNames.TryGetValue(printer, out var name) ? name : null,
                plannedStart = job?.ActualSetupAt ?? job?.PlannedStart,
                readyAt = ready,
                neededBy = requirement?.RequiredBy,
                fittingStart,
                fittingId = visitLive ? requirement?.DeliveryAppointmentId : null,
                scanName = requirement?.ScanId is Guid scan && scans.TryGetValue(scan, out var file) ? file : null,
                risk,
                attention,
                jobId = job?.Id,
                jobVersion = job?.Version,
                lastMove = job is not null && moves.TryGetValue(job.Id, out var move)
                    ? new { move.Reason, move.FromStart, move.ToStart, move.At } : null,
                attempt = job?.AttemptNumber,
                problem = job?.OutcomeReason,
                tag = requirement?.CompatibilityTag,
                next,
                steps = jobTasks.Where(task => task.Type != ProductionTaskType.Unload).Select(task => new
                {
                    type = task.Type.ToString(),
                    staffName = staff.GetValueOrDefault(task.StaffId, "Inactive staff"),
                    station = task.StationId is Guid station ? stations.GetValueOrDefault(station) : null,
                    start = task.ActualStart ?? task.PlannedStart,
                    end = task.ActualEnd ?? task.PlannedEnd,
                    status = task.Status.ToString()
                })
            });
        }

        var lanes = printers.Where(printer => printer.RemovedAt is null).Select(printer => new
        {
            id = printer.Id,
            name = printer.Name,
            active = printer.Active,
            state = printer.TelemetryState,
            holding = jobs.Where(job => job.PrinterId == printer.Id && job.Status == PrintJobStatus.Failed && job.ActualSetupAt != null &&
                    job.ActualReleaseAt == null)
                .Select(job => new
                {
                    jobId = job.Id,
                    version = job.Version,
                    label = requirementItems.TryGetValue(job.FabricationRequirementId, out var itemId) && labels.TryGetValue(itemId, out var text) ? text : "A failed print",
                    canClear = requirements.Values.Any(r => r.Id == job.FabricationRequirementId && qualified.Contains((ProductionTaskType.Unload, r.CompatibilityTag)))
                }).FirstOrDefault(),
            resinName = printer.LoadedResinTag is null ? null : resinNames.GetValueOrDefault(printer.LoadedResinTag, printer.LoadedResinTag),
            tankMl = printer.TankMl,
            tankCapacityMl = printer.TankCapacityMl,
            vatPrints = printer.VatPrintCount,
            vatLifePrints = printer.VatLifePrints,
            lastSeenAt = printer.LastSeenAt,
            blocks = jobs.Where(job => job.PrinterId == printer.Id &&
                    job.Status is not (PrintJobStatus.Queued or PrintJobStatus.Failed or PrintJobStatus.Cancelled))
                .SelectMany(job => Blocks(job, tasks[job.Id].ToArray(), requirementItems, labels, now))
                .Where(block => block.Start < end && block.End > start)
                .OrderBy(block => block.Start).ToArray()
        }).ToArray();

        var active = printers.Where(printer => printer.RemovedAt is null && printer.Active).ToArray();
        var utilisation = new { busy = active.Count(printer => occupied.ContainsKey(printer.Id)), total = active.Length };
        // Outside-lab work answers the same question as printing: will it be here for the fitting?
        var labCases = await Labs.LabCaseEndpoints.ProjectAsync(database, database.LabCases.AsNoTracking().Where(item =>
            item.Status == Labs.LabCaseStatus.ToSend || item.Status == Labs.LabCaseStatus.Sent ||
            item.Status == Labs.LabCaseStatus.Received), now, token);
        return Results.Ok(new { now, cases, labCases, printers = lanes, utilisation });
    }

    internal static string StageOf(FabricationRequirement? requirement, PrintJob? job, bool fitted)
    {
        if (requirement is null) return "NeedsOrder";
        if (job is null) return "Waiting";
        return job.Status switch
        {
            PrintJobStatus.Queued => "Waiting",
            PrintJobStatus.Scheduled => "Scheduled",
            PrintJobStatus.Setup or PrintJobStatus.Printing or PrintJobStatus.AwaitingUnload => "Printing",
            PrintJobStatus.PostProcessing => "Finishing",
            PrintJobStatus.Ready => fitted ? "Fitted" : "Ready",
            _ => "Failed"
        };
    }

    internal static int Progress(string stage, PrintJob? job, ProductionTask? finishing, int total, DateTimeOffset now)
    {
        if (job is null || total <= 0) return 0;
        if (stage is "Ready" or "Fitted") return 100;
        if (stage is "Waiting" or "Scheduled" or "NeedsOrder" or "Failed") return 0;

        // Whole phases already behind the job set a floor, so progress never drops when the stage advances.
        var floor = stage switch
        {
            "Printing" => 0,
            _ => job.SetupMinutes + job.PrintMinutes + job.UnloadMinutes
        };
        var ceiling = stage switch
        {
            "Printing" => job.SetupMinutes + job.PrintMinutes + job.UnloadMinutes,
            _ => total
        };
        var begin = job.ActualSetupAt ?? job.PlannedStart ?? now;
        var elapsed = Math.Max(0, (now - begin).TotalMinutes);
        if (stage == "Printing" && job.TelemetryProgress is double reported)
            elapsed = job.SetupMinutes + reported * job.PrintMinutes;
        if (stage == "Printing" && job.ActualPrintAt is DateTimeOffset printing)
            elapsed = job.SetupMinutes + Math.Max(0, (now - printing).TotalMinutes);
        if (stage == "Finishing" && finishing?.ActualStart is DateTimeOffset washing)
            elapsed = floor + Math.Max(0, (now - washing).TotalMinutes);
        var value = Math.Clamp(elapsed, floor, Math.Max(floor, ceiling - 1));
        return (int)Math.Min(99, Math.Round(value * 100 / total));
    }

    private static string? Risk(string stage, PrintJob? job, DateTimeOffset? ready, DateTimeOffset? deadline, DateTimeOffset now)
    {
        if (deadline is not DateTimeOffset limit || stage is "Fitted" or "NeedsOrder") return null;
        if (stage == "Ready") return job?.ActualReadyAt > limit ? "Finished after the fitting time." : null;
        if (stage == "Failed") return "Needs a reprint before the fitting visit.";
        if (limit <= now) return "Not ready by the needed time.";
        if (stage == "Waiting") return "Not scheduled yet.";
        if (ready is null) return "No reliable ready time. Check the printer.";
        return ready > limit ? "Will be ready after the needed time." : null;
    }

    private static string? Attention(string stage, PrintJob? job, ProductionTask? unload, FabricationRequirement? requirement,
        Dictionary<Guid, PrintJob> occupied, ILookup<Guid, ProductionTask> tasks, DateTimeOffset now)
    {
        if (job is null) return null;
        if (stage == "Failed")
            return job.ActualSetupAt.HasValue && !job.ActualReleaseAt.HasValue
                ? "Print failed. Clear the printer, then reprint."
                : $"Print failed{(string.IsNullOrWhiteSpace(job.OutcomeReason) ? "" : $": {job.OutcomeReason}")}. Reprint.";
        if (stage == "Waiting" && requirement?.InputReadyAt is null) return "Waiting for the scan to be confirmed.";
        if (stage == "Printing" && job.Status != PrintJobStatus.Setup &&
            (job.TelemetryProgress is double reported ? reported >= 1 : PrintEnd(job) <= now))
            return "The print should be done. Unload it, then confirm the printer is cleared.";
        if (stage == "Scheduled")
        {
            var busy = job.PrinterId is Guid planned && occupied.TryGetValue(planned, out var holder) && holder.Id != job.Id;
            if (job.PlannedStart <= now && !busy) return "The printer is free. Start setup now.";
            if (job.PlannedStart <= now) return "Setup has not started at the planned time.";
            if (job.PrinterId is Guid printer && occupied.TryGetValue(printer, out var occupant) && occupant.Id != job.Id)
            {
                var done = ProductionTimeline.EstimateRelease(occupant,
                    tasks[occupant.Id].SingleOrDefault(task => task.Type == ProductionTaskType.Unload), now);
                if (done is null || done > job.PlannedStart) return "The printer is still busy with an earlier job.";
            }
        }

        return null;
    }

    private static DateTimeOffset PrintEnd(PrintJob job)
        => job.ActualPrintEndAt ?? (job.ActualPrintAt ?? job.ActualSetupAt ?? job.PlannedStart ?? DateTimeOffset.MinValue)
            .AddMinutes(job.PrintMinutes);

    private static object? NextAction(PrintJob? job, ProductionTask[] tasks, Dictionary<Guid, string> staff,
        FabricationRequirement? requirement, TreatmentStatus treatment, Printer? printer, Guid me,
        HashSet<(ProductionTaskType, string)> qualified, Dictionary<Guid, PrintJob> occupied, ReadinessFacts facts,
        DateTimeOffset now)
    {
        if (job is null || requirement is null) return null;
        ProductionTask? Of(ProductionTaskType type) => tasks.SingleOrDefault(task => task.Type == type);
        var washing = Of(ProductionTaskType.PostProcess)?.Status == ProductionTaskStatus.InProgress;
        // A failed print that still sits on the printer is cleared the same way as a finished one.
        var holdsPrinter = job.ActualSetupAt.HasValue && !job.ActualReleaseAt.HasValue;
        (string Action, string Label, ProductionTask? Task)? step = job.Status switch
        {
            PrintJobStatus.Scheduled => ("start-setup", "Start setup", Of(ProductionTaskType.Setup)),
            PrintJobStatus.Setup => ("start-print", "Start printing", Of(ProductionTaskType.Setup)),
            PrintJobStatus.Printing or PrintJobStatus.AwaitingUnload => ("release", "Printer cleared", Of(ProductionTaskType.Unload)),
            PrintJobStatus.PostProcessing => washing
                ? ("confirm-ready", "Wash and cure done", Of(ProductionTaskType.PostProcess))
                : ("start-post-process", "Start wash and cure", Of(ProductionTaskType.PostProcess)),
            PrintJobStatus.Failed when holdsPrinter => ("release", "Clear failed print", Of(ProductionTaskType.Unload)),
            _ => null
        };
        if (step is null) return null;

        var (action, label, task) = step.Value;
        var readiness = JobReadiness.Evaluate(action, job, requirement, treatment, tasks, me, qualified, printer, occupied,
            facts, now);
        return new
        {
            action,
            label,
            staffId = task?.StaffId,
            staffName = task is null ? null : staff.GetValueOrDefault(task.StaffId, "Inactive staff"),
            when = task?.PlannedStart,
            ready = readiness.Ready,
            waitingOn = readiness.WaitingOn,
            until = readiness.Until
        };
    }

    private static IEnumerable<LaneBlock> Blocks(PrintJob job, ProductionTask[] tasks,
        Dictionary<Guid, Guid> requirementItems, Dictionary<Guid, string> labels, DateTimeOffset now)
    {
        if (!requirementItems.TryGetValue(job.FabricationRequirementId, out var itemId) || !labels.TryGetValue(itemId, out var label) ||
            (job.ActualSetupAt ?? job.PlannedStart) is not DateTimeOffset setupStart)
            yield break;

        var printStart = job.ActualPrintAt ?? setupStart.AddMinutes(job.SetupMinutes);
        var printEnd = job.ActualPrintEndAt ?? printStart.AddMinutes(job.PrintMinutes);
        // A finished print that nobody has unloaded yet still holds the printer, so its bar keeps growing.
        if (job.ActualSetupAt.HasValue && !job.ActualReleaseAt.HasValue && printEnd < now) printEnd = now;
        var finishing = tasks.SingleOrDefault(task => task.Type == ProductionTaskType.PostProcess);
        yield return new(itemId, label, "Setup", setupStart, printStart);
        yield return new(itemId, label, "Print", printStart, printEnd);
        if (finishing is not null)
            yield return new(itemId, label, "Wash and cure", finishing.ActualStart ?? finishing.PlannedStart,
                finishing.ActualEnd ?? finishing.PlannedEnd);
    }

    private sealed record LaneBlock(Guid CaseId, string Label, string Kind, DateTimeOffset Start, DateTimeOffset End);

    // What the printer reported; for a printer that sends no progress, the share of the print time gone by.
    private static int? PrintPercent(PrintJob? job, DateTimeOffset now)
    {
        if (job is null) return null;
        if (job.TelemetryProgress is double reported) return (int)Math.Round(reported * 100);
        if (job.ActualPrintAt is not DateTimeOffset started || job.PrintMinutes <= 0) return null;
        var share = (now - started).TotalMinutes / job.PrintMinutes;
        return (int)Math.Clamp(Math.Round(share * 100), 0, 99);
    }
}
