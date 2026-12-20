using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Labs;

/// <summary>An outside dental lab, treated like a slow printer: a turnaround in working days.</summary>
public sealed class OutsideLab : VersionedRecord
{
    public Guid Id { get; init; }
    public required string Name { get; set; }
    public string? Phone { get; set; }
    public int TurnaroundDays { get; set; } = 10;
    public bool Active { get; set; } = true;
}

public enum LabCaseStatus
{
    /// <summary>Accepted, not sent yet.</summary>
    ToSend,
    Sent,
    Received,
    Delivered,
    Cancelled
}

/// <summary>
/// Work made by an outside lab for a patient: usually a crown or appliance the patient chose to have made outside.
/// The due date comes from the lab's turnaround; the risk compares it with the fitting visit.
/// </summary>
public sealed class LabCase : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public Guid? TreatmentItemId { get; init; }
    public Guid LabId { get; set; }
    public required string Description { get; set; }
    public int? ToothNumber { get; set; }
    public LabCaseStatus Status { get; set; } = LabCaseStatus.ToSend;
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset DueBack { get; set; }
    public DateTimeOffset? ReceivedAt { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
    public Guid? DeliveryAppointmentId { get; set; }
    public string? Notes { get; set; }
}

public sealed record LabRequest(string Name, string? Phone, int TurnaroundDays, bool Active, Guid? ExpectedVersion);
public sealed record LabResponse(Guid Id, string Name, string? Phone, int TurnaroundDays, bool Active, Guid Version);

public sealed record CreateLabCaseRequest(Guid PatientId, Guid? TreatmentItemId, Guid LabId, string Description, int? ToothNumber,
    Guid? DeliveryAppointmentId, string? Notes);

public sealed record UpdateLabCaseRequest(Guid ExpectedVersion, Guid LabId, string? DueBack, Guid? DeliveryAppointmentId, string? Notes);
public sealed record LabCaseActionRequest(Guid ExpectedVersion);

public sealed record LabCaseResponse(Guid Id, Guid PatientId, string PatientName, Guid? TreatmentItemId, Guid LabId, string LabName,
    string? LabPhone, string Description, int? ToothNumber, LabCaseStatus Status, DateTimeOffset? SentAt, DateTimeOffset DueBack,
    DateTimeOffset? ReceivedAt, DateTimeOffset? DeliveredAt, Guid? DeliveryAppointmentId, DateTimeOffset? FittingStart,
    string? Notes, string? Risk, string? Next, Guid Version);

internal static class LabCaseEndpoints
{
    public static void MapLabCases(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("").RequireAuthorization("ManageAppointments").WithTags("Outside labs");
        group.MapGet("/labs", ListLabsAsync);
        group.MapPost("/labs", (LabRequest request, HttpContext context, PmsDbContext database, TimeProvider clock, CancellationToken token) =>
            SaveLabAsync(null, request, context, database, clock, token)).RequireAuthorization("ManagePractice");
        group.MapPut("/labs/{id:guid}", (Guid id, LabRequest request, HttpContext context, PmsDbContext database, TimeProvider clock,
            CancellationToken token) => SaveLabAsync(id, request, context, database, clock, token)).RequireAuthorization("ManagePractice");
        group.MapGet("/lab-cases", ListCasesAsync);
        group.MapPost("/lab-cases", CreateAsync);
        group.MapPut("/lab-cases/{id:guid}", UpdateAsync);
        group.MapPost("/lab-cases/{id:guid}/{action}", ActAsync);
    }

    private static async Task<IResult> ListLabsAsync(PmsDbContext database, CancellationToken token) =>
        Results.Ok(await database.OutsideLabs.AsNoTracking().OrderBy(item => item.Name)
            .Select(item => new LabResponse(item.Id, item.Name, item.Phone, item.TurnaroundDays, item.Active, item.Version))
            .ToListAsync(token));

