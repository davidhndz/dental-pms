using DentalPMS.Api.Features.Auth;
using Microsoft.AspNetCore.Identity;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Manufacturing;

internal static class ProductionEndpoints
{
    internal static void MapProductionEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/production").RequireAuthorization("ManageAppointments");
        group.AddEndpointFilter(async (invocation, next) =>
        {
            try { return await next(invocation); }
            catch (DbUpdateException error) when (ProductionJobs.IsReservationConflict(error))
            {
                return ProductionJobs.Conflict(invocation.HttpContext, "A production resource or printer is already occupied.");
            }
        });
        group.MapGet("/setup", GetSetupAsync);
        group.MapPost("/printers", SavePrinterAsync).RequireAuthorization("ManagePractice");
        group.MapPut("/printers/{id:guid}", SavePrinterAsync).RequireAuthorization("ManagePractice");
        group.MapPost("/printers/{id:guid}/remove", RemovePrinterAsync).RequireAuthorization("ManagePractice");
        group.MapPost("/stations", SaveStationAsync).RequireAuthorization("ManagePractice");
        group.MapPut("/stations/{id:guid}", SaveStationAsync).RequireAuthorization("ManagePractice");
        group.MapPut("/staff/{id:guid}/qualifications", SaveQualificationsAsync).RequireAuthorization("ManagePractice");
        group.MapPut("/resources/{id:guid}/hours", SaveHoursAsync).RequireAuthorization("ManagePractice");
        group.MapPost("/resources/{id:guid}/unavailable", BlockResourceAsync).RequireAuthorization("ManagePractice");
        group.MapGet("/links", GetLinksAsync);
        group.MapGet("/requirements", GetRequirementsAsync);
        group.MapPost("/requirements", SaveRequirementAsync);
        group.MapPut("/requirements/{id:guid}", SaveRequirementAsync);
        group.MapPost("/requirements/{id:guid}/confirm-input", ConfirmInputAsync);
        group.MapPost("/requirements/{id:guid}/design", DecideDesignAsync);
        group.MapGet("/jobs", GetJobsAsync);
        group.MapGet("/timeline", ProductionTimeline.GetAsync);
        group.MapGet("/board", ProductionBoard.GetAsync);
        group.MapPost("/jobs", QueueJobAsync);
        group.MapPut("/jobs/{id:guid}/estimates", ChangeEstimatesAsync);
        group.MapPost("/jobs/{id:guid}/schedule", (Guid id, PlanJobRequest request, ProductionJobs jobs, HttpContext context,
            CancellationToken token) => jobs.ScheduleAsync(id, request, false, context, token));
        group.MapPost("/jobs/{id:guid}/reschedule", (Guid id, PlanJobRequest request, ProductionJobs jobs, HttpContext context,
            CancellationToken token) => jobs.ScheduleAsync(id, request, true, context, token));
        group.MapPost("/jobs/{id:guid}/{action}", (Guid id, string action, JobActionRequest request, ProductionJobs jobs,
            HttpContext context, CancellationToken token) => jobs.ActAsync(id, action, request, context, token));
    }

    private static async Task<IResult> GetSetupAsync(PmsDbContext database, CancellationToken token)
    {
        var printers = await database.Printers.Where(item => item.RemovedAt == null).OrderBy(item => item.Name).ToListAsync(token);
        var stations = await database.PostProcessingStations.OrderBy(item => item.Name).ToListAsync(token);
        var staff = await database.Staff.Where(item => item.Active).OrderBy(item => item.Name)
            .Select(item => new { item.Id, item.Name, item.ResourceId }).ToListAsync(token);
        var ids = printers.Select(item => item.ResourceId).Concat(stations.Select(item => item.ResourceId))
            .Concat(staff.Select(item => item.ResourceId)).ToArray();
        var hours = await database.ResourceAvailability.Where(item => ids.Contains(item.ResourceId))
            .OrderBy(item => item.DayOfWeek).ThenBy(item => item.LocalStart).ToListAsync(token);
        var unavailable = await database.ResourceUnavailability.Where(item => ids.Contains(item.ResourceId))
            .OrderBy(item => item.StartAt).ToListAsync(token);
        return Results.Ok(new
        {
            printers,
            stations,
            staff,
            hours,
            unavailable,
            qualifications = await database.StaffQualifications.ToListAsync(token),
            timezone = await database.Practice.Select(item => item.Timezone).SingleAsync(token)
        });
    }

    private static async Task<IResult> SavePrinterAsync(
        Guid? id, EquipmentRequest request, PmsDbContext database, ResourceRegistry registry, HttpContext context, CancellationToken token)
    {
        var name = request.Name?.Trim();
        var tags = NormalizeTags(request.Tags);
        if (string.IsNullOrEmpty(name) || name.Length > 120 || tags is null)
            return ApiProblem.Invalid(context, "Enter a printer name and valid compatibility tags.");

        await using var transaction = await database.BeginSchedulingWriteAsync(token);
        Printer printer;
        if (id is Guid printerId)
        {
            var current = await database.Printers.FindAsync([printerId], token);
            if (current is null) return Results.NotFound();
            printer = current;
            await registry.LockAsync(printer.ResourceId, token);
            await database.Entry(printer).ReloadAsync(token);
            var resource = await database.Resources.SingleAsync(item => item.Id == printer.ResourceId, token);
            resource.Active = request.Active;
        }
        else
        {
            var resource = registry.Create("Printer", request.Active);
            printer = new Printer { Id = Guid.NewGuid(), Name = name, ResourceId = resource.Id };
            database.Printers.Add(printer);
        }

        printer.Name = name;
        printer.Active = request.Active;
        printer.CompatibilityTags = tags;
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Results.Ok(printer);
    }

    /// <summary>
    /// Removes a printer after the administrator re-enters their password. A printer with scheduled or running work
    /// is refused. One that never printed anything is deleted; one with history is retired and hidden, so past jobs
    /// keep their record of where they ran.
    /// </summary>
    private static async Task<IResult> RemovePrinterAsync(Guid id, RemovePrinterRequest request, PmsDbContext database,
        ResourceRegistry registry, UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn,
        HttpContext context, TimeProvider clock, CancellationToken token)
    {
        var user = await users.GetUserAsync(context.User);
        if (user is null || string.IsNullOrEmpty(request.Password) || request.Password.Length > 256 ||
            !(await signIn.CheckPasswordSignInAsync(user, request.Password,
                lockoutOnFailure: !DemoSeed.IsShared(context.RequestServices.GetRequiredService<IConfiguration>(), user.UserName))).Succeeded)
            return ApiProblem.Result(context, 403, "That password is not correct.", "PASSWORD_INCORRECT");

        await using var transaction = await database.BeginSchedulingWriteAsync(token);
        var printer = await database.Printers.SingleOrDefaultAsync(item => item.Id == id && item.RemovedAt == null, token);
        if (printer is null) return Results.NotFound();

        await registry.LockAsync(printer.ResourceId, token);
        var jobs = await database.PrintJobs.Where(item => item.PrinterId == id).ToListAsync(token);
        var unfinished = jobs.Count(item => item.Status is PrintJobStatus.Scheduled or PrintJobStatus.Setup or PrintJobStatus.Printing
            or PrintJobStatus.AwaitingUnload or PrintJobStatus.PostProcessing);
        if (unfinished > 0)
            return ProductionJobs.Conflict(context, $"{printer.Name} still has {unfinished} scheduled or running {(unfinished == 1 ? "job" : "jobs")}. Finish or reschedule them first.");
        if (jobs.Any(item => item.ActualSetupAt.HasValue && !item.ActualReleaseAt.HasValue))
            return ProductionJobs.Conflict(context, $"{printer.Name} still holds a part from a failed print. Confirm it has been physically cleared first.");

        var resource = await database.Resources.SingleAsync(item => item.Id == printer.ResourceId, token);
        if (jobs.Count == 0)
        {
            database.ResourceAvailability.RemoveRange(database.ResourceAvailability.Where(item => item.ResourceId == resource.Id));
            database.ResourceUnavailability.RemoveRange(database.ResourceUnavailability.Where(item => item.ResourceId == resource.Id));
            database.Reservations.RemoveRange(database.Reservations.Where(item => item.ResourceId == resource.Id));
            database.Printers.Remove(printer);
            await database.SaveChangesAsync(token);
            database.Resources.Remove(resource);
        }
        else
        {
            printer.Active = false;
            printer.RemovedAt = clock.GetUtcNow();
            resource.Active = false;
        }

        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Results.Ok(new { removed = true, keptHistory = jobs.Count > 0 });
    }

    private static async Task<IResult> SaveStationAsync(
        Guid? id, EquipmentRequest request, PmsDbContext database, ResourceRegistry registry, HttpContext context, CancellationToken token)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 120)
            return ApiProblem.Invalid(context, "Enter a station name of up to 120 characters.");

        await using var transaction = await database.BeginSchedulingWriteAsync(token);
        PostProcessingStation station;
        if (id is Guid stationId)
        {
            var current = await database.PostProcessingStations.FindAsync([stationId], token);
            if (current is null) return Results.NotFound();
            station = current;
            await registry.LockAsync(station.ResourceId, token);
            var resource = await database.Resources.SingleAsync(item => item.Id == station.ResourceId, token);
            resource.Active = request.Active;
        }
        else
        {
            var resource = registry.Create("PostProcessingStation", request.Active);
            station = new PostProcessingStation { Id = Guid.NewGuid(), Name = name, ResourceId = resource.Id };
            database.PostProcessingStations.Add(station);
        }

        station.Name = name;
        station.Active = request.Active;
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Results.Ok(station);
    }

    private static async Task<IResult> SaveQualificationsAsync(Guid id, QualificationRequest request,
        PmsDbContext database, ResourceRegistry registry, HttpContext context, CancellationToken token)
    {
        var tags = NormalizeTags(request.Tags);
        if (tags is null || !Enum.IsDefined(request.TaskType))
            return ApiProblem.Invalid(context, "Select a task and valid compatibility tags.");

        await using var transaction = await database.BeginSchedulingWriteAsync(token);
        var staff = await database.Staff.FindAsync([id], token);
        if (staff is null || !staff.Active) return Results.NotFound();
        await registry.LockAsync(staff.ResourceId, token);
        var current = await database.StaffQualifications.Where(item => item.StaffId == id &&
            item.TaskType == request.TaskType).ToListAsync(token);
        database.StaffQualifications.RemoveRange(current.Where(item => !tags.Contains(item.CompatibilityTag)));
        database.StaffQualifications.AddRange(tags.Except(current.Select(item => item.CompatibilityTag))
            .Select(tag => new StaffQualification { StaffId = id, TaskType = request.TaskType, CompatibilityTag = tag }));
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Results.Ok(new { saved = true });
    }

    private static async Task<IResult> SaveHoursAsync(Guid id, ProductionHoursRequest request, PmsDbContext database,
        ResourceRegistry registry, HttpContext context, CancellationToken token)
    {
        if (!Enum.IsDefined(request.Day) || request.Hours is null || request.Hours.Length > 12 ||
            request.Hours.Any(item => item.Start >= item.End))
            return ApiProblem.Invalid(context, "Enter ordered opening and closing times for the selected day.");

        await using var transaction = await database.BeginSchedulingWriteAsync(token);
        if (!await IsProductionResourceAsync(id, database, token)) return Results.NotFound();
        await registry.LockAsync(id, token);
        await database.ResourceAvailability.Where(item => item.ResourceId == id && item.DayOfWeek == request.Day)
            .ExecuteDeleteAsync(token);
        database.ResourceAvailability.AddRange(request.Hours.Select(item => new ResourceAvailability
        {
            Id = Guid.NewGuid(),
            ResourceId = id,
            DayOfWeek = request.Day,
            LocalStart = item.Start,
            LocalEnd = item.End
        }));
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Results.Ok(new { saved = true });
    }

    private static async Task<IResult> BlockResourceAsync(Guid id, BlockRequest request, PmsDbContext database,
        ResourceRegistry registry, HttpContext context, CancellationToken token)
    {
        var reason = request.Reason?.Trim();
        if (!ScheduleTime.TryInstant(request.Start, out var start) || !ScheduleTime.TryInstant(request.End, out var end) ||
            end <= start || string.IsNullOrEmpty(reason) || reason.Length > 200)
            return ApiProblem.Invalid(context, "Enter a valid interval with offsets and a reason of up to 200 characters.");

        await using var transaction = await database.BeginSchedulingWriteAsync(token);
        if (!await IsProductionResourceAsync(id, database, token)) return Results.NotFound();
        await registry.LockAsync(id, token);
        if (await database.Reservations.AnyAsync(item => item.ResourceId == id && item.ReleasedAt == null &&
            item.StartAt < end && item.EndAt > start, token))
            return ProductionJobs.Conflict(context, "Move existing bookings before blocking this interval.");

        var block = new ResourceUnavailability { Id = Guid.NewGuid(), ResourceId = id, StartAt = start, EndAt = end, Reason = reason };
        database.ResourceUnavailability.Add(block);
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Results.Ok(block);
    }

    private static Task<bool> IsProductionResourceAsync(Guid id, PmsDbContext database, CancellationToken token)
        => database.Resources.AnyAsync(item => item.Id == id &&
            (item.Type == "Printer" || item.Type == "PostProcessingStation" || item.Type == "Staff"), token);

    private static async Task<IResult> GetLinksAsync(PmsDbContext database, CancellationToken token, Guid? treatmentId = null)
    {
        if (treatmentId is Guid id)
        {
            var patient = await database.TreatmentItems.Where(item => item.Id == id)
                .Select(item => (Guid?)item.Plan.PatientId).SingleOrDefaultAsync(token);
            var visits = await database.Appointments.Where(item => item.PatientId == patient &&
                item.Status == AppointmentStatus.Scheduled).OrderBy(item => item.ScheduledStart)
                .Select(item => new { item.Id, item.ScheduledStart }).ToListAsync(token);
            return Results.Ok(visits);
        }

        return Results.Ok(await (from treatment in database.TreatmentItems
                                 join patient in database.Patients on treatment.Plan.PatientId equals patient.Id
                                 where patient.Active && (treatment.Status == TreatmentStatus.Accepted ||
                                     treatment.Status == TreatmentStatus.Scheduled)
                                 orderby patient.LastName, patient.FirstName, treatment.ProcedureName
                                 select new
                                 {
                                     treatment.Id,
                                     treatment.ProcedureName,
                                     treatment.ToothNumber,
                                     treatment.Plan.PatientId,
                                     PatientName = patient.FirstName + " " + patient.LastName
                                 }).ToListAsync(token));
    }

    private static async Task<IResult> GetRequirementsAsync(PmsDbContext database, CancellationToken token)
        => Results.Ok(await (from requirement in database.FabricationRequirements
                             join treatment in database.TreatmentItems on requirement.TreatmentItemId equals treatment.Id
                             join patient in database.Patients on treatment.Plan.PatientId equals patient.Id
                             orderby requirement.CreatedAt descending
                             select new
                             {
                                 requirement,
                                 treatment.ProcedureName,
                                 treatment.ToothNumber,
                                 treatment.Plan.PatientId,
                                 PatientName = patient.FirstName + " " + patient.LastName
                             })
            .ToListAsync(token));

    private static async Task<IResult> SaveRequirementAsync(Guid? id, RequirementRequest request, PmsDbContext database,
        HttpContext context, TimeProvider clock, CancellationToken token)
    {
        var tag = request.CompatibilityTag?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(tag) || tag.Length > 60)
            return ApiProblem.Invalid(context, "Enter a compatibility tag of up to 60 characters.");

        var patient = await database.TreatmentItems.Where(item => item.Id == request.TreatmentItemId &&
            (item.Status == TreatmentStatus.Accepted || item.Status == TreatmentStatus.Scheduled))
            .Select(item => (Guid?)item.Plan.PatientId).SingleOrDefaultAsync(token);
        if (patient is null)
            return ApiProblem.Invalid(context, "Select an accepted treatment.");

        var due = default(DateTimeOffset);
        if ((request.RequiredBy is not null && !ScheduleTime.TryInstant(request.RequiredBy, out due)) ||
            (request.RequiredBy is null && request.DeliveryAppointmentId is null))
            return ApiProblem.Invalid(context, "Enter a due time with an offset or select a delivery visit.");

        if (request.DeliveryAppointmentId is Guid visit && !await database.Appointments.AnyAsync(item =>
            item.Id == visit && item.PatientId == patient && item.Status == AppointmentStatus.Scheduled, token))
            return ApiProblem.Invalid(context, "Select a scheduled delivery visit for the same patient.");

        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        FabricationRequirement requirement;
        if (id is Guid requirementId)
        {
            var current = await database.FabricationRequirements.FindAsync([requirementId], token);
            if (current is null) return Results.NotFound();
            if (current.Version != request.Version) return ApiProblem.Stale(context);
            if (current.TreatmentItemId != request.TreatmentItemId || current.CompatibilityTag != tag)
                return ApiProblem.Invalid(context, "The accepted treatment and compatibility tag are fixed after creation.");
            requirement = current;
            requirement.MarkChanged(actor, now);
        }
        else
        {
            requirement = new FabricationRequirement { Id = Guid.NewGuid(), TreatmentItemId = request.TreatmentItemId, CompatibilityTag = tag };
            requirement.Initialize(actor, now);
            database.FabricationRequirements.Add(requirement);
        }

        requirement.RequiredBy = request.RequiredBy is null ? null : due;
        requirement.DeliveryAppointmentId = request.DeliveryAppointmentId;
        await database.SaveChangesAsync(token);
        return Results.Ok(requirement);
    }

    /// <summary>A clinician approves the simulated design, or sends it back for changes.</summary>
    private static async Task<IResult> DecideDesignAsync(Guid id, DesignDecision request, PmsDbContext database,
        HttpContext context, TimeProvider clock, CancellationToken token)
    {
        if (!StaffRoles.IsTreating(context.User) && !context.User.IsInRole(StaffRoles.Administrator))
            return Results.Forbid();

        var requirement = await database.FabricationRequirements.FindAsync([id], token);
        if (requirement is null) return Results.NotFound();
        if (requirement.Version != request.Version) return ApiProblem.Stale(context);
        if (requirement.Design != DesignStatus.Review)
            return ProductionJobs.Conflict(context, "There is no design waiting for review.");

        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        if (request.Changes is { Length: > 500 }) return ApiProblem.Invalid(context, "Keep the change request under 500 characters.");
        if (await Designs.DesignOrderEndpoints.DecideAsync(requirement, request.Approve, request.Revision, request.Changes, database, actor, now,
                context, token) is { } problem)
            return problem;
        if (request.Approve)
        {
            requirement.Design = DesignStatus.Approved;
            requirement.DesignApprovedAt = now;
            requirement.DesignApprovedById = actor;
        }
        else
        {
            requirement.Design = DesignStatus.Designing;
            requirement.DesignStartedAt = now;
        }

        requirement.MarkChanged(actor, now);
        await database.SaveChangesAsync(token);
        return Results.Ok(requirement);
    }

    private static async Task<IResult> ConfirmInputAsync(Guid id, JobActionRequest request, PmsDbContext database,
        HttpContext context, TimeProvider clock, CancellationToken token)
    {
        var requirement = await database.FabricationRequirements.FindAsync([id], token);
        if (requirement is null) return Results.NotFound();
        if (requirement.Version != request.Version) return ApiProblem.Stale(context);
        if (requirement.InputReadyAt.HasValue) return Results.Ok(requirement);

        var actor = ApiProblem.ActorId(context);
        requirement.InputReadyAt = clock.GetUtcNow();
        requirement.InputReadyById = actor;
        requirement.MarkChanged(actor, requirement.InputReadyAt.Value);
        await database.SaveChangesAsync(token);
        return Results.Ok(requirement);
    }

    private static async Task<IResult> GetJobsAsync(PmsDbContext database, CancellationToken token)
    {
        var jobs = await database.PrintJobs.OrderByDescending(item => item.CreatedAt).ToListAsync(token);
        var tasks = await database.ProductionTasks.OrderBy(item => item.PlannedStart).ToListAsync(token);
        var byJob = tasks.ToLookup(item => item.PrintJobId);
        return Results.Ok(jobs.Select(job => new { job, tasks = byJob[job.Id] }));
    }

    private static async Task<IResult> QueueJobAsync(QueueRequest request, PmsDbContext database, HttpContext context,
        TimeProvider clock, CancellationToken token)
    {
        if (request.Estimates is not { Valid: true }) return ApiProblem.Invalid(context, "Enter valid production estimates.");
        await using var transaction = await database.BeginSchedulingWriteAsync(token);
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT id FROM fabrication_requirement WHERE id = {request.RequirementId} FOR UPDATE", token);
        var requirement = await database.FabricationRequirements.FindAsync([request.RequirementId], token);
        if (requirement is null) return Results.NotFound();
        if (!await database.TreatmentItems.AnyAsync(item => item.Id == requirement.TreatmentItemId &&
            (item.Status == TreatmentStatus.Accepted || item.Status == TreatmentStatus.Scheduled), token))
            return ProductionJobs.Conflict(context, "The treatment is no longer accepted for production.");

        var previous = await database.PrintJobs.Where(item => item.FabricationRequirementId == requirement.Id)
            .OrderByDescending(item => item.AttemptNumber).FirstOrDefaultAsync(token);
        if (previous is not null && previous.Status is not (PrintJobStatus.Failed or PrintJobStatus.Cancelled))
            return ProductionJobs.Conflict(context, "A replacement requires a failed or cancelled previous attempt.");

        var job = new PrintJob
        {
            Id = Guid.NewGuid(),
            FabricationRequirementId = requirement.Id,
            AttemptNumber = (previous?.AttemptNumber ?? 0) + 1
        };
        request.Estimates.Apply(job);
        job.Initialize(ApiProblem.ActorId(context), clock.GetUtcNow());
        database.PrintJobs.Add(job);
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Results.Ok(job);
    }

    private static async Task<IResult> ChangeEstimatesAsync(Guid id, EstimateRequest request, PmsDbContext database,
        HttpContext context, TimeProvider clock, CancellationToken token)
    {
        if (request.Estimates is not { Valid: true }) return ApiProblem.Invalid(context, "Enter valid production estimates.");
        var job = await database.PrintJobs.FindAsync([id], token);
        if (job is null) return Results.NotFound();
        if (job.Version != request.Version) return ApiProblem.Stale(context);
        if (job.Status != PrintJobStatus.Queued)
            return ProductionJobs.Conflict(context, "Update scheduled estimates through rescheduling.");
        request.Estimates.Apply(job);
        job.MarkChanged(ApiProblem.ActorId(context), clock.GetUtcNow());
        await database.SaveChangesAsync(token);
        return Results.Ok(job);
    }

    private static string[]? NormalizeTags(string?[]? tags)
    {
        if (tags is null || tags.Length > 30 || tags.Any(tag => string.IsNullOrWhiteSpace(tag) || tag.Trim().Length > 60))
            return null;
        return tags.Select(tag => tag!.Trim().ToLowerInvariant()).Distinct().Order().ToArray();
    }
}

internal sealed record RemovePrinterRequest(string? Password);
internal sealed record EquipmentRequest(string? Name, bool Active, string?[]? Tags);
internal sealed record QualificationRequest(ProductionTaskType TaskType, string?[]? Tags);
internal sealed record ProductionHoursRequest(DayOfWeek Day, HoursInterval[]? Hours);
internal sealed record HoursInterval(TimeOnly Start, TimeOnly End);
internal sealed record BlockRequest(string Start, string End, string? Reason);
internal sealed record RequirementRequest(Guid TreatmentItemId, Guid? DeliveryAppointmentId, string? RequiredBy,
    string? CompatibilityTag, Guid? Version);
internal sealed record QueueRequest(Guid RequirementId, JobEstimates? Estimates);
internal sealed record EstimateRequest(Guid Version, JobEstimates? Estimates);

internal sealed record DesignDecision(Guid Version, bool Approve, int? Revision = null, string? Changes = null);
