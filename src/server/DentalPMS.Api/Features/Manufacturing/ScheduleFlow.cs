using System.Globalization;
using System.Threading.Channels;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Notifications;
using DentalPMS.Api.Features.Optimization;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Manufacturing;

/// <summary>One recorded move of a job's start time by the automatic planner.</summary>
public sealed class ScheduleChange
{
    public Guid Id { get; init; }
    public Guid PrintJobId { get; init; }
    public DateTimeOffset At { get; init; }
    public DateTimeOffset? FromStart { get; init; }
    public DateTimeOffset ToStart { get; init; }
    public Guid? PrinterId { get; init; }
    public required string Reason { get; init; }
}

internal static class ScheduleChangeMapping
{
    public static void MapScheduleChanges(this ModelBuilder builder) => builder.Entity<ScheduleChange>(entity =>
    {
        entity.ToTable("schedule_change");
        entity.Property(item => item.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(item => item.PrintJobId).HasColumnName("print_job_id");
        entity.Property(item => item.At).HasColumnName("at");
        entity.Property(item => item.FromStart).HasColumnName("from_start");
        entity.Property(item => item.ToStart).HasColumnName("to_start");
        entity.Property(item => item.PrinterId).HasColumnName("printer_id");
        entity.Property(item => item.Reason).HasColumnName("reason").HasMaxLength(160);
        entity.HasIndex(item => new { item.PrintJobId, item.At });
        entity.HasOne<PrintJob>().WithMany().HasForeignKey(item => item.PrintJobId).OnDelete(DeleteBehavior.Cascade);
    });
}

/// <summary>Wakes the planner when something that changes the plan has happened (a printer cleared, a print failed).</summary>
internal sealed class ScheduleSignal
{
    private readonly Channel<bool> channel = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Raise() => channel.Writer.TryWrite(true);