    private static async Task<IResult> SaveLabAsync(Guid? id, LabRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token)
    {
        var name = FieldValues.TrimmedOrNull(request.Name);
        if (name is null || name.Length > 120) return ApiProblem.Invalid(context, "Name the lab, in at most 120 characters.");
        if (request.TurnaroundDays is < 1 or > 60) return ApiProblem.Invalid(context, "Turnaround is 1 to 60 working days.");
        var phone = FieldValues.TrimmedOrNull(request.Phone);
        if (phone is { Length: > 40 }) return ApiProblem.Invalid(context, "Keep the phone number under 40 characters.");
        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        OutsideLab lab;
        if (id is Guid existing)
        {
            var found = await database.OutsideLabs.SingleOrDefaultAsync(item => item.Id == existing, token);
            if (found is null) return Results.NotFound();
            if (found.Version != request.ExpectedVersion) return ApiProblem.Stale(context);
            lab = found;
            lab.MarkChanged(actor, now);
        }
        else
        {
            lab = new OutsideLab { Id = Guid.NewGuid(), Name = name };
            lab.Initialize(actor, now);
            database.OutsideLabs.Add(lab);
        }

        (lab.Name, lab.Phone, lab.TurnaroundDays, lab.Active) = (name, phone, request.TurnaroundDays, request.Active);
        try
        {
            await database.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblem.Stale(context);
        }

        var response = new LabResponse(lab.Id, lab.Name, lab.Phone, lab.TurnaroundDays, lab.Active, lab.Version);
        return id is null ? Results.Created($"/api/v1/labs/{lab.Id}", response) : Results.Ok(response);
    }

    /// <summary>Open cases by default (to send, sent, received); a patient's cases include finished ones.</summary>
    private static async Task<IResult> ListCasesAsync(PmsDbContext database, TimeProvider clock, CancellationToken token,
        Guid? patientId = null)
    {
        var cases = database.LabCases.AsNoTracking();
        cases = patientId is Guid patient
            ? cases.Where(item => item.PatientId == patient)
            : cases.Where(item => item.Status == LabCaseStatus.ToSend || item.Status == LabCaseStatus.Sent ||
                                  item.Status == LabCaseStatus.Received);
        return Results.Ok(await ProjectAsync(database, cases, clock.GetUtcNow(), token));
    }

    internal static async Task<List<LabCaseResponse>> ProjectAsync(PmsDbContext database, IQueryable<LabCase> cases, DateTimeOffset now,
        CancellationToken token)
    {
        var rows = await (from item in cases
                          join patient in database.Patients on item.PatientId equals patient.Id
                          join lab in database.OutsideLabs on item.LabId equals lab.Id
                          join visit in database.Appointments on item.DeliveryAppointmentId equals visit.Id into visits
                          from visit in visits.DefaultIfEmpty()
                          orderby item.DueBack
                          select new
                          {
                              Case = item,
                              PatientName = patient.FirstName + " " + patient.LastName,
                              LabName = lab.Name,
                              lab.Phone,
                              lab.TurnaroundDays,
                              Fitting = visit == null || visit.Status == AppointmentStatus.Cancelled || visit.Status == AppointmentStatus.NoShow
                                  ? (DateTimeOffset?)null
                                  : visit.ScheduledStart
                          }).Take(300).ToListAsync(token);
        return rows.Select(row => new LabCaseResponse(row.Case.Id, row.Case.PatientId, row.PatientName, row.Case.TreatmentItemId,
            row.Case.LabId, row.LabName, row.Phone, row.Case.Description, row.Case.ToothNumber, row.Case.Status, row.Case.SentAt,
            row.Case.DueBack, row.Case.ReceivedAt, row.Case.DeliveredAt, row.Case.DeliveryAppointmentId, row.Fitting, row.Case.Notes,
            Risk(row.Case, row.Fitting, now), Next(row.Case.Status, row.Fitting), row.Case.Version)).ToList();
    }

