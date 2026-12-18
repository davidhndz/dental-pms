using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Manufacturing;

/// <summary>Can the next step run right now, and if not, what is it waiting for, in words for staff.</summary>
internal sealed record Readiness(bool Ready, string? WaitingOn = null, DateTimeOffset? Until = null)
{
    public static readonly Readiness Go = new(true);

    public static Readiness Wait(string reason, DateTimeOffset? until = null) => new(false, reason, until);
}

/// <summary>
/// What the answer depends on, loaded once for a whole board. It holds working hours, time off and bookings for the next
/// half day. The same rules guard the real actions in <see cref="ProductionJobs"/>, and a contract test checks that every
/// button the board offers really works.
/// </summary>
internal sealed class ReadinessFacts
{
    public static readonly TimeSpan Window = TimeSpan.FromHours(14);

    public required TimeZoneInfo Zone { get; init; }
    public required HashSet<Guid> ActiveResources { get; init; }
    public required ILookup<Guid, WeeklyHours> Hours { get; init; }
    public required List<ResourceUnavailability> TimeOff { get; init; }
    public required List<ResourceReservation> Bookings { get; init; }
    public required Dictionary<Guid, Guid> StaffResource { get; init; }
    public required Dictionary<Guid, string> StaffName { get; init; }
    public required Dictionary<Guid, Guid> StationResource { get; init; }
    public required Dictionary<Guid, string> StationName { get; init; }

    public static async Task<ReadinessFacts> LoadAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        var end = now + Window;
        var staff = await database.Staff.AsNoTracking().Select(item => new { item.Id, item.ResourceId, item.Name }).ToListAsync(token);
        var stations = await database.PostProcessingStations.AsNoTracking().Select(item => new { item.Id, item.ResourceId, item.Name }).ToListAsync(token);
        return new ReadinessFacts
        {
            Zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token)),
            ActiveResources = (await database.Resources.AsNoTracking().Where(item => item.Active).Select(item => item.Id).ToListAsync(token)).ToHashSet(),
            Hours = (await database.ResourceAvailability.AsNoTracking().ToListAsync(token))
                .ToLookup(item => item.ResourceId, item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)),
            TimeOff = await database.ResourceUnavailability.AsNoTracking().Where(item => item.StartAt < end && item.EndAt > now).ToListAsync(token),
            Bookings = await database.Reservations.AsNoTracking().Where(item => item.ReleasedAt == null && item.StartAt < end && item.EndAt > now).ToListAsync(token),
            StaffResource = staff.ToDictionary(item => item.Id, item => item.ResourceId),
            StaffName = staff.ToDictionary(item => item.Id, item => item.Name),
            StationResource = stations.ToDictionary(item => item.Id, item => item.ResourceId),
            StationName = stations.ToDictionary(item => item.Id, item => item.Name)
        };
    }

    /// <summary>Why a person or station cannot start work from now for this long, or null when they can.</summary>
    public (string Reason, DateTimeOffset? Until)? TouchBlock(Guid resource, string name, DateTimeOffset from, DateTimeOffset to,
        Guid? ownTask, Guid? ownJob = null)
    {
        if (!ActiveResources.Contains(resource)) return ($"{name} is not active.", null);
        if (!ScheduleTime.Covers(Hours[resource], from, to, Zone)) return ($"{name} is outside working hours right now.", null);
        if (TimeOff.Any(item => item.ResourceId == resource && item.StartAt < to && item.EndAt > from))
            return ($"{name} has time off marked right now.", null);

        var clash = Bookings.Where(item => item.ResourceId == resource && item.StartAt < to && item.EndAt > from &&
                (ownTask is null || item.ProductionTaskId != ownTask) && (ownJob is null || item.PrintJobId != ownJob))
            .OrderBy(item => item.EndAt).FirstOrDefault();
        return clash is null ? null
            : ($"{name} is booked for something else until {TimeZoneInfo.ConvertTime(clash.EndAt, Zone):h:mm tt}.", clash.EndAt);
    }
}

internal static class JobReadiness
{
    public static DateTimeOffset ExpectedRelease(PrintJob job, ProductionTask[] tasks, DateTimeOffset printStart)
    {
        var printEnd = printStart.AddMinutes(job.PrintMinutes);
        var planned = tasks.FirstOrDefault(item => item.Type == ProductionTaskType.Unload)?.PlannedStart ?? printEnd;
        return (printEnd > planned ? printEnd : planned).AddMinutes(job.UnloadMinutes);
    }

