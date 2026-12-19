using System.Text.Json;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Clinical;

/// <summary>
/// One periodontal charting: six sites per tooth (facial distal, facial, facial mesial, then the same on the lingual
/// side), plus bleeding, suppuration, recession, mobility and furcation. It is a draft until a provider or hygienist
/// finalizes it; after that it cannot change.
/// </summary>
public sealed class PerioExam : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public Guid ExaminerId { get; init; }
    public DateTimeOffset ExaminedAt { get; init; }
    public string TeethJson { get; set; } = "[]";
    public string? Notes { get; set; }
    public DateTimeOffset? FinalizedAt { get; set; }
    public Guid? FinalizedById { get; set; }
}

public sealed record PerioTooth(
    int Tooth, bool Missing, int?[] Depths, int?[] Recession, bool[] Bleeding, bool[] Suppuration, int? Mobility,
    int? Furcation);

public sealed record PerioSummary(int SitesMeasured, int Sites4Plus, int Sites5Plus, int BleedingSites, decimal BleedingPercent,
    int? DeepestPocket);

public sealed record PerioExamItem(Guid Id, DateTimeOffset ExaminedAt, string ExaminerName, DateTimeOffset? FinalizedAt,
    PerioSummary Summary);

public sealed record PerioExamResponse(Guid Id, Guid PatientId, DateTimeOffset ExaminedAt, string ExaminerName,
    DateTimeOffset? FinalizedAt, string? FinalizedByName, string? Notes, Guid Version, IReadOnlyList<PerioTooth> Teeth,
    PerioSummary Summary, PerioExamItem? Previous, IReadOnlyList<PerioTooth> PreviousTeeth);

public sealed record SavePerioRequest(Guid ExpectedVersion, PerioTooth[] Teeth, string? Notes);
public sealed record FinalizePerioRequest(Guid ExpectedVersion);

