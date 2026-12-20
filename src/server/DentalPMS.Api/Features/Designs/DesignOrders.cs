using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Designs;

/// <summary>Where a restoration is designed. All three are simulated: nothing is really designed.</summary>
public enum DesignService
{
    AiStudio,
    SprintRayAi,
    SignatureDesign
}

public enum RevisionStatus
{
    Designing,
    Ready,
    Approved,
    ChangesRequested,
    Replaced
}

/// <summary>One attempt at a design for a print. The approval belongs to one revision, never to the case as a whole.</summary>
public sealed class DesignRevision
{
    public Guid Id { get; init; }
    public Guid RequirementId { get; init; }
    public int Number { get; init; }
    public DesignService Service { get; init; }
    public string? Instructions { get; init; }
    /// <summary>What the clinician asked to change on the previous revision.</summary>
    public string? ChangeRequest { get; init; }
    public RevisionStatus Status { get; set; }
    public Guid? OrderedById { get; init; }
    public DateTimeOffset OrderedAt { get; init; }
    public DateTimeOffset? ReadyAt { get; set; }
    public string? Summary { get; set; }
    public decimal Fee { get; init; }
    public Guid? DecidedById { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
}

public sealed record DesignServiceInfo(DesignService Service, string Name, string Where, double Minutes, decimal Fee, string Turnaround);

public sealed record RevisionResponse(Guid Id, int Number, DesignService Service, string ServiceName, string? Instructions,
    string? ChangeRequest, RevisionStatus Status, string? OrderedBy, DateTimeOffset OrderedAt, DateTimeOffset? ReadyAt, string? Summary,
    decimal Fee, string? DecidedBy, DateTimeOffset? DecidedAt);

public sealed record DesignCaseResponse(Guid RequirementId, Guid Version, string Design, bool CanOrder, string? CannotOrderReason,
    bool CanDecide, IReadOnlyList<DesignServiceInfo> Services, IReadOnlyList<RevisionResponse> Revisions);

public sealed record OrderDesignRequest(Guid Version, DesignService Service, string? Instructions);

public static class DesignServices
{
    /// <summary>Simulated turnaround (in simulated minutes) and fee per unit. Illustrative figures, not SprintRay prices.</summary>
    public static readonly IReadOnlyList<DesignServiceInfo> All =
    [
        new(DesignService.AiStudio, "AI Studio", "In the office", 6, 0m, "About 5 minutes"),
        new(DesignService.SprintRayAi, "SprintRay AI", "SprintRay cloud", 10, 15m, "About 10 minutes"),
        new(DesignService.SignatureDesign, "Signature Design", "SprintRay designers", 90, 45m, "Same day")
    ];

    public static DesignServiceInfo Of(DesignService service) => All.Single(item => item.Service == service);

    /// <summary>A believable, made-up description of the finished design, different for each revision.</summary>
    public static string Describe(string procedure, int? tooth, DesignRevision revision)
    {
        var thickness = 1.0 + revision.Number % 3 * 0.1;
        var contact = revision.Number % 2 == 0 ? "0.05" : "0.08";
        var what = tooth is int number ? $"{procedure} #{number}" : procedure;
        var changes = revision.ChangeRequest is null ? "" : $" Changed as asked: {revision.ChangeRequest.TrimEnd('.')}.";
        return $"{what}: margin traced, 2 contacts at {contact} mm, minimum thickness {thickness:0.0} mm, occlusion checked.{changes}";
    }
}

internal static class DesignOrderEndpoints
{
    private static readonly PrintJobStatus[] Started =
        [PrintJobStatus.Setup, PrintJobStatus.Printing, PrintJobStatus.AwaitingUnload, PrintJobStatus.PostProcessing, PrintJobStatus.Ready];

    public static void MapDesignOrders(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("").RequireAuthorization("ManageAppointments").WithTags("Design orders");
        group.MapGet("/requirements/{id:guid}/designs", GetAsync);
        group.MapPost("/requirements/{id:guid}/designs", OrderAsync);
    }

    private static async Task<IResult> GetAsync(Guid id, HttpContext context, PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var requirement = await database.FabricationRequirements.FindAsync([id], token);
        if (requirement is null || requirement.Design == DesignStatus.None) return Results.NotFound();
        if (await EnsureFirstAsync(database, requirement, token)) await database.SaveChangesAsync(token);
        return Results.Ok(await ProjectAsync(database, requirement, context, token));
    }

