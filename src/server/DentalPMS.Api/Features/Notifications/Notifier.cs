using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Notifications;

/// <summary>One in-app notification for one staff member.</summary>
public sealed class StaffNotification
{
    public Guid Id { get; init; }
    public Guid RecipientId { get; init; }
    public required string Kind { get; init; }
    public required string Title { get; init; }
    public required string Body { get; init; }
    public string? Link { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? ReadAt { get; set; }
}

/// <summary>
/// What happened. Title and Body are for staff inside the app and may name the patient.
/// External is the only text an outside channel may carry: it never has a patient name or id.
/// </summary>
internal sealed record Notice(string Kind, string Title, string Body, string? Link, string External);

internal interface INotificationChannel
{
    Task SendAsync(Notice notice, CancellationToken token);
}

/// <summary>
/// Writes notifications and forwards the safe text to any configured outside channel. Publishing never
/// stops the action that caused it: a failure is logged and the work carries on.
/// </summary>
internal sealed class Notifier(PmsDbContext database, TimeProvider clock, IEnumerable<INotificationChannel> channels,
    ILogger<Notifier> log, Agents.AgentSignal? agents = null)
{
    public async Task<IReadOnlyList<Guid>> InRolesAsync(CancellationToken token, params string[] roles) =>
        await (from staff in database.Staff.AsNoTracking()
               join link in database.UserRoles on staff.IdentityUserId equals link.UserId
               join role in database.Roles on link.RoleId equals role.Id
               where staff.Active && roles.Contains(role.Name!)
               select staff.Id).Distinct().ToListAsync(token);

    private sealed record JobInfo(string Appliance, string Patient, Guid ItemId, string Printer, Guid? Setup, Guid? Unload);

    private async Task<JobInfo?> DescribeAsync(Guid jobId, CancellationToken token)
    {
        var row = await (from job in database.PrintJobs.AsNoTracking()
                         join requirement in database.FabricationRequirements on job.FabricationRequirementId equals requirement.Id
                         join item in database.TreatmentItems on requirement.TreatmentItemId equals item.Id
                         join plan in database.TreatmentPlans on item.PlanId equals plan.Id
                         join patient in database.Patients on plan.PatientId equals patient.Id
                         where job.Id == jobId
                         select new
                         {
                             item.Id,
                             item.ProcedureName,
                             job.PrinterId,
                             Patient = patient.FirstName + " " + patient.LastName
                         }).SingleOrDefaultAsync(token);
        if (row is null) return null;
        var printer = await database.Printers.AsNoTracking().Where(item => item.Id == row.PrinterId)
            .Select(item => item.Name).SingleOrDefaultAsync(token) ?? "the printer";
        var tasks = await database.ProductionTasks.AsNoTracking().Where(item => item.PrintJobId == jobId).ToListAsync(token);
        Guid? Owner(ProductionTaskType type) => tasks.Where(item => item.Type == type).Select(item => (Guid?)item.StaffId).FirstOrDefault();
        return new JobInfo(row.ProcedureName, row.Patient, row.Id, printer, Owner(ProductionTaskType.Setup), Owner(ProductionTaskType.Unload));
    }

    private static string Case(Guid itemId) => $"/production?case={itemId}";

    private static IEnumerable<Guid> Some(params Guid?[] ids) => ids.Where(id => id.HasValue).Select(id => id!.Value);

    /// <summary>A print is done: whoever clears the printer, and the front desk, should know.</summary>
    public async Task PrintFinishedAsync(Guid jobId, CancellationToken token)
    {
        if (await DescribeAsync(jobId, token) is not { } info) return;
        await PublishAsync(new Notice("PrintFinished", "Print finished",
            $"{info.Appliance} for {info.Patient} is done on {info.Printer}. Clear the printer.", Case(info.ItemId),
            $"{info.Appliance} finished on {info.Printer}, ready to unload."),
            Some(info.Unload).Concat(await InRolesAsync(token, StaffRoles.FrontDesk)), token);
    }

    public async Task PrintFailedAsync(Guid jobId, string reason, CancellationToken token)
    {
        // The disruption agent drafts a recovery plan for it.
        agents?.Wake();
        if (await DescribeAsync(jobId, token) is not { } info) return;
        await PublishAsync(new Notice("PrintFailed", "Print failed",
            $"{info.Appliance} for {info.Patient} failed on {info.Printer}: {reason}", Case(info.ItemId),
            $"{info.Appliance} failed on {info.Printer}. Needs attention."),
            Some(info.Setup, info.Unload).Concat(await InRolesAsync(token, StaffRoles.Administrator)), token);
    }

    public async Task ReadyForFittingAsync(Guid jobId, CancellationToken token)
    {
        if (await DescribeAsync(jobId, token) is not { } info) return;
        await PublishAsync(new Notice("ReadyForFitting", "Ready for fitting",
            $"{info.Appliance} for {info.Patient} is finished and ready for fitting.", Case(info.ItemId),
            $"{info.Appliance} is ready for fitting."),
            await InRolesAsync(token, StaffRoles.FrontDesk), token);
    }

    /// <summary>The printer was cleared and the next job still needs someone to set it up.</summary>
    public async Task PrinterFreeAsync(Guid nextJobId, CancellationToken token)
    {
        if (await DescribeAsync(nextJobId, token) is not { } info) return;
        await PublishAsync(new Notice("PrinterFree", "Printer free",
            $"{info.Printer} is free. Set up {info.Appliance} for {info.Patient}.", Case(info.ItemId),
            $"{info.Printer} is free. Set up the next print."), Some(info.Setup), token);
    }

    /// <summary>The automatic planner moved this job. The person who sets it up should know the new time.</summary>
    public async Task ScheduleMovedAsync(Guid jobId, string detail, CancellationToken token)
    {
        if (await DescribeAsync(jobId, token) is not { } info) return;
        await PublishAsync(new Notice("ScheduleMoved", "Schedule changed",
            $"{info.Appliance} for {info.Patient}: {detail}", Case(info.ItemId), "A production time changed."),
            Some(info.Setup), token);
    }

    /// <summary>The simulated design tool finished. Clinicians review it.</summary>
    public async Task DesignReadyAsync(Guid requirementId, CancellationToken token)
    {
        var row = await (from requirement in database.FabricationRequirements.AsNoTracking()
                         join item in database.TreatmentItems on requirement.TreatmentItemId equals item.Id
                         join plan in database.TreatmentPlans on item.PlanId equals plan.Id
                         join patient in database.Patients on plan.PatientId equals patient.Id
                         where requirement.Id == requirementId
                         select new { item.Id, item.ProcedureName, Patient = patient.FirstName + " " + patient.LastName }).SingleOrDefaultAsync(token);
        if (row is null) return;
        await PublishAsync(new Notice("DesignReady", "Design ready for review",
            $"The simulated design for {row.ProcedureName} for {row.Patient} is ready to approve.", Case(row.Id),
            "A design is ready for review."),
            await InRolesAsync(token, StaffRoles.ClinicalProvider, StaffRoles.Administrator), token);
    }

    public async Task AdminAlertAsync(string kind, string title, string body, CancellationToken token) =>
        await PublishAsync(new Notice(kind, title, body, "/production", body),
            await InRolesAsync(token, StaffRoles.Administrator), token);

    public async Task PublishAsync(Notice notice, IEnumerable<Guid> recipients, CancellationToken token)
    {
        try
        {
            var ids = recipients.Distinct().ToArray();
            if (ids.Length == 0) return;
            var now = clock.GetUtcNow();
            var open = await database.Notifications.AsNoTracking()
                .Where(item => item.ReadAt == null && item.Kind == notice.Kind && item.Body == notice.Body && ids.Contains(item.RecipientId))
                .Select(item => item.RecipientId).ToListAsync(token);
            var fresh = ids.Except(open).ToArray();
            if (fresh.Length == 0) return;

            foreach (var id in fresh)
                database.Notifications.Add(new StaffNotification
                {
                    Id = Guid.NewGuid(),
                    RecipientId = id,
                    Kind = notice.Kind,
                    Title = notice.Title,
                    Body = notice.Body,
                    Link = notice.Link,
                    CreatedAt = now
                });
            await database.SaveChangesAsync(token);
            foreach (var channel in channels)
            {
                try
                {
                    await channel.SendAsync(notice, token);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    log.LogWarning(error, "A notification channel failed.");
                }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.LogWarning(error, "Could not publish a notification.");
            foreach (var entry in database.ChangeTracker.Entries<StaffNotification>().Where(item => item.State == EntityState.Added).ToList())
                entry.State = EntityState.Detached;
        }
    }
}

internal static class NotificationEndpoints
{
    internal static void MapNotificationEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/notifications").RequireAuthorization();
        group.MapGet("", async (PmsDbContext database, HttpContext context, CancellationToken token) =>
        {
            var me = ApiProblem.ActorId(context);
            var rows = await database.Notifications.AsNoTracking().Where(item => item.RecipientId == me)
                .OrderByDescending(item => item.CreatedAt).Take(40).ToListAsync(token);
            var unread = await database.Notifications.CountAsync(item => item.RecipientId == me && item.ReadAt == null, token);
            return Results.Ok(new
            {
                unread,
                items = rows.Select(item => new { item.Id, item.Kind, item.Title, item.Body, item.Link, item.CreatedAt, read = item.ReadAt != null })
            });
        });
        group.MapPost("/{id:guid}/read", async (Guid id, PmsDbContext database, TimeProvider clock, HttpContext context, CancellationToken token) =>
        {
            var me = ApiProblem.ActorId(context);
            var item = await database.Notifications.SingleOrDefaultAsync(row => row.Id == id && row.RecipientId == me, token);
            if (item is null) return Results.NotFound();
            item.ReadAt ??= clock.GetUtcNow();
            await database.SaveChangesAsync(token);
            return Results.NoContent();
        });
        group.MapPost("/read-all", async (PmsDbContext database, TimeProvider clock, HttpContext context, CancellationToken token) =>
        {
            var me = ApiProblem.ActorId(context);
            var now = clock.GetUtcNow();
            foreach (var item in await database.Notifications.Where(row => row.RecipientId == me && row.ReadAt == null).ToListAsync(token))
                item.ReadAt = now;
            await database.SaveChangesAsync(token);
            return Results.NoContent();
        });
    }
}

internal static class NotificationMapping
{
    public static void MapNotifications(this ModelBuilder builder) => builder.Entity<StaffNotification>(entity =>
    {
        entity.ToTable("staff_notification");
        entity.Property(item => item.Id).HasColumnName("id").ValueGeneratedNever();
        entity.Property(item => item.RecipientId).HasColumnName("recipient_id");
        entity.Property(item => item.Kind).HasColumnName("kind").HasMaxLength(40);
        entity.Property(item => item.Title).HasColumnName("title").HasMaxLength(160);
        entity.Property(item => item.Body).HasColumnName("body").HasMaxLength(400);
        entity.Property(item => item.Link).HasColumnName("link").HasMaxLength(200);
        entity.Property(item => item.CreatedAt).HasColumnName("created_at");
        entity.Property(item => item.ReadAt).HasColumnName("read_at");
        entity.HasIndex(item => new { item.RecipientId, item.CreatedAt });
        entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.RecipientId).OnDelete(DeleteBehavior.Cascade);
    });
}