internal static class PerioEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapPerioEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("").RequireAuthorization("ClinicalRecords").WithTags("Perio charting");
        group.MapGet("/patients/{id:guid}/perio-exams", ListAsync);
        group.MapPost("/patients/{id:guid}/perio-exams", StartAsync);
        group.MapGet("/perio-exams/{id:guid}", GetAsync);
        group.MapPut("/perio-exams/{id:guid}", SaveAsync);
        group.MapPost("/perio-exams/{id:guid}/finalize", FinalizeAsync);
    }

    internal static IReadOnlyList<PerioTooth> Teeth(string json) =>
        JsonSerializer.Deserialize<List<PerioTooth>>(json, Json) ?? [];

    /// <summary>Pocket counts and bleeding on probing, the numbers a hygienist reads first.</summary>
    internal static PerioSummary Summarize(IReadOnlyList<PerioTooth> teeth)
    {
        var present = teeth.Where(tooth => !tooth.Missing).ToList();
        var depths = present.SelectMany(tooth => tooth.Depths).OfType<int>().ToList();
        var bleeding = present.Sum(tooth => tooth.Bleeding.Count(value => value));
        return new PerioSummary(depths.Count, depths.Count(value => value >= 4), depths.Count(value => value >= 5), bleeding,
            depths.Count == 0 ? 0 : Math.Round(100m * bleeding / depths.Count, 1), depths.Count == 0 ? null : depths.Max());
    }

    private static async Task<IResult> ListAsync(Guid id, HttpContext context, PmsDbContext database, CancellationToken token)
    {
        if (!ClinicalAccess.CanRead(context)) return Denied(context);
        if (!await database.Patients.AnyAsync(item => item.Id == id, token)) return Results.NotFound();
        var exams = await database.PerioExams.AsNoTracking().Where(exam => exam.PatientId == id)
            .OrderByDescending(exam => exam.ExaminedAt).Take(50).ToListAsync(token);
        var names = await NamesAsync(database, exams.Select(exam => (Guid?)exam.ExaminerId), token);
        return Results.Ok(exams.Select(exam => Item(exam, names.GetValueOrDefault(exam.ExaminerId, "Staff"))).ToList());
    }

    private static async Task<IResult> StartAsync(Guid id, HttpContext context, PmsDbContext database, TimeProvider clock,
        CancellationToken token)
    {
        if (!ClinicalAccess.CanRead(context)) return Denied(context);
        if (!await database.Patients.AnyAsync(item => item.Id == id && item.Active, token)) return Results.NotFound();
        // One draft at a time per patient: opening the chart again continues it.
        var draft = await database.PerioExams.Where(item => item.PatientId == id && item.FinalizedAt == null)
            .Select(item => (Guid?)item.Id).FirstOrDefaultAsync(token);
        if (draft is Guid existing) return await GetAsync(existing, context, database, token);

        var previous = await database.PerioExams.AsNoTracking().Where(item => item.PatientId == id && item.FinalizedAt != null)
            .OrderByDescending(item => item.ExaminedAt).FirstOrDefaultAsync(token);
        var missing = previous is null ? [] : Teeth(previous.TeethJson).Where(tooth => tooth.Missing).Select(tooth => tooth.Tooth).ToHashSet();
        var teeth = Enumerable.Range(1, 32).Select(number => Blank(number, missing.Contains(number))).ToList();
        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        var exam = new PerioExam
        {
            Id = Guid.NewGuid(),
            PatientId = id,
            ExaminerId = actor,
            ExaminedAt = now,
            TeethJson = JsonSerializer.Serialize(teeth, Json)
        };
        exam.Initialize(actor, now);
        database.PerioExams.Add(exam);
        await database.SaveChangesAsync(token);
        return await GetAsync(exam.Id, context, database, token);
    }

    private static PerioTooth Blank(int number, bool missing) =>
        new(number, missing, new int?[6], new int?[6], new bool[6], new bool[6], null, null);

    private static async Task<IResult> GetAsync(Guid id, HttpContext context, PmsDbContext database, CancellationToken token)
    {
        if (!ClinicalAccess.CanRead(context)) return Denied(context);
        var exam = await database.PerioExams.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (exam is null) return Results.NotFound();
        var previous = await database.PerioExams.AsNoTracking().Where(item => item.PatientId == exam.PatientId &&
                item.FinalizedAt != null && item.ExaminedAt < exam.ExaminedAt && item.Id != id)
            .OrderByDescending(item => item.ExaminedAt).FirstOrDefaultAsync(token);
        var names = await NamesAsync(database, [exam.ExaminerId, exam.FinalizedById, previous?.ExaminerId], token);
        string Name(Guid? staff) => staff is Guid key ? names.GetValueOrDefault(key, "Staff") : "Staff";
        var teeth = Teeth(exam.TeethJson);
        return Results.Ok(new PerioExamResponse(exam.Id, exam.PatientId, exam.ExaminedAt, Name(exam.ExaminerId),
            exam.FinalizedAt, exam.FinalizedById is null ? null : Name(exam.FinalizedById), exam.Notes, exam.Version, teeth,
            Summarize(teeth), previous is null ? null : Item(previous, Name(previous.ExaminerId)),
            previous is null ? [] : Teeth(previous.TeethJson)));
    }

    private static async Task<IResult> SaveAsync(Guid id, SavePerioRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token)
    {
        if (!ClinicalAccess.CanRead(context)) return Denied(context);
        var problem = Validate(request);
        if (problem is not null) return ApiProblem.Invalid(context, problem);
        var exam = await database.PerioExams.SingleOrDefaultAsync(item => item.Id == id, token);
        if (exam is null) return Results.NotFound();
        if (exam.FinalizedAt is not null)
            return ApiProblem.Result(context, 409, "This perio exam is finalized and can no longer change.", "PERIO_FINALIZED");
        if (exam.Version != request.ExpectedVersion) return ApiProblem.Stale(context);

        exam.TeethJson = JsonSerializer.Serialize(request.Teeth.OrderBy(tooth => tooth.Tooth).ToList(), Json);
        exam.Notes = FieldValues.TrimmedOrNull(request.Notes);
        exam.MarkChanged(ApiProblem.ActorId(context), clock.GetUtcNow());
        try
        {
            await database.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblem.Stale(context);
        }

        return Results.Ok(new { exam.Version, Summary = Summarize(request.Teeth) });
    }

    private static async Task<IResult> FinalizeAsync(Guid id, FinalizePerioRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        if (!StaffRoles.IsTreating(context.User))
            return ApiProblem.Result(context, 403, "A provider or hygienist finalizes the perio exam.", "ACCESS_DENIED");
        var exam = await database.PerioExams.SingleOrDefaultAsync(item => item.Id == id, token);
        if (exam is null) return Results.NotFound();
        if (exam.FinalizedAt is not null)
            return ApiProblem.Result(context, 409, "This perio exam is already finalized.", "PERIO_FINALIZED");
        if (exam.Version != request.ExpectedVersion) return ApiProblem.Stale(context);
        if (Summarize(Teeth(exam.TeethJson)).SitesMeasured == 0)
            return ApiProblem.Invalid(context, "Record at least one pocket depth before finalizing.");

        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        exam.FinalizedAt = now;
        exam.FinalizedById = actor;
        exam.MarkChanged(actor, now);
        try
        {
            await database.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblem.Stale(context);
        }

        return await GetAsync(id, context, database, token);
    }

    private static string? Validate(SavePerioRequest request)
    {
        if (request.Teeth is null || request.Teeth.Length > 32) return "Send up to 32 teeth.";
        if (request.Teeth.Select(tooth => tooth.Tooth).Distinct().Count() != request.Teeth.Length) return "Each tooth appears once.";
        if (request.Notes is { Length: > 2000 }) return "Keep the notes under 2,000 characters.";
        foreach (var tooth in request.Teeth)
        {
            if (tooth.Tooth is < 1 or > 32) return "Teeth are numbered 1 to 32.";
            if (tooth.Depths is not { Length: 6 } || tooth.Recession is not { Length: 6 } || tooth.Bleeding is not { Length: 6 } ||
                tooth.Suppuration is not { Length: 6 })
                return $"Tooth {tooth.Tooth} needs six sites.";
            if (tooth.Depths.Any(value => value is < 0 or > 15)) return $"Pocket depths on tooth {tooth.Tooth} must be 0 to 15 mm.";
            if (tooth.Recession.Any(value => value is < -5 or > 15))
                return $"Recession on tooth {tooth.Tooth} must be -5 to 15 mm (negative for overgrowth).";
            if (tooth.Mobility is < 0 or > 3) return $"Mobility on tooth {tooth.Tooth} is graded 0 to 3.";
            if (tooth.Furcation is < 0 or > 3) return $"Furcation on tooth {tooth.Tooth} is graded 0 to 3.";
        }

        return null;
    }

    private static async Task<Dictionary<Guid, string>> NamesAsync(PmsDbContext database, IEnumerable<Guid?> ids,
        CancellationToken token)
    {
        var wanted = ids.OfType<Guid>().Distinct().ToList();
        return await database.Staff.AsNoTracking().Where(staff => wanted.Contains(staff.Id))
            .ToDictionaryAsync(staff => staff.Id, staff => staff.Name, token);
    }

    private static PerioExamItem Item(PerioExam exam, string examiner) =>
        new(exam.Id, exam.ExaminedAt, examiner, exam.FinalizedAt, Summarize(Teeth(exam.TeethJson)));

    private static IResult Denied(HttpContext context) =>
        ApiProblem.Result(context, 403, "Clinical access is required for perio charting.", "ACCESS_DENIED");
}

internal static class PerioMapping
{
    public static void MapPerio(this ModelBuilder builder)
    {
        builder.Entity<PerioExam>(entity =>
        {
            entity.ToTable("perio_exam", table =>
                table.HasCheckConstraint("ck_perio_exam_final", "(finalized_at IS NULL) = (finalized_by_id IS NULL)"));
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.ExaminerId).HasColumnName("examiner_id");
            entity.Property(item => item.ExaminedAt).HasColumnName("examined_at");
            entity.Property(item => item.TeethJson).HasColumnName("teeth").HasColumnType("jsonb");
            entity.Property(item => item.Notes).HasColumnName("notes").HasMaxLength(2000);
            entity.Property(item => item.FinalizedAt).HasColumnName("finalized_at");
            entity.Property(item => item.FinalizedById).HasColumnName("finalized_by_id");
            entity.MapVersion();
            entity.HasIndex(item => new { item.PatientId, item.ExaminedAt });
            // At most one draft per patient.
            entity.HasIndex(item => item.PatientId).IsUnique().HasFilter("finalized_at IS NULL")
                .HasDatabaseName("ux_perio_exam_one_draft");
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.ExaminerId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.FinalizedById).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
