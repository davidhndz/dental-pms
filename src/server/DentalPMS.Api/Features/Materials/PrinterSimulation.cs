using DentalPMS.Api.Features.Appliances;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Notifications;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Materials;

/// <summary>Demo-only control of the simulated printers. Speed multiplies how fast simulated time passes.</summary>
public sealed class SimulatorControl
{
    private volatile bool _paused;
    private double _speed = 10;

    public bool Enabled { get; set; }
    public bool Paused { get => _paused; set => _paused = value; }
    public double Speed { get => Volatile.Read(ref _speed); set => Volatile.Write(ref _speed, Math.Clamp(value, 1, 600)); }
}

/// <summary>
/// Plays the part of the printer hardware. It reports progress and resin use for running prints, announces finished
/// or failed prints, and warns about low or expiring resin. It never presses a staff button: clearing the printer,
/// refilling and starting prints stay with people.
/// </summary>
internal sealed class PrinterSimulation(PmsDbContext database, TimeProvider clock, SimulatorControl control, Notifier notifier)
{
    public const decimal LowFraction = 0.2m;
    private static readonly TimeSpan ExpiryWarning = TimeSpan.FromDays(30);

    private readonly List<(PrinterEventKind Kind, Guid? JobId, string Message)> _pending = [];
    private readonly List<Guid> _designs = [];

    /// <summary>Simulated minutes the make-believe design tool needs.</summary>
    public const double DesignMinutes = 6;

    private sealed record Running(PrintJob Job, Printer Printer, decimal ResinMl, string Appliance);

    public async Task<int> TickAsync(CancellationToken token)
    {
        try
        {
            var changed = await AdvanceAsync(token);
            return changed;
        }
        catch (DbUpdateConcurrencyException)
        {
            // A person acted on the same job at the same moment. Try again on the next tick.
            database.ChangeTracker.Clear();
            return 0;
        }
    }

    private async Task<int> AdvanceAsync(CancellationToken token)
    {
        var now = clock.GetUtcNow();
        var running = await LoadRunningAsync(null, token);
        foreach (var item in running)
        {
            var (job, printer) = (item.Job, item.Printer);
            if (job.TelemetryProgress is null)
            {
                // First report for a print that was already running: pick up where the real clock says it is.
                var started = job.ActualPrintAt ?? now;
                var startedAt = Math.Clamp((now - started).TotalMinutes / Math.Max(1, job.PrintMinutes), 0, 0.99);
                job.TelemetryProgress = startedAt;
                job.ResinUsedMl = item.ResinMl * (decimal)startedAt;
                job.TelemetryAt = now;
                printer.TelemetryState = "Printing";
                continue;
            }

            var last = job.TelemetryAt ?? now;
            job.TelemetryAt = now;
            if (control.Paused) continue;

            var before = job.TelemetryProgress ?? 0;
            var advance = Math.Max(0, (now - last).TotalMinutes) * control.Speed / Math.Max(1, job.PrintMinutes);
            var after = Math.Min(1, before + advance);
            var used = item.ResinMl * (decimal)(after - before);
            job.TelemetryProgress = after;
            job.ResinUsedMl += used;
            var capacity = Math.Max(1, printer.TankCapacityMl);
            var wasLow = printer.TankMl / capacity < LowFraction;
            printer.TankMl = Math.Max(0, printer.TankMl - used);
            printer.TelemetryState = "Printing";

            if (printer.TankMl <= 0 && after < 1)
            {
                await FailAsync(item, "Resin ran out mid-print.", "Resin ran out", now, token);
                continue;
            }

            if (!wasLow && printer.TankMl / capacity < LowFraction)
                Emit(printer, job, PrinterEventKind.ResinLow, EventSeverity.Warning,
                    $"{printer.Name} resin is low: {printer.TankMl:0} mL left.", now);
            if (after >= 1) Complete(item, now);
        }

        if (!control.Paused) await AdvanceDesignsAsync(now, null, token);

        // Save first so the printer states below are worked out from the jobs as they now stand.
        var saved = await database.SaveChangesAsync(token);
        await RefreshPrintersAsync(now, token);
        saved += await database.SaveChangesAsync(token);
        await FlushAsync(token);
        return saved;
    }

