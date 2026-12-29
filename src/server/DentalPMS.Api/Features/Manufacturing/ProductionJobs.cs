using System.Text.Json.Serialization;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Notifications;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DentalPMS.Api.Features.Manufacturing;

internal sealed class ProductionJobs(
    PmsDbContext database, ResourceRegistry registry, TimeProvider clock, IConfiguration configuration, Notifier notifier,
    ScheduleSignal signal)
{
    public async Task<IResult> ScheduleAsync(
        Guid id, PlanJobRequest request, bool reschedule, HttpContext context, CancellationToken token)
    {
        if (!ScheduleTime.TryInstant(request.Start, out var start) || start < clock.GetUtcNow() ||
            start.Year > 9998 || request.Estimates is not { Valid: true })
        {
            return ApiProblem.Invalid(context, "Enter a future start with an offset and valid production durations.");
        }

        await using var transaction = database.Database.CurrentTransaction is null
            ? await database.BeginSchedulingWriteAsync(token) : null;
        var job = await database.PrintJobs.FindAsync([id], token);
        if (job is null) return Results.NotFound();
        if (job.Version != request.Version) return ApiProblem.Stale(context);
        if (job.Status != (reschedule ? PrintJobStatus.Scheduled : PrintJobStatus.Queued))
        {
            return Conflict(context, "Only queued jobs can be scheduled and only scheduled jobs can be moved.");
        }

        var requirement = await database.FabricationRequirements.SingleAsync(item => item.Id == job.FabricationRequirementId, token);
        var printer = await database.Printers.SingleOrDefaultAsync(item => item.Id == request.PrinterId && item.Active, token);
        var station = await database.PostProcessingStations.SingleOrDefaultAsync(item => item.Id == request.StationId && item.Active, token);
        if (printer is null || station is null || !printer.CompatibilityTags.Contains(requirement.CompatibilityTag))
        {
            return ApiProblem.Invalid(context, "Select an active compatible printer and an active post-processing station.");
        }

        var estimates = request.Estimates;
        var setupEnd = start.AddMinutes(estimates.Setup);
        var printEnd = setupEnd.AddMinutes(estimates.Print);
        var unloadStart = printEnd;
        if (request.UnloadStart is not null &&
            (!ScheduleTime.TryInstant(request.UnloadStart, out unloadStart) || unloadStart < printEnd ||
                unloadStart > printEnd.AddDays(7)))
        {
            return ApiProblem.Invalid(context, "Set unload after printing, within seven days of print completion.");
        }
        var unloadEnd = unloadStart.AddMinutes(estimates.Unload);
        var postProcessStart = unloadEnd;
        if (request.PostProcessStart is not null &&
            (!ScheduleTime.TryInstant(request.PostProcessStart, out postProcessStart) ||
                postProcessStart < unloadEnd || postProcessStart > unloadEnd.AddDays(7)))
        {
            return ApiProblem.Invalid(context, "Set post-processing after unloading, within seven days of unload completion.");
        }

        var ready = postProcessStart.AddMinutes(estimates.PostProcess);
        var tasks = new[]
        {
            TaskFor(id, ProductionTaskType.Setup, request.SetupStaffId, null, start, setupEnd),
            TaskFor(id, ProductionTaskType.Unload, request.UnloadStaffId, null, unloadStart, unloadEnd),
            TaskFor(id, ProductionTaskType.PostProcess, request.PostProcessStaffId, station.Id, postProcessStart, ready)
        };
        var staffIds = tasks.Select(task => task.StaffId).Distinct().ToArray();
        var staffResources = await database.Staff.Where(item => staffIds.Contains(item.Id) && item.Active)
            .ToDictionaryAsync(item => item.Id, item => item.ResourceId, token);
        if (staffResources.Count != staffIds.Length)
            return ApiProblem.Invalid(context, "Assign an active staff member for each task.");

        var bookings = new List<ResourceReservation> { Reservation(printer.ResourceId, start, unloadEnd, id, null) };
        bookings.AddRange(tasks.Select(task => Reservation(
            staffResources[task.StaffId], task.PlannedStart, task.PlannedEnd, null, task.Id)));
        bookings.Add(Reservation(station.ResourceId, postProcessStart, ready, null, tasks[2].Id));

        var resourceIds = bookings.Select(item => item.ResourceId).Distinct().Order().ToArray();
        foreach (var resourceId in resourceIds) await registry.LockAsync(resourceId, token);

        await database.Entry(printer).ReloadAsync(token);
        var qualifications = await database.StaffQualifications.Where(item =>
            staffIds.Contains(item.StaffId) && item.CompatibilityTag == requirement.CompatibilityTag).ToListAsync(token);
        if (!printer.CompatibilityTags.Contains(requirement.CompatibilityTag) || tasks.Any(task =>
            !qualifications.Any(item => item.StaffId == task.StaffId && item.TaskType == task.Type)))
        {
            return ApiProblem.Invalid(context, "Select a compatible printer and qualified staff for every task.");
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        var hours = await database.ResourceAvailability.Where(item => resourceIds.Contains(item.ResourceId)).ToListAsync(token);
        var active = await database.Resources.Where(item => resourceIds.Contains(item.Id) && item.Active).CountAsync(token);
        var blocked = await database.ResourceUnavailability.Where(item =>
            resourceIds.Contains(item.ResourceId) && item.StartAt < ready && item.EndAt > start).ToListAsync(token);
        if (active != resourceIds.Length || bookings.Any(booking =>
            !ScheduleTime.Covers(hours.Where(item => item.ResourceId == booking.ResourceId)
                .Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)), booking.StartAt, booking.EndAt, zone) ||
            blocked.Any(item => item.ResourceId == booking.ResourceId && item.StartAt < booking.EndAt && item.EndAt > booking.StartAt)))
        {
            return Conflict(context, "A production resource is unavailable during the planned interval.");
        }

        var now = clock.GetUtcNow();
        if (reschedule)
        {
            var oldTasks = await database.ProductionTasks.Where(item => item.PrintJobId == id &&
                item.Status == ProductionTaskStatus.Planned).ToListAsync(token);
            foreach (var task in oldTasks) task.Status = ProductionTaskStatus.Cancelled;
            await ReleaseReservationsAsync(id, oldTasks, now, releasePrinter: true, token);
            await database.SaveChangesAsync(token);
        }

        job.PrinterId = printer.Id;
        job.PlannedStart = start;
        job.PredictedReadyAt = ready;
        job.Status = PrintJobStatus.Scheduled;
        estimates.Apply(job);
        job.MarkChanged(context.Features.Get<StaffMember>()?.Id, now);
        database.ProductionTasks.AddRange(tasks);
        database.Reservations.AddRange(bookings);
        await database.SaveChangesAsync(token);
        if (transaction is not null) await transaction.CommitAsync(token);
        return Results.Ok(job);
    }

    /// <summary>Runs one job action. Clearing the printer then pulls the next waiting job for it forward.</summary>
    public async Task<IResult> ActAsync(
        Guid id, string action, JobActionRequest request, HttpContext context, CancellationToken token,
        Guid? onBehalfOf = null)
    {
        var freed = new FreedPrinter();
        var result = await ActCoreAsync(id, action, request, context, onBehalfOf, freed, token);
        if (freed.Id is Guid printerId) await AdvanceQueueAsync(printerId, context, token);
        if (result is Microsoft.AspNetCore.Http.HttpResults.Ok<PrintJob>)
        {
            // Freed printers and failed prints change what the plan should look like.
            if (action is "release" or "fail" or "cancel") signal.Raise();
            switch (action)
            {
                case "finish-print": await notifier.PrintFinishedAsync(id, token); break;
                case "fail": await notifier.PrintFailedAsync(id, request.Reason?.Trim() ?? "", token); break;
                case "confirm-ready": await notifier.ReadyForFittingAsync(id, token); break;
                case "release" when freed.Id is Guid freedPrinter:
                    // If the next print did not start by itself, tell its setup operator the printer is free.
                    var waiting = await database.PrintJobs.AsNoTracking().Where(item => item.PrinterId == freedPrinter &&
                        item.Status == PrintJobStatus.Scheduled).OrderBy(item => item.PlannedStart).Select(item => (Guid?)item.Id)
                        .FirstOrDefaultAsync(token);
                    if (waiting is Guid next) await notifier.PrinterFreeAsync(next, token);
                    break;
            }
        }

        return result;
    }

    private sealed class FreedPrinter
    {
        public Guid? Id { get; set; }
    }

    /// <summary>
    /// A printer was just cleared. If another job is waiting for it, move that job to the earliest minute the same
    /// people and station can take it, and, where the practice allows it, begin it. Anything that does not fit
    /// leaves the job on its original plan.
    /// </summary>
    private async Task AdvanceQueueAsync(Guid printerId, HttpContext context, CancellationToken token)
    {
        try
        {
            var now = clock.GetUtcNow();
            var start = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, TimeSpan.Zero).AddMinutes(1);
            var next = await database.PrintJobs.Where(item => item.PrinterId == printerId &&
                item.Status == PrintJobStatus.Scheduled && item.PlannedStart != null).OrderBy(item => item.PlannedStart)
                .FirstOrDefaultAsync(token);
            if (next is null) return;

            var ready = await database.FabricationRequirements.AnyAsync(item =>
                item.Id == next.FabricationRequirementId && item.InputReadyAt != null, token);
            if (!ready) return;

            var tasks = await database.ProductionTasks.Where(item => item.PrintJobId == next.Id &&
                item.Status == ProductionTaskStatus.Planned).ToListAsync(token);
            if (tasks.Count != 3 || tasks.Any(item => item.Type == ProductionTaskType.PostProcess && item.StationId is null)) return;

            if (next.PlannedStart > start)
            {
                TaskStaff(ProductionTaskType.Setup, out var setupStaff);
                TaskStaff(ProductionTaskType.Unload, out var unloadStaff);
                TaskStaff(ProductionTaskType.PostProcess, out var postStaff);
                var station = tasks.Single(item => item.Type == ProductionTaskType.PostProcess).StationId!.Value;
                var plan = new PlanJobRequest(next.Version, start.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"), printerId, station,
                    setupStaff, unloadStaff, postStaff,
                    new JobEstimates(next.SetupMinutes, next.PrintMinutes, next.UnloadMinutes, next.PostProcessMinutes)
                    {
                        ResinSwap = next.ResinSwapMinutes
                    });
                await ScheduleAsync(next.Id, plan, true, context, token);
                await database.Entry(next).ReloadAsync(token);
            }

            await AutoStartAsync(next, start, context, token);

            void TaskStaff(ProductionTaskType type, out Guid staffId) => staffId = tasks.Single(item => item.Type == type).StaffId;
        }
        catch (DbUpdateException error) when (IsReservationConflict(error))
        {
            // Someone else holds the slot, so the job simply keeps its original time.
            database.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// The demo can begin a waiting print by itself, as its own setup operator. A real printer needs a person to load it,
    /// so this does nothing unless the practice turned it on.
    /// </summary>
    public async Task AutoStartAsync(PrintJob next, DateTimeOffset due, HttpContext context, CancellationToken token)
    {
        if (!configuration.GetValue<bool>("Production:AutoStartNextPrint") || next.Status != PrintJobStatus.Scheduled ||
            next.PlannedStart > due)
            return;

        var operatorId = await database.ProductionTasks.Where(item => item.PrintJobId == next.Id &&
            item.Type == ProductionTaskType.Setup && item.Status == ProductionTaskStatus.Planned)
            .Select(item => (Guid?)item.StaffId).SingleOrDefaultAsync(token);
        if (operatorId is null) return;

        await ActCoreAsync(next.Id, "start-setup", new JobActionRequest(next.Version, null), context, operatorId, new FreedPrinter(), token);
        await database.Entry(next).ReloadAsync(token);
        if (next.Status == PrintJobStatus.Setup)
            await ActCoreAsync(next.Id, "start-print", new JobActionRequest(next.Version, null), context, operatorId, new FreedPrinter(), token);
    }

    /// <summary>Gives up a job's planned tasks and bookings so the whole set can be planned again together.</summary>
    public async Task ReleasePlanAsync(IReadOnlyCollection<Guid> jobIds, CancellationToken token)
    {
        var now = clock.GetUtcNow();
        foreach (var id in jobIds)
        {
            var planned = await database.ProductionTasks.Where(item => item.PrintJobId == id &&
                item.Status == ProductionTaskStatus.Planned).ToListAsync(token);
            foreach (var task in planned) task.Status = ProductionTaskStatus.Cancelled;
            await ReleaseReservationsAsync(id, planned, now, releasePrinter: true, token);
        }

        await database.SaveChangesAsync(token);
    }

    private async Task<IResult> ActCoreAsync(
        Guid id, string action, JobActionRequest request, HttpContext context, Guid? onBehalfOf,
        FreedPrinter freed, CancellationToken token)
    {
        var actor = onBehalfOf ?? ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        await using var transaction = await database.BeginSchedulingWriteAsync(token);
        var job = await database.PrintJobs.FindAsync([id], token);
        if (job is null) return Results.NotFound();
        if (job.Version != request.Version) return ApiProblem.Stale(context);

        var tasks = await database.ProductionTasks.Where(item => item.PrintJobId == id &&
            item.Status != ProductionTaskStatus.Cancelled).ToListAsync(token);
        var occupied = job.ActualSetupAt.HasValue && !job.ActualReleaseAt.HasValue;
        var terminal = job.Status is PrintJobStatus.Failed or PrintJobStatus.Cancelled;
        switch (action)
        {
            case "start-setup" when job.Status == PrintJobStatus.Scheduled:
                var requirement = await database.FabricationRequirements.SingleAsync(item => item.Id == job.FabricationRequirementId, token);
                var treatmentValid = await database.TreatmentItems.AnyAsync(item => item.Id == requirement.TreatmentItemId &&
                    (item.Status == TreatmentStatus.Accepted || item.Status == TreatmentStatus.Scheduled), token);
                var printerValid = await database.Printers.AnyAsync(item => item.Id == job.PrinterId && item.Active &&
                    item.CompatibilityTags.Contains(requirement.CompatibilityTag), token);
                if (!requirement.InputReadyAt.HasValue || !treatmentValid || !printerValid)
                    return Conflict(context, "Confirm input and check the accepted treatment and printer before starting setup.");
                if (requirement.Design is DesignStatus.Designing or DesignStatus.Review)
                    return Conflict(context, "The design is not approved yet. Approve it before starting setup.");

                if (!await CanOperateAsync(tasks, ProductionTaskType.Setup, requirement.CompatibilityTag, actor, token))
                    return Results.Forbid();

                if (await database.PrintJobs.AnyAsync(item => item.PrinterId == job.PrinterId &&
                    item.ActualSetupAt != null && item.ActualReleaseAt == null, token))
                    return Conflict(context, "The printer is occupied. Confirm physical release of the previous attempt.");

                var occupiedResources = new[]
                {
                    await database.Printers.Where(item => item.Id == job.PrinterId).Select(item => item.ResourceId).SingleAsync(token),
                    await database.Staff.Where(item => item.Id == actor).Select(item => item.ResourceId).SingleAsync(token)
                };
                foreach (var resource in occupiedResources.Order()) await registry.LockAsync(resource, token);
                if (!await CanStartTouchAsync(tasks, ProductionTaskType.Setup, now, job.SetupMinutes, token))
                    return Conflict(context, TouchBlock ?? "The setup operator is unavailable.");

                var setupEnd = now.AddMinutes(job.SetupMinutes);
                var expectedRelease = ExpectedRelease(job, tasks, setupEnd);
                if (!await CanUsePrinterAsync(job, now, expectedRelease, token))
                    return Conflict(context, "The printer is unavailable for the estimated run. Check its hours and bookings.");

                StartTask(tasks, ProductionTaskType.Setup, now);
                job.ActualSetupAt = now;
                job.Status = PrintJobStatus.Setup;
                break;
            case "start-print" when job.Status == PrintJobStatus.Setup:
                if (!await CanOperateAsync(tasks, ProductionTaskType.Setup, job, actor, token)) return Results.Forbid();
                if (!await CanUsePrinterAsync(job, now, ExpectedRelease(job, tasks, now), token))
                    return Conflict(context, "The print and unload would run outside printer availability.");

                FinishTask(tasks, ProductionTaskType.Setup, now);
                await ReleaseReservationsAsync(id, tasks.Where(task => task.Type == ProductionTaskType.Setup), now, false, token);
                job.ActualPrintAt = now;
                job.Status = PrintJobStatus.Printing;
                break;
            case "finish-print" when job.Status == PrintJobStatus.Printing:
                if (!await CanOperateAsync(tasks, ProductionTaskType.Unload, job, actor, token)) return Results.Forbid();
                job.ActualPrintEndAt = now;
                job.Status = PrintJobStatus.AwaitingUnload;
                break;
            case "start-unload" when job.Status == PrintJobStatus.AwaitingUnload &&
                tasks.Any(item => item.Type == ProductionTaskType.Unload && item.Status == ProductionTaskStatus.Planned):
                if (!await CanOperateAsync(tasks, ProductionTaskType.Unload, job, actor, token)) return Results.Forbid();
                if (!await CanStartTouchAsync(tasks, ProductionTaskType.Unload, now, job.UnloadMinutes, token))
                    return Conflict(context, TouchBlock ?? "The unload operator is unavailable. The printer remains occupied.");
                StartTask(tasks, ProductionTaskType.Unload, now);
                break;
            case "release" when occupied && (terminal || job.Status is PrintJobStatus.Printing or PrintJobStatus.AwaitingUnload):
                if (!await CanOperateAsync(tasks, ProductionTaskType.Unload, job, actor, token, terminal)) return Results.Forbid();
                if (!terminal && !JobReadiness.PrintFinished(job, now))
                    return Conflict(context, "The print is still running. Clear the printer once it finishes, or mark the print failed.");
                if (!terminal)
                {
                    // One confirmation: the part is out and the printer is clear. Unloading needs no separate step.
                    job.ActualPrintEndAt ??= now;
                    if (tasks.Single(item => item.Type == ProductionTaskType.Unload).Status == ProductionTaskStatus.Planned)
                        StartTask(tasks, ProductionTaskType.Unload, now);
                    FinishTask(tasks, ProductionTaskType.Unload, now);
                    job.Status = PrintJobStatus.PostProcessing;
                }

                job.ActualReleaseAt = now;
                await ReleaseReservationsAsync(id, tasks.Where(task => terminal || task.Type == ProductionTaskType.Unload),
                    now, releasePrinter: true, token);
                freed.Id = job.PrinterId;
                break;
            case "start-post-process" when job.Status == PrintJobStatus.PostProcessing &&
                tasks.Any(item => item.Type == ProductionTaskType.PostProcess && item.Status == ProductionTaskStatus.Planned):
                if (!await CanOperateAsync(tasks, ProductionTaskType.PostProcess, job, actor, token)) return Results.Forbid();
                if (!await CanStartTouchAsync(tasks, ProductionTaskType.PostProcess, now, job.PostProcessMinutes, token))
                    return Conflict(context, TouchBlock ?? "The post-processing operator or station is unavailable.");
                StartTask(tasks, ProductionTaskType.PostProcess, now);
                break;
            case "confirm-ready" when job.Status == PrintJobStatus.PostProcessing &&
                tasks.Any(item => item.Type == ProductionTaskType.PostProcess && item.Status == ProductionTaskStatus.InProgress):
                if (!await CanOperateAsync(tasks, ProductionTaskType.PostProcess, job, actor, token)) return Results.Forbid();
                FinishTask(tasks, ProductionTaskType.PostProcess, now);
                await ReleaseReservationsAsync(id, tasks.Where(task => task.Type == ProductionTaskType.PostProcess), now, false, token);
                job.ActualReadyAt = now;
                job.Status = PrintJobStatus.Ready;
                break;
            case "fail" when job.ActualSetupAt.HasValue && !terminal && job.Status != PrintJobStatus.Ready:
            case "cancel" when !terminal && job.Status != PrintJobStatus.Ready:
                if (job.ActualSetupAt.HasValue && !context.User.IsInRole(StaffRoles.Administrator) &&
                    !tasks.Any(task => task.StaffId == actor)) return Results.Forbid();

                var reason = request.Reason?.Trim();
                if (string.IsNullOrEmpty(reason) || reason.Length > 240)
                    return ApiProblem.Invalid(context, "Enter a reason of up to 240 characters.");

                job.Status = action == "fail" ? PrintJobStatus.Failed : PrintJobStatus.Cancelled;
                job.OutcomeReason = reason;
                if (job.ActualPrintAt.HasValue) job.ActualPrintEndAt ??= now;
                foreach (var task in tasks.Where(item => item.Status != ProductionTaskStatus.Completed))
                {
                    if (task.ActualStart.HasValue) task.ActualEnd = now;
                    task.Status = ProductionTaskStatus.Cancelled;
                }

                await ReleaseReservationsAsync(id, tasks, now, releasePrinter: !occupied, token);
                break;
            default:
                return Conflict(context, "That action is unavailable at the current job stage.");
        }

        job.MarkChanged(actor, now);
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Results.Ok(job);
    }

    private static DateTimeOffset ExpectedRelease(PrintJob job, List<ProductionTask> tasks, DateTimeOffset printStart)
    {
        var printEnd = printStart.AddMinutes(job.PrintMinutes);
        var planned = tasks.Single(item => item.Type == ProductionTaskType.Unload).PlannedStart;
        return (printEnd > planned ? printEnd : planned).AddMinutes(job.UnloadMinutes);
    }

    private async Task<bool> CanStartTouchAsync(List<ProductionTask> tasks, ProductionTaskType type,
        DateTimeOffset from, int minutes, CancellationToken token)
    {
        var task = tasks.Single(item => item.Type == type);
        var staffResource = await database.Staff.Where(item => item.Id == task.StaffId)
            .Select(item => item.ResourceId).SingleAsync(token);
        var resources = new List<Guid> { staffResource };
        if (task.StationId is Guid station)
            resources.Add(await database.PostProcessingStations.Where(item => item.Id == station)
                .Select(item => item.ResourceId).SingleAsync(token));

        foreach (var resource in resources.Order()) await registry.LockAsync(resource, token);
        var to = from.AddMinutes(minutes);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        var hours = await database.ResourceAvailability.Where(item => resources.Contains(item.ResourceId)).ToListAsync(token);
        var names = new Dictionary<Guid, string>();
        foreach (var row in await database.Staff.Where(item => resources.Contains(item.ResourceId)).Select(item => new { item.ResourceId, item.Name }).ToListAsync(token))
            names[row.ResourceId] = row.Name;
        foreach (var row in await database.PostProcessingStations.Where(item => resources.Contains(item.ResourceId)).Select(item => new { item.ResourceId, item.Name }).ToListAsync(token))
            names[row.ResourceId] = row.Name;
        string Name(Guid resource) => names.GetValueOrDefault(resource, "A resource");

        TouchBlock = null;
        foreach (var resource in resources)
        {
            if (!await database.Resources.AnyAsync(item => item.Id == resource && item.Active, token))
                TouchBlock = $"{Name(resource)} is not active.";
            else if (!ScheduleTime.Covers(hours.Where(item => item.ResourceId == resource)
                         .Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)), from, to, zone))
                TouchBlock = $"{Name(resource)} is outside working hours right now.";
            else if (await database.ResourceUnavailability.AnyAsync(item => item.ResourceId == resource && item.StartAt < to && item.EndAt > from, token))
                TouchBlock = $"{Name(resource)} has time off marked right now.";
            else if (await database.Reservations.Where(item => item.ResourceId == resource && item.ReleasedAt == null &&
                         item.ProductionTaskId != task.Id && item.StartAt < to && item.EndAt > from)
                         .OrderBy(item => item.EndAt).Select(item => (DateTimeOffset?)item.EndAt).FirstOrDefaultAsync(token) is { } busyUntil)
                TouchBlock = $"{Name(resource)} is booked for something else until {TimeZoneInfo.ConvertTime(busyUntil, zone):h:mm tt}. Move that booking or start after it.";
            if (TouchBlock is not null) return false;
        }

        return true;
    }

    /// <summary>Why the last start-of-task check said no, in words for staff.</summary>
    private string? TouchBlock { get; set; }

    private async Task<bool> CanUsePrinterAsync(PrintJob job, DateTimeOffset from, DateTimeOffset to, CancellationToken token)
    {
        var resource = await database.Printers.Where(item => item.Id == job.PrinterId)
            .Select(item => item.ResourceId).SingleAsync(token);
        await registry.LockAsync(resource, token);
        if (!await database.Resources.AnyAsync(item => item.Id == resource && item.Active, token)) return false;

        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        var hours = await database.ResourceAvailability.Where(item => item.ResourceId == resource)
            .Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToListAsync(token);
        return ScheduleTime.Covers(hours, from, to, zone) &&
            !await database.ResourceUnavailability.AnyAsync(item => item.ResourceId == resource &&
                item.StartAt < to && item.EndAt > from, token) &&
            !await database.Reservations.AnyAsync(item => item.ResourceId == resource && item.ReleasedAt == null &&
                item.PrintJobId != job.Id && item.StartAt < to && item.EndAt > from, token);
    }

    private async Task<bool> CanOperateAsync(
        List<ProductionTask> tasks, ProductionTaskType type, PrintJob job, Guid actor, CancellationToken token,
        bool emergencyRelease = false)
    {
        var tag = await database.FabricationRequirements.Where(item => item.Id == job.FabricationRequirementId)
            .Select(item => item.CompatibilityTag).SingleAsync(token);
        return await CanOperateAsync(tasks, type, tag, actor, token, emergencyRelease);
    }

    private Task<bool> CanOperateAsync(
        List<ProductionTask> tasks, ProductionTaskType type, string tag, Guid actor, CancellationToken token,
        bool emergencyRelease = false)
    {
        if (!emergencyRelease && !tasks.Any(task => task.Type == type && task.StaffId == actor))
            return Task.FromResult(false);

        return database.StaffQualifications.AnyAsync(item =>
            item.StaffId == actor && item.TaskType == type && item.CompatibilityTag == tag, token);
    }

    private async Task ReleaseReservationsAsync(
        Guid jobId, IEnumerable<ProductionTask> tasks, DateTimeOffset now, bool releasePrinter, CancellationToken token)
    {
        var ids = tasks.Select(task => (Guid?)task.Id).ToArray();
        var reservations = await database.Reservations.Where(item => item.ReleasedAt == null &&
            ((releasePrinter && item.PrintJobId == jobId) || ids.Contains(item.ProductionTaskId))).ToListAsync(token);
        foreach (var reservation in reservations) reservation.Release(now);
    }

    private static ProductionTask TaskFor(Guid job, ProductionTaskType type, Guid staff, Guid? station, DateTimeOffset start, DateTimeOffset end)
        => new() { Id = Guid.NewGuid(), PrintJobId = job, Type = type, StaffId = staff, StationId = station, PlannedStart = start, PlannedEnd = end };

    private static ResourceReservation Reservation(Guid resource, DateTimeOffset start, DateTimeOffset end, Guid? job, Guid? task)
        => new() { Id = Guid.NewGuid(), ResourceId = resource, StartAt = start, EndAt = end, PrintJobId = job, ProductionTaskId = task };

    private static void StartTask(List<ProductionTask> tasks, ProductionTaskType type, DateTimeOffset now)
    {
        var task = tasks.Single(item => item.Type == type);
        task.ActualStart = now;
        task.Status = ProductionTaskStatus.InProgress;
    }

    private static void FinishTask(List<ProductionTask> tasks, ProductionTaskType type, DateTimeOffset now)
    {
        var task = tasks.Single(item => item.Type == type);
        task.ActualEnd = now;
        task.Status = ProductionTaskStatus.Completed;
    }

    internal static IResult Conflict(HttpContext context, string message)
        => ApiProblem.Result(context, 409, message, "PRODUCTION_CONFLICT");

    internal static bool IsReservationConflict(DbUpdateException error) => error.InnerException is PostgresException
    {
        ConstraintName: "ux_print_job_occupied_printer" or "ex_resource_reservation_no_overlap",
        SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ExclusionViolation
    };
}

internal sealed record JobEstimates(int Setup, int Print, int Unload, int PostProcess)
{
    /// <summary>Minutes of Setup the planner added for a resin swap. Set by the planner, never read from a request.</summary>
    [JsonIgnore]
    public int ResinSwap { get; init; }

    public bool Valid => Setup is > 0 and <= 1440 && Print is > 0 and <= 1440 &&
        Unload is > 0 and <= 1440 && PostProcess is > 0 and <= 1440;

    public void Apply(PrintJob job)
    {
        job.SetupMinutes = Setup;
        job.ResinSwapMinutes = ResinSwap;
        job.PrintMinutes = Print;
        job.UnloadMinutes = Unload;
        job.PostProcessMinutes = PostProcess;
    }
}

internal sealed record PlanJobRequest(Guid Version, string Start, Guid PrinterId, Guid StationId,
    Guid SetupStaffId, Guid UnloadStaffId, Guid PostProcessStaffId, JobEstimates? Estimates, string? UnloadStart = null, string? PostProcessStart = null);

internal sealed record JobActionRequest(Guid Version, string? Reason);
