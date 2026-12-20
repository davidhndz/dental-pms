using System.Text;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Imaging;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Clinical;

/// <summary>
/// Starting text for a visit note, usually tied to an appointment type: "Prophylaxis" or "Crown seat". The draft puts
/// a template's text first in each section, then what the visit actually recorded.
/// </summary>
public sealed class NoteTemplate : VersionedRecord
{
    public Guid Id { get; init; }
    public required string Name { get; set; }
    public Guid? AppointmentTypeId { get; set; }
    public string Subjective { get; set; } = "";
    public string Objective { get; set; } = "";
    public string Assessment { get; set; } = "";
    public string Plan { get; set; } = "";
    public bool Active { get; set; } = true;
}

public sealed record NoteTemplateRequest(string Name, Guid? AppointmentTypeId, VisitNoteContent Content, bool Active,
    Guid? ExpectedVersion);

public sealed record NoteTemplateResponse(Guid Id, string Name, Guid? AppointmentTypeId, string? AppointmentType,
    VisitNoteContent Content, bool Active, Guid Version);

/// <summary>The draft plus what it was built from, so the provider can see what was filled in.</summary>
public sealed record NoteDraftResponse(VisitNoteContent Content, Guid? TemplateId, string? TemplateName, IReadOnlyList<string> Sources);

internal static class NoteDraftEndpoints
{
    public const int SectionLimit = 4000;

    public static void MapNoteDrafts(this RouteGroupBuilder api)
    {
        // Templates are read by clinical staff and kept in Settings by administrators, who are not clinical users.
        var templates = api.MapGroup("").RequireAuthorization().WithTags("Visit notes");
        templates.MapGet("/note-templates", ListAsync);
        templates.MapPost("/note-templates", (NoteTemplateRequest request, HttpContext context, PmsDbContext database,
            TimeProvider clock, CancellationToken token) => SaveAsync(null, request, context, database, clock, token));
        templates.MapPut("/note-templates/{id:guid}", (Guid id, NoteTemplateRequest request, HttpContext context, PmsDbContext database,
            TimeProvider clock, CancellationToken token) => SaveAsync(id, request, context, database, clock, token));
        api.MapGroup("").RequireAuthorization("ClinicalRecords").WithTags("Visit notes")
            .MapGet("/appointments/{id:guid}/clinical-note/draft", DraftAsync);
    }

    private static IQueryable<NoteTemplateResponse> Project(PmsDbContext database, IQueryable<NoteTemplate> templates) =>
        from template in templates
        join type in database.AppointmentTypes on template.AppointmentTypeId equals type.Id into types
        from type in types.DefaultIfEmpty()
        orderby template.Name
        select new NoteTemplateResponse(template.Id, template.Name, template.AppointmentTypeId, type == null ? null : type.Name,
            new VisitNoteContent(template.Subjective, template.Objective, template.Assessment, template.Plan), template.Active,
            template.Version);

    private static async Task<IResult> ListAsync(HttpContext context, PmsDbContext database, CancellationToken token) =>
        ClinicalAccess.CanRead(context) || context.User.IsInRole(StaffRoles.Administrator)
            ? Results.Ok(await Project(database, database.NoteTemplates.AsNoTracking()).ToListAsync(token))
            : ApiProblem.Result(context, 403, "Note templates are for clinical staff and administrators.", "ACCESS_DENIED");

    /// <summary>Dentists, hygienists and administrators keep the practice's templates; assistants use them.</summary>
    private static bool CanManage(HttpContext context) =>
        StaffRoles.IsTreating(context.User) || context.User.IsInRole(StaffRoles.Administrator);