    /// <summary>Marks printers idle, finished or faulted from their jobs and raises resin and expiry warnings.</summary>
    private async Task RefreshPrintersAsync(DateTimeOffset now, CancellationToken token)
    {
        var printers = await database.Printers.Where(item => item.RemovedAt == null).ToListAsync(token);
        var holding = (await database.PrintJobs.AsNoTracking()
            .Where(job => job.ActualSetupAt != null && job.ActualReleaseAt == null && job.PrinterId != null)
            .Select(job => new { job.PrinterId, job.Status, job.ActualPrintEndAt }).ToListAsync(token))
            .ToLookup(job => job.PrinterId!.Value);
        var recentExpiry = (await database.PrinterEvents.AsNoTracking()
            .Where(item => item.Kind == PrinterEventKind.LotExpiring && item.At > now.AddDays(-1))
            .Select(item => item.PrinterId).ToListAsync(token)).ToHashSet();
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        foreach (var printer in printers)
        {
            var jobs = holding[printer.Id].ToArray();
            var state = jobs.Any(job => job.Status == PrintJobStatus.Failed) ? "Fault"
                : jobs.Any(job => job.Status == PrintJobStatus.Printing && job.ActualPrintEndAt is null) ? "Printing"
                : jobs.Length > 0 ? "Finished" : "Idle";
            if (printer.TelemetryState != state) printer.TelemetryState = state;
            if (!control.Paused) printer.LastSeenAt = now;

            if (printer.TankExpiresOn is DateOnly expires && expires.ToDateTime(TimeOnly.MinValue) - today.ToDateTime(TimeOnly.MinValue) <= ExpiryWarning &&
                !recentExpiry.Contains(printer.Id))
            {
                var days = expires.DayNumber - today.DayNumber;
                Emit(printer, null, PrinterEventKind.LotExpiring, days < 0 ? EventSeverity.Critical : EventSeverity.Warning,
                    days < 0 ? $"The resin in {printer.Name} has expired." : $"The resin in {printer.Name} expires in {days} days.", now);
            }
        }
    }

    /// <summary>The make-believe design tool: designs are "ready" after a few simulated minutes.</summary>
    private async Task<int> AdvanceDesignsAsync(DateTimeOffset now, bool? force, CancellationToken token)
    {
        var due = await database.FabricationRequirements.Where(item => item.Design == DesignStatus.Designing).ToListAsync(token);
        var count = 0;
        foreach (var requirement in due)
        {
            var minutes = (now - (requirement.DesignStartedAt ?? now)).TotalMinutes * control.Speed;
            if (force != true && minutes < DesignMinutes) continue;
            requirement.Design = DesignStatus.Review;
            requirement.MarkChanged(null, now);
            _designs.Add(requirement.Id);
            count++;
            if (force == true) break;
        }

        return count;
    }

    /// <summary>Demo controls: make something happen on a printer on demand.</summary>
    public async Task<string?> InjectAsync(string kind, Guid? printerId, CancellationToken token)
    {
        var now = clock.GetUtcNow();
        if (kind == "design-ready")
        {
            var count = await AdvanceDesignsAsync(now, force: true, token);
            if (count == 0) return "No design is being prepared.";
            await database.SaveChangesAsync(token);
            await FlushAsync(token);
            return null;
        }

        if (kind == "low-resin")
        {
            var printer = printerId is Guid id
                ? await database.Printers.SingleOrDefaultAsync(item => item.Id == id && item.RemovedAt == null, token)
                : await database.Printers.Where(item => item.RemovedAt == null && item.LoadedResinTag != null).OrderBy(item => item.Name).FirstOrDefaultAsync(token);
            if (printer is null) return "Choose a printer.";
            printer.TankMl = Math.Min(printer.TankMl, printer.TankCapacityMl * 0.12m);
            Emit(printer, null, PrinterEventKind.ResinLow, EventSeverity.Warning,
                $"{printer.Name} resin is low: {printer.TankMl:0} mL left.", now);
            await database.SaveChangesAsync(token);
            await FlushAsync(token);
            return null;
        }

        var found = (await LoadRunningAsync(printerId, token)).FirstOrDefault();
        if (found is null) return "No print is running on that printer.";
        switch (kind)
        {
            case "finish-print":
                var remaining = found.ResinMl * (decimal)(1 - (found.Job.TelemetryProgress ?? 0));
                found.Job.ResinUsedMl += remaining;
                found.Printer.TankMl = Math.Max(0, found.Printer.TankMl - remaining);
                Complete(found, now);
                break;
            case "fail-print":
                await FailAsync(found, "The printer reported a failure (simulated).", "Print failed", now, token);
                break;
            default:
                return "Unknown event.";
        }

        await database.SaveChangesAsync(token);
        await FlushAsync(token);
        return null;
    }