    /// <summary>
    /// Orders a new design: the first, a different service, or a change after approval. Whatever came before is replaced,
    /// and an approval is withdrawn, because the clinician hasn't seen the new design.
    /// </summary>
    private static async Task<IResult> OrderAsync(Guid id, OrderDesignRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token)
    {
        if (!Enum.IsDefined(request.Service)) return ApiProblem.Invalid(context, "Choose a design service.");
        if (request.Instructions is { Length: > 500 }) return ApiProblem.Invalid(context, "Keep instructions under 500 characters.");
        var requirement = await database.FabricationRequirements.FindAsync([id], token);
        if (requirement is null || requirement.Design == DesignStatus.None) return Results.NotFound();
        if (requirement.Version != request.Version) return ApiProblem.Stale(context);
        if (await BlockedAsync(database, requirement, token) is string reason) return ProductionJobs.Conflict(context, reason);

        await EnsureFirstAsync(database, requirement, token);
        var now = clock.GetUtcNow();
        var actor = ApiProblem.ActorId(context);
        var revisions = await database.DesignRevisions.Where(item => item.RequirementId == id).ToListAsync(token);
        revisions.AddRange(database.DesignRevisions.Local.Where(item => item.RequirementId == id && !revisions.Contains(item)));
        foreach (var old in revisions.Where(item => item.Status is RevisionStatus.Designing or RevisionStatus.Ready or RevisionStatus.Approved))
        {
            old.Status = RevisionStatus.Replaced;
        }

        database.DesignRevisions.Add(NewRevision(requirement.Id, revisions.Count == 0 ? 1 : revisions.Max(item => item.Number) + 1,
            request.Service, Clean(request.Instructions), null, actor, now));
        Restart(requirement, actor, now);
        await database.SaveChangesAsync(token);
        return Results.Ok(await ProjectAsync(database, requirement, context, token));
    }

    /// <summary>Approves or sends back the design the clinician is looking at. Called by the existing design decision endpoint.</summary>
    internal static async Task<IResult?> DecideAsync(FabricationRequirement requirement, bool approve, int? revisionNumber, string? changes,
        PmsDbContext database, Guid actor, DateTimeOffset now, HttpContext context, CancellationToken token)
    {
        await EnsureFirstAsync(database, requirement, token);
        var latest = database.DesignRevisions.Local.Where(item => item.RequirementId == requirement.Id).MaxBy(item => item.Number)
                     ?? await database.DesignRevisions.Where(item => item.RequirementId == requirement.Id).OrderByDescending(item => item.Number)
                         .FirstAsync(token);
        if (revisionNumber is int seen && seen != latest.Number)
            return ProductionJobs.Conflict(context, $"Revision {latest.Number} has replaced the one you reviewed. Look at it before deciding.");

        latest.DecidedById = actor;
        latest.DecidedAt = now;
        if (approve)
        {
            latest.Status = RevisionStatus.Approved;
            return null;
        }

        latest.Status = RevisionStatus.ChangesRequested;
        database.DesignRevisions.Add(NewRevision(requirement.Id, latest.Number + 1, latest.Service, latest.Instructions,
            Clean(changes) ?? "Changes requested without a note.", actor, now));
        return null;
    }

    /// <summary>The simulated design services: a revision is ready once its service's turnaround has passed.</summary>
    internal static async Task<List<Guid>> AdvanceAsync(PmsDbContext database, DateTimeOffset now, double speed, bool force, CancellationToken token)
    {
        var ready = new List<Guid>();
        var due = await database.FabricationRequirements.Where(item => item.Design == DesignStatus.Designing).ToListAsync(token);
        foreach (var requirement in due)
        {
            await EnsureFirstAsync(database, requirement, token);
            var revision = database.DesignRevisions.Local.Where(item => item.RequirementId == requirement.Id).MaxBy(item => item.Number)
                           ?? await database.DesignRevisions.Where(item => item.RequirementId == requirement.Id)
                               .OrderByDescending(item => item.Number).FirstAsync(token);
            var minutes = (now - revision.OrderedAt).TotalMinutes * speed;
            if (!force && minutes < DesignServices.Of(revision.Service).Minutes) continue;

            var item = await database.TreatmentItems.AsNoTracking().Where(row => row.Id == requirement.TreatmentItemId)
                .Select(row => new { row.ProcedureName, row.ToothNumber }).SingleAsync(token);
            revision.Status = RevisionStatus.Ready;
            revision.ReadyAt = now;
            revision.Summary = DesignServices.Describe(item.ProcedureName, item.ToothNumber, revision);
            requirement.Design = DesignStatus.Review;
            requirement.MarkChanged(null, now);
            ready.Add(requirement.Id);
        }

        return ready;
    }

    /// <summary>Cases designed before revisions existed get a first revision that matches their current state.</summary>
    internal static async Task<bool> EnsureFirstAsync(PmsDbContext database, FabricationRequirement requirement, CancellationToken token)
    {
        if (requirement.Design == DesignStatus.None) return false;
        if (database.DesignRevisions.Local.Any(item => item.RequirementId == requirement.Id)) return false;
        if (await database.DesignRevisions.AnyAsync(item => item.RequirementId == requirement.Id, token)) return false;
        var started = requirement.DesignStartedAt ?? requirement.CreatedAt;
        var revision = NewRevision(requirement.Id, 1, DesignService.AiStudio, null, null, requirement.CreatedById, started);
        revision.Status = requirement.Design switch
        {
            DesignStatus.Review => RevisionStatus.Ready,
            DesignStatus.Approved => RevisionStatus.Approved,
            _ => RevisionStatus.Designing
        };
        if (revision.Status != RevisionStatus.Designing)
        {
            var item = await database.TreatmentItems.AsNoTracking().Where(row => row.Id == requirement.TreatmentItemId)
                .Select(row => new { row.ProcedureName, row.ToothNumber }).SingleAsync(token);
            revision.ReadyAt = started;
            revision.Summary = DesignServices.Describe(item.ProcedureName, item.ToothNumber, revision);
        }

        if (revision.Status == RevisionStatus.Approved)
        {
            revision.DecidedById = requirement.DesignApprovedById;
            revision.DecidedAt = requirement.DesignApprovedAt;
        }

        database.DesignRevisions.Add(revision);
        return true;
    }