    private static async Task<IResult> SaveAsync(Guid? id, NoteTemplateRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token)
    {
        if (!CanManage(context))
            return ApiProblem.Result(context, 403, "Only a dentist, hygienist or administrator can change note templates.", "ACCESS_DENIED");
        var name = FieldValues.TrimmedOrNull(request.Name);
        var content = request.Content ?? new VisitNoteContent("", "", "", "");
        string[] sections = [content.Subjective ?? "", content.Objective ?? "", content.Assessment ?? "", content.Plan ?? ""];
        if (name is null || name.Length > 80) return ApiProblem.Invalid(context, "Name the template, in at most 80 characters.");
        if (sections.Any(text => text.Length > 2000)) return ApiProblem.Invalid(context, "Keep each template section under 2,000 characters.");
        if (request.AppointmentTypeId is Guid typeId && !await database.AppointmentTypes.AnyAsync(type => type.Id == typeId, token))
            return ApiProblem.Invalid(context, "Choose an appointment type that exists.");
        if (await database.NoteTemplates.AnyAsync(item => item.Id != id && item.Name == name, token))
            return ApiProblem.Result(context, 409, "Another template already has that name.", "DUPLICATE_NAME");

        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        NoteTemplate template;
        if (id is Guid existing)
        {
            var found = await database.NoteTemplates.SingleOrDefaultAsync(item => item.Id == existing, token);
            if (found is null) return Results.NotFound();
            if (found.Version != request.ExpectedVersion) return ApiProblem.Stale(context);
            template = found;
            template.MarkChanged(actor, now);
        }
        else
        {
            template = new NoteTemplate { Id = Guid.NewGuid(), Name = name };
            template.Initialize(actor, now);
            database.NoteTemplates.Add(template);
        }

        template.Name = name;
        template.AppointmentTypeId = request.AppointmentTypeId;
        (template.Subjective, template.Objective, template.Assessment, template.Plan) =
            (sections[0].Trim(), sections[1].Trim(), sections[2].Trim(), sections[3].Trim());
        template.Active = request.Active;
        try
        {
            await database.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblem.Stale(context);
        }

        var saved = await Project(database, database.NoteTemplates.AsNoTracking().Where(item => item.Id == template.Id)).SingleAsync(token);
        return id is null ? Results.Created($"/api/v1/note-templates/{saved.Id}", saved) : Results.Ok(saved);
    }