    public static Readiness Evaluate(string action, PrintJob job, FabricationRequirement requirement, TreatmentStatus treatment,
        ProductionTask[] tasks, Guid me, HashSet<(ProductionTaskType, string)> qualified, Printer? printer,
        Dictionary<Guid, PrintJob> occupied, ReadinessFacts facts, DateTimeOffset now)
    {
        ProductionTask? Of(ProductionTaskType type) => tasks.FirstOrDefault(item => item.Type == type);
        var tag = requirement.CompatibilityTag;
        var terminal = job.Status is PrintJobStatus.Failed or PrintJobStatus.Cancelled;

        // Only the person assigned to the step does it, and only if they are qualified for this kind of work.
        Readiness? Owner(ProductionTaskType type, bool anyQualified = false)
        {
            var task = Of(type);
            if (!qualified.Contains((type, tag)))
                return Readiness.Wait("You are not qualified for this step.");
            if (!anyQualified && (task is null || task.StaffId != me))
                return Readiness.Wait($"{(task is null ? "Another person" : facts.StaffName.GetValueOrDefault(task.StaffId, "Another person"))} does this step.");
            return null;
        }

        switch (action)
        {
            case "start-setup":
                {
                    if (requirement.InputReadyAt is null) return Readiness.Wait("Waiting for the scan to be confirmed.");
                    if (treatment is not (TreatmentStatus.Accepted or TreatmentStatus.Scheduled)) return Readiness.Wait("The treatment is not accepted.");
                    if (requirement.Design is DesignStatus.Designing or DesignStatus.Review) return Readiness.Wait("Waiting for the design to be approved.");
                    if (printer is null || !printer.Active || !printer.CompatibilityTags.Contains(tag)) return Readiness.Wait("No usable printer is assigned.");
                    if (Owner(ProductionTaskType.Setup) is { } blocked) return blocked;
                    if (occupied.TryGetValue(printer.Id, out var holder) && holder.Id != job.Id)
                        return Readiness.Wait($"{printer.Name} still holds an earlier print.");

                    var setup = Of(ProductionTaskType.Setup)!;
                    if (facts.TouchBlock(facts.StaffResource[setup.StaffId], facts.StaffName[setup.StaffId], now, now.AddMinutes(job.SetupMinutes), setup.Id) is var (why, until))
                        return Readiness.Wait(why, until);
                    if (facts.TouchBlock(printer.ResourceId, printer.Name, now, ExpectedRelease(job, tasks, now.AddMinutes(job.SetupMinutes)), null, job.Id) is var (printerWhy, printerUntil))
                        return Readiness.Wait(printerWhy, printerUntil);
                    return Readiness.Go;
                }
            case "start-print":
                {
                    if (job.Status != PrintJobStatus.Setup) return Readiness.Wait("Setup has not started.");
                    if (Owner(ProductionTaskType.Setup) is { } blocked) return blocked;
                    if (printer is not null &&
                        facts.TouchBlock(printer.ResourceId, printer.Name, now, ExpectedRelease(job, tasks, now), null, job.Id) is var (why, until))
                        return Readiness.Wait(why, until);
                    return Readiness.Go;
                }
            case "release":
                {
                    if (!job.ActualSetupAt.HasValue || job.ActualReleaseAt.HasValue) return Readiness.Wait("Nothing is on the printer.");
                    if (Owner(ProductionTaskType.Unload, anyQualified: terminal) is { } blocked) return blocked;
                    if (terminal) return Readiness.Go;
                    if (PrintFinished(job, now)) return Readiness.Go;
                    var left = job.TelemetryProgress is double progress ? (1 - progress) * job.PrintMinutes : (PrintEnd(job) - now).TotalMinutes;
                    return Readiness.Wait($"{printer?.Name ?? "The printer"} is still printing (about {Math.Max(1, Math.Round(left)):0} min left).", PrintEnd(job));
                }
            case "start-post-process":
                {
                    var wash = Of(ProductionTaskType.PostProcess);
                    if (job.Status != PrintJobStatus.PostProcessing || wash is null || wash.Status != ProductionTaskStatus.Planned)
                        return Readiness.Wait("Not ready for wash and cure.");
                    if (Owner(ProductionTaskType.PostProcess) is { } blocked) return blocked;
                    var end = now.AddMinutes(job.PostProcessMinutes);
                    if (facts.TouchBlock(facts.StaffResource[wash.StaffId], facts.StaffName[wash.StaffId], now, end, wash.Id) is var (why, until))
                        return Readiness.Wait(why, until);
                    if (wash.StationId is Guid station &&
                        facts.TouchBlock(facts.StationResource[station], facts.StationName[station], now, end, wash.Id) is var (stationWhy, stationUntil))
                        return Readiness.Wait(stationWhy, stationUntil);
                    return Readiness.Go;
                }
            case "confirm-ready":
                return job.Status == PrintJobStatus.PostProcessing && Of(ProductionTaskType.PostProcess)?.Status == ProductionTaskStatus.InProgress
                    ? Owner(ProductionTaskType.PostProcess) ?? Readiness.Go : Readiness.Wait("Wash and cure has not started.");
            default:
                return Readiness.Wait("That step is not available.");
        }
    }

    /// <summary>The part is done printing: the printer reported 100 percent, or the estimated end has passed.</summary>
    public static bool PrintFinished(PrintJob job, DateTimeOffset now)
        => job.Status == PrintJobStatus.AwaitingUnload || job.ActualPrintEndAt.HasValue ||
            (job.TelemetryProgress is double reported ? reported >= 1 : PrintEnd(job) <= now);

    private static DateTimeOffset PrintEnd(PrintJob job)
        => job.ActualPrintEndAt ?? (job.ActualPrintAt ?? job.ActualSetupAt ?? job.PlannedStart ?? DateTimeOffset.MinValue).AddMinutes(job.PrintMinutes);
}