    internal static DesignRevision NewRevision(Guid requirementId, int number, DesignService service, string? instructions, string? changes,
        Guid? actor, DateTimeOffset now) => new()
        {
            Id = Guid.NewGuid(),
            RequirementId = requirementId,
            Number = number,
            Service = service,
            Instructions = instructions,
            ChangeRequest = changes,
            Status = RevisionStatus.Designing,
            OrderedById = actor,
            OrderedAt = now,
            Fee = DesignServices.Of(service).Fee
        };

    private static void Restart(FabricationRequirement requirement, Guid actor, DateTimeOffset now)
    {
        requirement.Design = DesignStatus.Designing;
        requirement.DesignStartedAt = now;
        requirement.DesignApprovedAt = null;
        requirement.DesignApprovedById = null;
        requirement.MarkChanged(actor, now);
    }

    private static async Task<string?> BlockedAsync(PmsDbContext database, FabricationRequirement requirement, CancellationToken token)
    {
        var started = await database.PrintJobs.AnyAsync(job => job.FabricationRequirementId == requirement.Id && Started.Contains(job.Status), token);
        return started ? "Printing has already started on the approved design. Start a reprint to use a new design." : null;
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static async Task<DesignCaseResponse> ProjectAsync(PmsDbContext database, FabricationRequirement requirement, HttpContext context,
        CancellationToken token)
    {
        var revisions = await (from revision in database.DesignRevisions.AsNoTracking()
                               where revision.RequirementId == requirement.Id
                               join orderedBy in database.Staff on revision.OrderedById equals orderedBy.Id into ordered
                               from orderedBy in ordered.DefaultIfEmpty()
                               join decidedBy in database.Staff on revision.DecidedById equals decidedBy.Id into decided
                               from decidedBy in decided.DefaultIfEmpty()
                               orderby revision.Number descending
                               select new { revision, OrderedBy = orderedBy == null ? null : orderedBy.Name, DecidedBy = decidedBy == null ? null : decidedBy.Name })
            .ToListAsync(token);
        var blocked = await BlockedAsync(database, requirement, token);
        var canDecide = StaffRoles.IsTreating(context.User) || context.User.IsInRole(StaffRoles.Administrator);
        return new DesignCaseResponse(requirement.Id, requirement.Version, requirement.Design.ToString(), blocked is null, blocked, canDecide,
            DesignServices.All,
            revisions.Select(row => new RevisionResponse(row.revision.Id, row.revision.Number, row.revision.Service,
                DesignServices.Of(row.revision.Service).Name, row.revision.Instructions, row.revision.ChangeRequest, row.revision.Status,
                row.OrderedBy, row.revision.OrderedAt, row.revision.ReadyAt, row.revision.Summary, row.revision.Fee, row.DecidedBy,
                row.revision.DecidedAt)).ToList());
    }
}

internal static class DesignMapping
{
    public static void MapDesigns(this ModelBuilder builder)
    {
        builder.Entity<DesignRevision>(entity =>
        {
            entity.ToTable("design_revision");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.RequirementId).HasColumnName("requirement_id");
            entity.Property(item => item.Number).HasColumnName("number");
            entity.HasIndex(item => new { item.RequirementId, item.Number }).IsUnique();
            entity.Property(item => item.Service).HasColumnName("service").HasConversion<string>().HasMaxLength(24);
            entity.Property(item => item.Instructions).HasColumnName("instructions").HasMaxLength(500);
            entity.Property(item => item.ChangeRequest).HasColumnName("change_request").HasMaxLength(500);
            entity.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.OrderedById).HasColumnName("ordered_by_id");
            entity.Property(item => item.OrderedAt).HasColumnName("ordered_at");
            entity.Property(item => item.ReadyAt).HasColumnName("ready_at");
            entity.Property(item => item.Summary).HasColumnName("summary").HasMaxLength(600);
            entity.Property(item => item.Fee).HasColumnName("fee").HasPrecision(10, 2);
            entity.Property(item => item.DecidedById).HasColumnName("decided_by_id");
            entity.Property(item => item.DecidedAt).HasColumnName("decided_at");
            entity.HasOne<FabricationRequirement>().WithMany().HasForeignKey(item => item.RequirementId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