    /// <summary>Waits for a signal or the timeout, whichever comes first.</summary>
    public async Task WaitAsync(TimeSpan timeout, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(timeout);
        try { await channel.Reader.ReadAsync(limit.Token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
    }
}

internal sealed class ScheduleFlowService(IServiceScopeFactory scopes, ScheduleSignal signal, ILogger<ScheduleFlowService> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ScheduleFlow>().RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                log.LogWarning(error, "The automatic planner could not finish a pass. It will try again.");
            }

            await signal.WaitAsync(TimeSpan.FromSeconds(60), stoppingToken);
            // Several events often arrive together; one pass covers them.
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }
}

internal sealed record ReplanOutcome(bool Applied, string Message, int MovedEarlier, int MovedLater, int Scheduled, int FixedLate);

/// <summary>
/// Keeps printers busy: plans every waiting or not-yet-started job again from now, most urgent delivery first, and moves
/// work up whenever a printer and a qualified operator are free. It never makes any job later against its own delivery
/// deadline, and it leaves started work, jobs about to start, and anything that would barely change, where they are.
/// </summary>
internal sealed class ScheduleFlow(PmsDbContext database, PlanningSnapshot snapshot, IScheduleOptimizer optimizer,
    ProductionJobs jobs, Notifier notifier, TimeProvider clock, IConfiguration configuration)
{
    /// <summary>A job due to start this soon is left alone, and smaller moves than this are not worth the disruption.</summary>
    internal static readonly TimeSpan Worthwhile = TimeSpan.FromMinutes(10);

    public async Task<ReplanOutcome> RunAsync(CancellationToken token)
    {
        var outcome = await ReplanAsync(token);
        await StartDueAsync(token);
        return outcome;
    }

    private async Task<ReplanOutcome> ReplanAsync(CancellationToken token)
    {
        var pinned = new HashSet<Guid>();
        long revision = 0;
        OptimizationRequest request = null!;
        OptimizationResult result = null!;
        Dictionary<Guid, PrintJob> current = [];
        var settled = false;
        for (var attempt = 0; attempt < 8 && !settled; attempt++)
        {
            (revision, request) = await snapshot.CaptureAsync(token, 7, new PlanningSnapshot.Replan(pinned, Worthwhile));
            if (request.Jobs.IsEmpty) return None("Nothing is waiting to be planned.");
            result = optimizer.Optimize(request, token);
            var ids = request.Jobs.Select(item => item.Id).ToList();
            current = await database.PrintJobs.AsNoTracking().Where(item => ids.Contains(item.Id)).ToDictionaryAsync(item => item.Id, token);

            // A job keeps its place when the new plan would make it later against its deadline, would not place it at all, or
            // would barely move it. Others are then planned around it, so repeat until nothing more is held.
            var hold = new HashSet<Guid>();
            foreach (var plan in result.Plans)
            {
                var job = current[plan.JobId];
                if (job.Status != PrintJobStatus.Scheduled) continue;
                if (plan.LatenessMinutes > Lateness(job, request.Jobs.Single(item => item.Id == plan.JobId).Deadline) + 1 ||
                    (job.PrinterId == plan.PrinterId && job.PlannedStart >= request.From &&
                        (plan.Start - job.PlannedStart!.Value).Duration() < Worthwhile))
                    hold.Add(plan.JobId);
            }

            foreach (var missing in result.Unresolved.Where(item => current[item.JobId].Status == PrintJobStatus.Scheduled))
                hold.Add(missing.JobId);
            if (hold.Count == 0) settled = true;
            else pinned.UnionWith(hold);
        }

        if (!settled) return None("The plan did not settle. It will try again.");
        var deadlines = request.Jobs.ToDictionary(item => item.Id, item => item.Deadline);
        var earlier = result.Plans.Where(plan => current[plan.JobId].Status == PrintJobStatus.Scheduled &&
            (current[plan.JobId].PlannedStart < request.From || plan.Start <= current[plan.JobId].PlannedStart!.Value - Worthwhile)).ToList();
        var later = result.Plans.Where(plan => current[plan.JobId].Status == PrintJobStatus.Scheduled && !earlier.Contains(plan) &&
            plan.Start > current[plan.JobId].PlannedStart!.Value).ToList();
        var fresh = result.Plans.Where(plan => current[plan.JobId].Status == PrintJobStatus.Queued).ToList();
        var fixedLate = result.Plans.Count(plan => current[plan.JobId].Status == PrintJobStatus.Scheduled &&
            Lateness(current[plan.JobId], deadlines[plan.JobId]) > 0 && plan.LatenessMinutes <= 0);
        if (earlier.Count + fresh.Count + fixedLate == 0) return None("Every job is already planned as early as it can be.");

        var changes = new List<ScheduleChange>();
        var now = clock.GetUtcNow();
        await using (var transaction = await database.BeginSchedulingWriteAsync(token))
        {
            if (revision != await SchedulingRevision.ReadAsync(database, token))
                return None("The schedule changed while planning. It will try again.");
            try
            {
                await jobs.ReleasePlanAsync(result.Plans.Where(plan => current[plan.JobId].Status == PrintJobStatus.Scheduled)
                    .Select(plan => plan.JobId).ToList(), token);
                var context = await SystemContextAsync(token);
                foreach (var plan in result.Plans.OrderBy(item => item.Start).ThenBy(item => item.JobId))
                {
                    var job = current[plan.JobId];
                    var response = await jobs.ScheduleAsync(plan.JobId, new PlanJobRequest(job.Version, Iso(plan.Start), plan.PrinterId,
                        plan.StationId, plan.SetupStaffId, plan.UnloadStaffId, plan.PostProcessStaffId,
                        new JobEstimates(plan.SetupMinutes, plan.PrintMinutes, plan.UnloadMinutes, plan.PostProcessMinutes),
                        Iso(plan.UnloadStart), Iso(plan.PostProcessStart)), job.Status == PrintJobStatus.Scheduled, context, token);
                    if (response is not IStatusCodeHttpResult { StatusCode: 200 })
                    {
                        database.ChangeTracker.Clear();
                        return None("A booking changed while planning. It will try again.");
                    }

                    changes.Add(new ScheduleChange
                    {
                        Id = Guid.NewGuid(),
                        PrintJobId = plan.JobId,
                        At = now,
                        FromStart = job.PlannedStart,
                        ToStart = plan.Start,
                        PrinterId = plan.PrinterId,
                        Reason = ReasonFor(job, plan, request.From)
                    });
                }

                database.ScheduleChanges.AddRange(changes);
                await database.SaveChangesAsync(token);
                await transaction.CommitAsync(token);
            }
            catch (Exception error) when (error is DbUpdateConcurrencyException ||
                (error is DbUpdateException update && ProductionJobs.IsReservationConflict(update)))
            {
                database.ChangeTracker.Clear();
                return None("A booking changed while planning. It will try again.");
            }
        }

        foreach (var change in changes.Where(item => item.FromStart is not null &&
            (item.ToStart - item.FromStart.Value).Duration() >= Worthwhile))
            await notifier.ScheduleMovedAsync(change.PrintJobId,
                $"{change.Reason}: now {Clock(change.ToStart, request.Zone)}, was {Clock(change.FromStart!.Value, request.Zone)}.", token);

        var message = $"Moved {earlier.Count} earlier, {later.Count} later (still on time), " +
            $"{fresh.Count} newly scheduled, {fixedLate} no longer late.";
        return new ReplanOutcome(true, message, earlier.Count, later.Count, fresh.Count, fixedLate);
    }

    /// <summary>The demo can begin prints by itself; this starts any whose time has come and whose people and printer are free.</summary>
    private async Task StartDueAsync(CancellationToken token)
    {
        if (!configuration.GetValue<bool>("Production:AutoStartNextPrint")) return;
        var due = clock.GetUtcNow().AddMinutes(5);
        var waiting = await database.PrintJobs.AsNoTracking().Where(item => item.Status == PrintJobStatus.Scheduled &&
            item.PlannedStart <= due).OrderBy(item => item.PlannedStart).Select(item => item.Id).ToListAsync(token);
        if (waiting.Count == 0) return;
        var context = await SystemContextAsync(token);
        foreach (var id in waiting)
        {
            try
            {
                var job = await database.PrintJobs.SingleAsync(item => item.Id == id, token);
                await jobs.AutoStartAsync(job, due, context, token);
            }
            catch (DbUpdateException error) when (ProductionJobs.IsReservationConflict(error))
            {
                database.ChangeTracker.Clear();
            }
            catch (DbUpdateConcurrencyException)
            {
                database.ChangeTracker.Clear();
            }
        }
    }

    private static double Lateness(PrintJob job, DateTimeOffset? deadline)
        => deadline is DateTimeOffset due && job.PredictedReadyAt is DateTimeOffset ready ? Math.Max(0, (ready - due).TotalMinutes) : 0;

    private static string ReasonFor(PrintJob job, RecommendedJob plan, DateTimeOffset from)
    {
        if (job.Status == PrintJobStatus.Queued) return "Scheduled";
        if (job.PlannedStart < from) return "Was late, planned again";
        return plan.Start < job.PlannedStart ? "Moved up" : "Moved later for a case due sooner, still on time";
    }

    private async Task<HttpContext> SystemContextAsync(CancellationToken token)
    {
        var admin = (await notifier.InRolesAsync(token, StaffRoles.Administrator)).FirstOrDefault();
        var staff = await database.Staff.AsNoTracking().Where(item => item.Active)
            .OrderBy(item => item.Id == admin ? 0 : 1).ThenBy(item => item.Name).FirstAsync(token);
        var context = new DefaultHttpContext();
        context.Features.Set(staff);
        return context;
    }

    private static ReplanOutcome None(string message) => new(false, message, 0, 0, 0, 0);

    private static string Iso(DateTimeOffset instant) => instant.ToString("O", CultureInfo.InvariantCulture);

    private static string Clock(DateTimeOffset instant, TimeZoneInfo zone)
        => TimeZoneInfo.ConvertTime(instant, zone).ToString("ddd h:mm tt", CultureInfo.InvariantCulture);
}

internal static class ScheduleFlowEndpoints
{
    public static void MapScheduleFlowEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/production/replan", async (ScheduleFlow flow, CancellationToken token) =>
            Results.Ok(await flow.RunAsync(token))).RequireAuthorization("ManageAppointments");
    }
}