    /// <summary>
    /// A SOAP draft from what was recorded for the visit: medical alerts, findings, examined teeth, perio charting and
    /// images from the visit window, procedures completed at the appointment, appliances delivered at it, treatment still
    /// planned and the next booked visit. Nothing is saved; the provider edits and signs it as usual.
    /// </summary>
    private static async Task<IResult> DraftAsync(Guid id, HttpContext context, PmsDbContext database, CancellationToken token,
        Guid? templateId = null, bool noTemplate = false)
    {
        if (!ClinicalAccess.CanRead(context)) return VisitNoteService.Denied(context);
        var visit = await (from row in database.Appointments.AsNoTracking()
                           join type in database.AppointmentTypes on row.AppointmentTypeId equals type.Id
                           join provider in database.Providers on row.ProviderId equals provider.Id
                           where row.Id == id
                           select new { Row = row, TypeName = type.Name, ProviderName = provider.DisplayName }).SingleOrDefaultAsync(token);
        if (visit is null) return Results.NotFound();
        var appointment = visit.Row;
        var patient = appointment.PatientId;

        NoteTemplate? template = null;
        if (!noTemplate)
        {
            template = templateId is Guid wanted
                ? await database.NoteTemplates.AsNoTracking().SingleOrDefaultAsync(item => item.Id == wanted, token)
                : await database.NoteTemplates.AsNoTracking().Where(item => item.Active && item.AppointmentTypeId == appointment.AppointmentTypeId)
                    .OrderBy(item => item.Name).FirstOrDefaultAsync(token);
            if (templateId is not null && template is null) return ApiProblem.Invalid(context, "That note template does not exist.");
        }

        // Things charted around the visit belong to it: from a few hours before it starts to the end of that day.
        var from = (appointment.ActualArrival ?? appointment.ScheduledStart).AddHours(-4);
        var until = (appointment.ActualCheckout ?? appointment.ScheduledEnd).AddHours(12);
        var sources = new List<string>();

        var alerts = await (from entry in database.MedicalHistory.AsNoTracking()
                            where entry.PatientId == patient && entry.Type == MedicalHistoryType.Alert && entry.Active &&
                                  !database.MedicalHistory.Any(revision => revision.SupersedesId == entry.Id)
                            orderby entry.RecordedAt
                            select entry.Text).ToListAsync(token);

        var findings = await database.ToothFindings.AsNoTracking()
            .Where(item => item.PatientId == patient && item.RecordedAt >= from && item.RecordedAt <= until &&
                           !database.ToothFindings.Any(revision => revision.SupersedesId == item.Id))
            .OrderBy(item => item.ToothNumber).ThenBy(item => item.RecordedAt)
            .Select(item => new { item.ToothNumber, item.Condition, item.Surfaces, item.Note, item.Resolved, item.ImageId })
            .ToListAsync(token);

        var examined = await database.ToothExaminations.AsNoTracking()
            .Where(item => item.PatientId == patient && item.ExaminedAt >= from && item.ExaminedAt <= until)
            .Select(item => item.ToothNumber).Distinct().OrderBy(number => number).ToListAsync(token);

        var perio = await database.PerioExams.AsNoTracking()
            .Where(item => item.PatientId == patient && item.FinalizedAt != null && item.FinalizedAt >= from && item.FinalizedAt <= until)
            .OrderByDescending(item => item.FinalizedAt).Select(item => item.TeethJson).FirstOrDefaultAsync(token);

        var images = await database.ClinicalImages.AsNoTracking()
            .Where(item => item.PatientId == patient && item.TakenAt >= from && item.TakenAt <= until)
            .OrderBy(item => item.TakenAt).Select(item => new { item.Kind, item.Teeth }).ToListAsync(token);

        var completed = await database.CompletedProcedures.AsNoTracking()
            .Where(item => item.AppointmentId == id).OrderBy(item => item.CompletedAt)
            .Select(item => new { item.ProcedureCode, item.ProcedureName, item.ToothNumber, item.Surfaces }).ToListAsync(token);

        var delivered = await (from requirement in database.FabricationRequirements.AsNoTracking()
                               join item in database.TreatmentItems on requirement.TreatmentItemId equals item.Id
                               join profile in database.ApplianceProfiles on item.CatalogId equals profile.Id into profiles
                               from profile in profiles.DefaultIfEmpty()
                               where requirement.DeliveryAppointmentId == id
                               select new { item.ProcedureName, item.ToothNumber, Material = profile == null ? null : profile.Material })
            .ToListAsync(token);

        var planned = await (from item in database.TreatmentItems.AsNoTracking()
                             join plan in database.TreatmentPlans on item.PlanId equals plan.Id
                             where plan.PatientId == patient &&
                                   (item.Status == TreatmentStatus.Proposed || item.Status == TreatmentStatus.Accepted ||
                                    item.Status == TreatmentStatus.Scheduled)
                             orderby item.ToothNumber
                             select new { item.ProcedureCode, item.ProcedureName, item.ToothNumber, item.Surfaces, item.Status })
            .Take(12).ToListAsync(token);

        var next = await (from later in database.Appointments.AsNoTracking()
                          join type in database.AppointmentTypes on later.AppointmentTypeId equals type.Id
                          where later.PatientId == patient && later.Id != id && later.ScheduledStart > appointment.ScheduledEnd &&
                                later.Status != AppointmentStatus.Cancelled && later.Status != AppointmentStatus.NoShow
                          orderby later.ScheduledStart
                          select new { later.ScheduledStart, type.Name }).FirstOrDefaultAsync(token);

        // Subjective
        var subjective = new List<string> { $"{visit.TypeName} with {visit.ProviderName}." };
        subjective.Add(alerts.Count == 0
            ? "Medical history reviewed; no alerts on file."
            : $"Medical history reviewed. Alerts: {string.Join("; ", alerts)}.");
        sources.Add(alerts.Count == 0 ? "No medical alerts" : $"{alerts.Count} medical alert{Plural(alerts.Count)}");

        // Objective
        var objective = new List<string>();
        if (examined.Count > 0)
        {
            objective.Add($"Examined teeth {ToothRuns(examined)}.");
            sources.Add($"{examined.Count} teeth examined");
        }

        foreach (var finding in findings.Where(item => !item.Resolved))
            objective.Add($"#{ToothNotation.Label(finding.ToothNumber)}: {Describe(finding.Condition, finding.Surfaces)}" +
                          $"{(finding.Note is null ? "" : $" — {finding.Note}")}{(finding.ImageId is null ? "" : " (seen on X-ray)")}.");
        if (findings.Count > 0) sources.Add($"{findings.Count} chart note{Plural(findings.Count)}");

        if (perio is not null)
        {
            var summary = PerioEndpoints.Summarize(PerioEndpoints.Teeth(perio));
            objective.Add($"Perio charting: {summary.SitesMeasured} sites, {summary.Sites4Plus} at 4 mm or more, " +
                          $"{summary.Sites5Plus} at 5 mm or more, bleeding on probing {summary.BleedingPercent:0.#}%, " +
                          $"deepest {summary.DeepestPocket} mm.");
            sources.Add("Perio exam");
        }

        if (images.Count > 0)
        {
            var groups = images.GroupBy(item => item.Kind).Select(group =>
                $"{group.Count()} {KindName(group.Key, group.Count())}" +
                (group.Key == ClinicalImageKind.Periapical
                    ? $" ({string.Join("; ", group.Select(item => ToothRuns(item.Teeth)))})"
                    : ""));
            objective.Add($"Radiographs/photos taken: {string.Join(", ", groups)}.");
            sources.Add($"{images.Count} image{Plural(images.Count)}");
        }

        // Assessment
        var assessment = findings.Where(item => !item.Resolved && item.Condition is not null and not ToothCondition.Missing)
            .Select(item => $"{ConditionName(item.Condition!.Value)} #{ToothNotation.Label(item.ToothNumber)}" +
                            (item.Surfaces.Length > 0 ? $" {Surfaces(item.Surfaces)}" : ""))
            .ToList();
        var assessmentText = assessment.Count > 0 ? string.Join("; ", assessment) + "." : "";

        // Plan
        var planLines = new List<string>();
        foreach (var procedure in completed)
            planLines.Add($"Completed {procedure.ProcedureCode} {procedure.ProcedureName}{Where(procedure.ToothNumber, procedure.Surfaces)}.");
        if (completed.Count > 0) sources.Add($"{completed.Count} completed procedure{Plural(completed.Count)}");
        foreach (var appliance in delivered)
            planLines.Add($"Delivered {appliance.ProcedureName}{Where(appliance.ToothNumber, [])}" +
                          $"{(appliance.Material is null ? "" : $", printed in-office in {appliance.Material}")}.");
        if (delivered.Count > 0) sources.Add($"{delivered.Count} appliance{Plural(delivered.Count)} delivered");
        if (planned.Count > 0)
        {
            planLines.Add("Treatment planned: " + string.Join("; ", planned.Select(item =>
                $"{item.ProcedureCode} {item.ProcedureName}{Where(item.ToothNumber, item.Surfaces)} ({item.Status.ToString().ToLowerInvariant()})")) + ".");
            sources.Add($"{planned.Count} planned procedure{Plural(planned.Count)}");
        }

        if (next is null) planLines.Add("No next visit booked.");
        else
        {
            // The date as the practice sees it, not in UTC, so an evening visit isn't shown a day late.
            var zoneId = await database.Practice.Select(item => item.Timezone).FirstOrDefaultAsync(token);
            var zone = zoneId is not null && TimeZoneInfo.TryFindSystemTimeZoneById(zoneId, out var found) ? found : TimeZoneInfo.Utc;
            var local = TimeZoneInfo.ConvertTime(next.ScheduledStart, zone);
            planLines.Add($"Next visit: {next.Name} on {local.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture)}.");
        }

        var content = new VisitNoteContent(
            Merge(template?.Subjective, subjective),
            Merge(template?.Objective, objective),
            Merge(template?.Assessment, assessmentText.Length > 0 ? [assessmentText] : []),
            Merge(template?.Plan, planLines));
        return Results.Ok(new NoteDraftResponse(content, template?.Id, template?.Name, sources));
    }