    /// <summary>
    /// The same question the printer board asks: will it be here for the fitting? A lab case needs a day's margin to
    /// check the work before the patient sits down.
    /// </summary>
    internal static string? Risk(LabCase item, DateTimeOffset? fitting, DateTimeOffset now)
    {
        switch (item.Status)
        {
            case LabCaseStatus.Delivered or LabCaseStatus.Cancelled or LabCaseStatus.Received:
                return null;
            case LabCaseStatus.Sent when item.DueBack < now:
                return "Overdue from the lab. Call them.";
            case LabCaseStatus.ToSend when fitting is DateTimeOffset start && item.DueBack > start.AddDays(-1):
                return "Not sent yet, and the lab's turnaround runs past the fitting. Send it now or move the fitting.";
            case LabCaseStatus.ToSend when now - item.CreatedAt > TimeSpan.FromDays(2):
                return "Accepted more than two days ago and not sent.";
            case LabCaseStatus.Sent when fitting is DateTimeOffset start && item.DueBack > start.AddDays(-1):
                return "Due back too close to the fitting. Ask the lab to rush it or move the fitting.";
            default:
                return null;
        }
    }

    private static string? Next(LabCaseStatus status, DateTimeOffset? fitting) => status switch
    {
        LabCaseStatus.ToSend => "Send to the lab",
        LabCaseStatus.Sent => "Mark received when it arrives",
        LabCaseStatus.Received => fitting is null ? "Book the fitting" : "Fit at the booked visit",
        _ => null
    };