    /// <summary>Tells staff about what the printers reported, after the changes are safely saved.</summary>
    private async Task FlushAsync(CancellationToken token)
    {
        foreach (var requirementId in _designs.ToList()) await notifier.DesignReadyAsync(requirementId, token);
        _designs.Clear();
        var pending = _pending.ToList();
        _pending.Clear();
        foreach (var (kind, jobId, message) in pending)
        {
            switch (kind)
            {
                case PrinterEventKind.PrintFinished when jobId is Guid finished:
                    await notifier.PrintFinishedAsync(finished, token);
                    break;
                case PrinterEventKind.PrintFailed when jobId is Guid failed:
                    await notifier.PrintFailedAsync(failed, message, token);
                    break;
                case PrinterEventKind.ResinLow or PrinterEventKind.ResinEmpty or PrinterEventKind.LotExpiring:
                    await notifier.AdminAlertAsync(kind.ToString(), kind == PrinterEventKind.LotExpiring ? "Resin expiring" : "Resin low", message, token);
                    break;
            }
        }
    }

    private async Task<List<Running>> LoadRunningAsync(Guid? printerId, CancellationToken token)
    {
        var rows = await (from job in database.PrintJobs
                          join printer in database.Printers on job.PrinterId equals printer.Id
                          join requirement in database.FabricationRequirements on job.FabricationRequirementId equals requirement.Id
                          join item in database.TreatmentItems on requirement.TreatmentItemId equals item.Id
                          join profile in database.ApplianceProfiles on item.CatalogId equals profile.Id
                          where job.Status == PrintJobStatus.Printing && job.ActualPrintAt != null && job.ActualPrintEndAt == null &&
                              (printerId == null || printer.Id == printerId)
                          select new { job, printer, profile.ResinMl, item.ProcedureName }).ToListAsync(token);
        return rows.Select(row => new Running(row.job, row.printer, row.ResinMl, row.ProcedureName)).ToList();
    }

    private void Complete(Running item, DateTimeOffset now)
    {
        var (job, printer) = (item.Job, item.Printer);
        job.TelemetryProgress = 1;
        job.ActualPrintEndAt = now;
        job.Status = PrintJobStatus.AwaitingUnload;
        job.MarkChanged(null, now);
        printer.VatPrintCount++;
        printer.TelemetryState = "Finished";
        Emit(printer, job, PrinterEventKind.PrintFinished, EventSeverity.Info,
            $"{item.Appliance} finished on {printer.Name}. Ready to unload.", now);
    }

    private async Task FailAsync(Running item, string reason, string headline, DateTimeOffset now, CancellationToken token)
    {
        var (job, printer) = (item.Job, item.Printer);
        job.Status = PrintJobStatus.Failed;
        job.OutcomeReason = reason;
        job.ActualPrintEndAt ??= now;
        job.MarkChanged(null, now);
        var tasks = await database.ProductionTasks.Where(task => task.PrintJobId == job.Id &&
            task.Status != ProductionTaskStatus.Completed && task.Status != ProductionTaskStatus.Cancelled).ToListAsync(token);
        foreach (var task in tasks) task.Status = ProductionTaskStatus.Cancelled;
        var ids = tasks.Select(task => (Guid?)task.Id).ToArray();
        foreach (var hold in await database.Reservations.Where(reservation => reservation.ReleasedAt == null &&
                     reservation.ProductionTaskId != null && ids.Contains(reservation.ProductionTaskId)).ToListAsync(token))
            hold.Release(now);

        printer.TelemetryState = "Fault";
        if (printer.TankMl <= 0)
            Emit(printer, job, PrinterEventKind.ResinEmpty, EventSeverity.Critical, $"{printer.Name} is out of resin.", now);
        Emit(printer, job, PrinterEventKind.PrintFailed, EventSeverity.Critical,
            $"{headline}: {item.Appliance} on {printer.Name}. Clear the printer, then reprint.", now);
    }

    internal void Emit(Printer printer, PrintJob? job, PrinterEventKind kind, EventSeverity severity, string message, DateTimeOffset now)
    {
        _pending.Add((kind, job?.Id, message));
        database.PrinterEvents.Add(new PrinterEvent
        {
            Id = Guid.NewGuid(),
            PrinterId = printer.Id,
            PrintJobId = job?.Id,
            Kind = kind,
            Severity = severity,
            Message = message,
            At = now
        });
    }
}

internal sealed class PrinterSimulatorService(IServiceScopeFactory scopes, SimulatorControl control, ILogger<PrinterSimulatorService> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (!control.Enabled) continue;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<PrinterSimulation>().TickAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception error)
            {
                log.LogWarning(error, "Printer simulator tick failed.");
            }
        }
    }
}