    private static string Merge(string? template, IEnumerable<string> facts)
    {
        var text = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(template)) text.AppendLine(template.Trim());
        foreach (var line in facts) text.AppendLine(line);
        var result = text.ToString().TrimEnd();
        // The note keeps at most 4,000 characters per section; a long visit is cut with a visible marker.
        return result.Length <= SectionLimit ? result : result[..(SectionLimit - 20)].TrimEnd() + "\n… (shortened)";
    }

    private static string Plural(int count) => count == 1 ? "" : "s";

    private static string Where(int? tooth, ToothSurface[] surfaces) =>
        tooth is int number ? $" #{ToothNotation.Label(number)}{(surfaces.Length > 0 ? " " + Surfaces(surfaces) : "")}" : "";

    /// <summary>The usual chart shorthand: Mesial and Occlusal become "MO".</summary>
    internal static string Surfaces(IEnumerable<ToothSurface> surfaces) =>
        string.Concat(surfaces.Select(surface => surface.ToString()[0]));

    internal static string ToothRuns(IReadOnlyList<int> teeth)
    {
        if (teeth.Count == 0) return "";
        var runs = new List<string>();
        for (var index = 0; index < teeth.Count; index++)
        {
            var end = index;
            while (end + 1 < teeth.Count && teeth[end + 1] == teeth[end] + 1) end++;
            runs.Add(end > index ? $"#{teeth[index]}–{teeth[end]}" : $"#{teeth[index]}");
            index = end;
        }

        return string.Join(", ", runs);
    }

    private static string Describe(ToothCondition? condition, ToothSurface[] surfaces) =>
        condition is null ? "note" : ConditionName(condition.Value).ToLowerInvariant() +
                                     (surfaces.Length > 0 ? $" ({Surfaces(surfaces)})" : "");

    private static string ConditionName(ToothCondition condition) => condition switch
    {
        ToothCondition.ExistingRestoration => "Existing restoration",
        ToothCondition.RootCanal => "Root canal treated",
        _ => condition.ToString()
    };

    private static string KindName(ClinicalImageKind kind, int count) => kind switch
    {
        ClinicalImageKind.Bitewing => count == 1 ? "bitewing" : "bitewings",
        ClinicalImageKind.Periapical => count == 1 ? "periapical" : "periapicals",
        ClinicalImageKind.Panoramic => count == 1 ? "panoramic" : "panoramics",
        ClinicalImageKind.Photo => count == 1 ? "photo" : "photos",
        _ => count == 1 ? "image" : "images"
    };
}

internal static class NoteTemplateMapping
{
    public static void MapNoteTemplates(this ModelBuilder builder)
    {
        builder.Entity<NoteTemplate>(entity =>
        {
            entity.ToTable("note_template");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.Name).HasColumnName("name").HasMaxLength(80);
            entity.Property(item => item.AppointmentTypeId).HasColumnName("appointment_type_id");
            entity.Property(item => item.Subjective).HasColumnName("subjective").HasMaxLength(2000);
            entity.Property(item => item.Objective).HasColumnName("objective").HasMaxLength(2000);
            entity.Property(item => item.Assessment).HasColumnName("assessment").HasMaxLength(2000);
            entity.Property(item => item.Plan).HasColumnName("plan").HasMaxLength(2000);
            entity.Property(item => item.Active).HasColumnName("active");
            entity.MapVersion();
            entity.HasIndex(item => item.Name).IsUnique();
            entity.HasOne<AppointmentType>().WithMany().HasForeignKey(item => item.AppointmentTypeId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