    /// <summary>The lab's turnaround in working days from <paramref name="from"/>, at 9 AM practice time.</summary>
    internal static async Task<DateTimeOffset> DueAsync(PmsDbContext database, int days, DateTimeOffset from, CancellationToken token)
    {
        var zone = await ZoneAsync(database, token);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(from, zone).DateTime);
        for (var added = 0; added < days;)
        {
            day = day.AddDays(1);
            if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) added++;
        }

        var local = day.ToDateTime(new TimeOnly(9, 0));
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    internal static async Task<TimeZoneInfo> ZoneAsync(PmsDbContext database, CancellationToken token)
    {
        var id = await database.Practice.Select(item => item.Timezone).FirstOrDefaultAsync(token);
        return id is not null && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Utc;
    }

    /// <summary>Called when a patient chooses "Made by an outside lab": the case waits to be sent to the default lab.</summary>
    internal static async Task<LabCase?> PlanForAcceptedAsync(PmsDbContext database, TreatmentItem item, Guid patientId, Guid actor,
        DateTimeOffset now, CancellationToken token)
    {
        if (await database.LabCases.AnyAsync(row => row.TreatmentItemId == item.Id && row.Status != LabCaseStatus.Cancelled, token))
            return null;
        var lab = await database.OutsideLabs.Where(row => row.Active).OrderBy(row => row.Name).FirstOrDefaultAsync(token);
        if (lab is null) return null;
        var created = new LabCase
        {
            Id = Guid.NewGuid(),
            PatientId = patientId,
            TreatmentItemId = item.Id,
            LabId = lab.Id,
            Description = item.ProcedureName,
            ToothNumber = item.ToothNumber,
            DueBack = await DueAsync(database, lab.TurnaroundDays, now, token)
        };
        created.Initialize(actor, now);
        database.LabCases.Add(created);
        return created;
    }

    private static async Task<IResult> CreateAsync(CreateLabCaseRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token)
    {
        var description = FieldValues.TrimmedOrNull(request.Description);
        if (description is null || description.Length > 200) return ApiProblem.Invalid(context, "Describe the work, in at most 200 characters.");
        if (request.ToothNumber is < 1 or > 32) return ApiProblem.Invalid(context, "Teeth are numbered 1 to 32.");
        if (request.Notes is { Length: > 1000 }) return ApiProblem.Invalid(context, "Keep notes under 1,000 characters.");
        if (!await database.Patients.AnyAsync(item => item.Id == request.PatientId && item.Active, token)) return Results.NotFound();
        var lab = await database.OutsideLabs.AsNoTracking().SingleOrDefaultAsync(item => item.Id == request.LabId && item.Active, token);
        if (lab is null) return ApiProblem.Invalid(context, "Choose an active lab.");
        if (request.TreatmentItemId is Guid treatment && !await (from row in database.TreatmentItems
                                                                 join plan in database.TreatmentPlans on row.PlanId equals plan.Id
                                                                 where row.Id == treatment && plan.PatientId == request.PatientId
                                                                 select row.Id).AnyAsync(token))
            return ApiProblem.Invalid(context, "That treatment does not belong to this patient.");
        if (await InvalidVisitAsync(database, request.DeliveryAppointmentId, request.PatientId, token))
            return ApiProblem.Invalid(context, "The fitting must be one of this patient's appointments.");

        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        var item = new LabCase
        {
            Id = Guid.NewGuid(),
            PatientId = request.PatientId,
            TreatmentItemId = request.TreatmentItemId,
            LabId = lab.Id,
            Description = description,
            ToothNumber = request.ToothNumber,
            DeliveryAppointmentId = request.DeliveryAppointmentId,
            Notes = FieldValues.TrimmedOrNull(request.Notes),
            DueBack = await DueAsync(database, lab.TurnaroundDays, now, token)
        };
        item.Initialize(actor, now);
        database.LabCases.Add(item);
        await database.SaveChangesAsync(token);
        var saved = (await ProjectAsync(database, database.LabCases.Where(row => row.Id == item.Id), now, token)).Single();
        return Results.Created($"/api/v1/lab-cases/{item.Id}", saved);
    }

    private static async Task<bool> InvalidVisitAsync(PmsDbContext database, Guid? visit, Guid patient, CancellationToken token) =>
        visit is Guid id && !await database.Appointments.AnyAsync(item => item.Id == id && item.PatientId == patient, token);

    private static async Task<IResult> UpdateAsync(Guid id, UpdateLabCaseRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token)
    {
        var item = await database.LabCases.SingleOrDefaultAsync(row => row.Id == id, token);
        if (item is null) return Results.NotFound();
        if (item.Version != request.ExpectedVersion) return ApiProblem.Stale(context);
        if (item.Status is LabCaseStatus.Delivered or LabCaseStatus.Cancelled)
            return ApiProblem.Result(context, 409, "This case is closed.", "LAB_CASE_CLOSED");
        if (request.Notes is { Length: > 1000 }) return ApiProblem.Invalid(context, "Keep notes under 1,000 characters.");
        if (await InvalidVisitAsync(database, request.DeliveryAppointmentId, item.PatientId, token))
            return ApiProblem.Invalid(context, "The fitting must be one of this patient's appointments.");
        var now = clock.GetUtcNow();
        if (request.LabId != item.LabId)
        {
            if (item.Status != LabCaseStatus.ToSend) return ApiProblem.Invalid(context, "A case already at a lab can't move to another lab.");
            var lab = await database.OutsideLabs.AsNoTracking().SingleOrDefaultAsync(row => row.Id == request.LabId && row.Active, token);
            if (lab is null) return ApiProblem.Invalid(context, "Choose an active lab.");
            item.LabId = lab.Id;
            item.DueBack = await DueAsync(database, lab.TurnaroundDays, now, token);
        }

        if (!string.IsNullOrWhiteSpace(request.DueBack))
        {
            // The lab gave a firmer date than the usual turnaround.
            if (!ScheduleTime.TryInstant(request.DueBack, out var due)) return ApiProblem.Invalid(context, "Enter the due date with a UTC offset.");
            item.DueBack = due.ToUniversalTime();
        }

        item.DeliveryAppointmentId = request.DeliveryAppointmentId;
        item.Notes = FieldValues.TrimmedOrNull(request.Notes);
        item.MarkChanged(ApiProblem.ActorId(context), now);
        return await SaveAsync(database, item, context, now, token);
    }

    private static async Task<IResult> ActAsync(Guid id, string action, LabCaseActionRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var item = await database.LabCases.SingleOrDefaultAsync(row => row.Id == id, token);
        if (item is null) return Results.NotFound();
        if (item.Version != request.ExpectedVersion) return ApiProblem.Stale(context);
        var now = clock.GetUtcNow();
        var allowed = (action, item.Status) switch
        {
            ("send", LabCaseStatus.ToSend) => LabCaseStatus.Sent,
            ("receive", LabCaseStatus.Sent) => LabCaseStatus.Received,
            ("deliver", LabCaseStatus.Received) => LabCaseStatus.Delivered,
            ("cancel", LabCaseStatus.ToSend or LabCaseStatus.Sent or LabCaseStatus.Received) => LabCaseStatus.Cancelled,
            _ => (LabCaseStatus?)null
        };
        if (allowed is null)
            return action is "send" or "receive" or "deliver" or "cancel"
                ? ApiProblem.Result(context, 409, $"A case that is {Label(item.Status)} can't be marked that way.", "LAB_CASE_STATE")
                : Results.NotFound();

        if (allowed == LabCaseStatus.Sent)
        {
            item.SentAt = now;
            // The clock starts when it leaves the office.
            var turnaround = await database.OutsideLabs.Where(row => row.Id == item.LabId).Select(row => row.TurnaroundDays).SingleAsync(token);
            item.DueBack = await DueAsync(database, turnaround, now, token);
        }
        else if (allowed == LabCaseStatus.Received) item.ReceivedAt = now;
        else if (allowed == LabCaseStatus.Delivered) item.DeliveredAt = now;
        item.Status = allowed.Value;
        item.MarkChanged(ApiProblem.ActorId(context), now);
        return await SaveAsync(database, item, context, now, token);
    }

    private static string Label(LabCaseStatus status) => status switch
    {
        LabCaseStatus.ToSend => "waiting to be sent",
        _ => status.ToString().ToLowerInvariant()
    };

    private static async Task<IResult> SaveAsync(PmsDbContext database, LabCase item, HttpContext context, DateTimeOffset now,
        CancellationToken token)
    {
        try
        {
            await database.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblem.Stale(context);
        }

        return Results.Ok((await ProjectAsync(database, database.LabCases.AsNoTracking().Where(row => row.Id == item.Id), now, token)).Single());
    }
}

internal static class LabMapping
{
    public static void MapLabs(this ModelBuilder builder)
    {
        builder.Entity<OutsideLab>(entity =>
        {
            entity.ToTable("outside_lab");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.Name).HasColumnName("name").HasMaxLength(120);
            entity.Property(item => item.Phone).HasColumnName("phone").HasMaxLength(40);
            entity.Property(item => item.TurnaroundDays).HasColumnName("turnaround_days");
            entity.Property(item => item.Active).HasColumnName("active");
            entity.MapVersion();
            entity.HasIndex(item => item.Name).IsUnique();
            entity.ToTable(table => table.HasCheckConstraint("ck_outside_lab_turnaround", "turnaround_days BETWEEN 1 AND 60"));
        });
        builder.Entity<LabCase>(entity =>
        {
            entity.ToTable("lab_case");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.TreatmentItemId).HasColumnName("treatment_item_id");
            entity.Property(item => item.LabId).HasColumnName("lab_id");
            entity.Property(item => item.Description).HasColumnName("description").HasMaxLength(200);
            entity.Property(item => item.ToothNumber).HasColumnName("tooth_number");
            entity.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.SentAt).HasColumnName("sent_at");
            entity.Property(item => item.DueBack).HasColumnName("due_back");
            entity.Property(item => item.ReceivedAt).HasColumnName("received_at");
            entity.Property(item => item.DeliveredAt).HasColumnName("delivered_at");
            entity.Property(item => item.DeliveryAppointmentId).HasColumnName("delivery_appointment_id");
            entity.Property(item => item.Notes).HasColumnName("notes").HasMaxLength(1000);
            entity.MapVersion();
            entity.HasIndex(item => new { item.Status, item.DueBack });
            entity.HasIndex(item => item.PatientId);
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<OutsideLab>().WithMany().HasForeignKey(item => item.LabId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TreatmentItem>().WithMany().HasForeignKey(item => item.TreatmentItemId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Appointment>().WithMany().HasForeignKey(item => item.DeliveryAppointmentId).OnDelete(DeleteBehavior.SetNull);
        });
    }
}
