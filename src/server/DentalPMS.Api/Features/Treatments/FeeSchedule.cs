using System.Globalization;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Treatments;

/// <summary>
/// A set of fees that replaces the office fee for the patients assigned to it, such as an insurer's contracted fees.
/// A procedure with no entry in the schedule keeps the office fee from the catalog.
/// </summary>
public sealed class FeeSchedule : VersionedRecord
{
    public Guid Id { get; init; }
    public required string Name { get; set; }
    public bool Active { get; set; } = true;
    public List<FeeScheduleEntry> Entries { get; init; } = [];
}

public sealed class FeeScheduleEntry
{
    public Guid ScheduleId { get; init; }
    public Guid ProcedureId { get; init; }
    public decimal Fee { get; set; }
}

internal static class FeeScheduleMapping
{
    public static void MapFeeSchedules(this ModelBuilder builder)
    {
        builder.Entity<FeeSchedule>(entity =>
        {
            entity.ToTable("fee_schedule");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.Name).HasColumnName("name").HasMaxLength(100);
            entity.Property(item => item.Active).HasColumnName("active");
            entity.HasIndex(item => item.Name).IsUnique().HasDatabaseName("ux_fee_schedule_name");
            entity.HasMany(item => item.Entries).WithOne().HasForeignKey(item => item.ScheduleId).OnDelete(DeleteBehavior.Cascade);
            entity.MapVersion();
        });
        builder.Entity<FeeScheduleEntry>(entity =>
        {
            entity.ToTable("fee_schedule_entry", table => table.HasCheckConstraint("ck_fee_schedule_fee", "fee >= 0"));
            entity.HasKey(item => new { item.ScheduleId, item.ProcedureId });
            entity.Property(item => item.ScheduleId).HasColumnName("schedule_id");
            entity.Property(item => item.ProcedureId).HasColumnName("procedure_id");
            entity.Property(item => item.Fee).HasColumnName("fee").HasPrecision(12, 2);
            entity.HasOne<ProcedureCatalogItem>().WithMany().HasForeignKey(item => item.ProcedureId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

/// <summary>The fee a patient is charged for each procedure: their fee schedule's fee, or the office fee.</summary>
internal static class FeeLookup
{
    public static async Task<Func<ProcedureCatalogItem, decimal>> ForPatientAsync(
        PmsDbContext database, Guid patientId, CancellationToken token)
    {
        // The patient's own schedule wins; otherwise their primary insurance plan's contracted fees.
        var scheduleId = await database.Patients.Where(patient => patient.Id == patientId)
            .Select(patient => patient.FeeScheduleId).SingleOrDefaultAsync(token) ??
            await database.PatientCoverages.Where(item => item.PatientId == patientId && item.EndedAt == null &&
                    item.Rank == Insurance.CoverageRank.Primary && item.Plan.Active)
                .Select(item => item.Plan.FeeScheduleId).SingleOrDefaultAsync(token);
        if (scheduleId is null) return procedure => procedure.Fee;
        var fees = await database.FeeScheduleEntries.AsNoTracking()
            .Where(entry => entry.ScheduleId == scheduleId && database.FeeSchedules.Any(schedule => schedule.Id == entry.ScheduleId && schedule.Active))
            .ToDictionaryAsync(entry => entry.ProcedureId, entry => entry.Fee, token);
        return procedure => fees.TryGetValue(procedure.Id, out var fee) ? fee : procedure.Fee;
    }
}

public sealed record FeeScheduleEntryDto(Guid ProcedureId, string Fee);
public sealed record FeeScheduleResponse(Guid Id, string Name, bool Active, Guid Version, IReadOnlyList<FeeScheduleEntryDto> Entries);
public sealed record FeeScheduleRequest(string Name, bool Active, FeeScheduleEntryDto[]? Entries, Guid? ExpectedVersion);
public sealed record PatientFeeScheduleRequest(Guid? FeeScheduleId);

internal static class FeeScheduleEndpoints
{
    public static void MapFeeSchedules(this RouteGroupBuilder api)
    {
        api.MapGet("/fee-schedules", ListAsync).RequireAuthorization().WithTags("Fee schedules");
        var admin = api.MapGroup("/fee-schedules").RequireAuthorization("ManagePractice").WithTags("Fee schedules");
        admin.MapPost("", (FeeScheduleRequest request, HttpContext context, PmsDbContext database, TimeProvider clock, CancellationToken token) =>
            SaveAsync(null, request, context, database, clock, token));
        admin.MapPut("/{id:guid}", (Guid id, FeeScheduleRequest request, HttpContext context, PmsDbContext database, TimeProvider clock, CancellationToken token) =>
            SaveAsync(id, request, context, database, clock, token));
        api.MapPut("/patients/{id:guid}/fee-schedule", AssignAsync).RequireAuthorization("RecordPayments").WithTags("Fee schedules");
    }

    private static async Task<IResult> ListAsync(PmsDbContext database, CancellationToken token)
    {
        var schedules = await database.FeeSchedules.AsNoTracking().Include(item => item.Entries)
            .OrderBy(item => item.Name).ToListAsync(token);
        return Results.Ok(schedules.Select(ToResponse));
    }

    private static async Task<IResult> SaveAsync(
        Guid? id, FeeScheduleRequest request, HttpContext context, PmsDbContext database, TimeProvider clock,
        CancellationToken token)
    {
        var entries = request.Entries ?? [];
        var parsed = new List<(Guid ProcedureId, decimal Fee)>();
        foreach (var entry in entries)
        {
            if (!decimal.TryParse(entry.Fee, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var fee) ||
                fee is < 0 or > 9999999999.99m || decimal.Round(fee, 2) != fee)
            {
                return ApiProblem.Invalid(context, "Enter each fee as a USD amount such as 125.00.");
            }

            parsed.Add((entry.ProcedureId, fee));
        }

        var procedureIds = parsed.Select(item => item.ProcedureId).ToArray();
        if (!FieldValues.Required(request.Name, 100) || procedureIds.Distinct().Count() != procedureIds.Length ||
            await database.Procedures.CountAsync(item => procedureIds.Contains(item.Id), token) != procedureIds.Length)
        {
            return ApiProblem.Invalid(context, "Enter a name and at most one fee for each procedure in the catalog.");
        }

        var name = request.Name.Trim();
        if (await database.FeeSchedules.AnyAsync(item => item.Name == name && item.Id != id, token))
        {
            return ApiProblem.Result(context, 409, "Another fee schedule already has this name.", "DUPLICATE_NAME");
        }

        var schedule = id is null
            ? new FeeSchedule { Id = Guid.NewGuid(), Name = name }
            : await database.FeeSchedules.Include(item => item.Entries).SingleOrDefaultAsync(item => item.Id == id, token);
        if (schedule is null)
        {
            return Results.NotFound();
        }

        var now = clock.GetUtcNow();
        if (id is null)
        {
            schedule.Initialize(ApiProblem.ActorId(context), now);
            database.FeeSchedules.Add(schedule);
        }
        else if (request.ExpectedVersion != schedule.Version)
        {
            return ApiProblem.Stale(context);
        }
        else
        {
            schedule.MarkChanged(ApiProblem.ActorId(context), now);
        }

        schedule.Name = name;
        schedule.Active = request.Active;
        database.FeeScheduleEntries.RemoveRange(schedule.Entries);
        schedule.Entries.Clear();
        schedule.Entries.AddRange(parsed.Select(item => new FeeScheduleEntry
        {
            ScheduleId = schedule.Id,
            ProcedureId = item.ProcedureId,
            Fee = item.Fee
        }));
        await database.SaveChangesAsync(token);
        var response = ToResponse(schedule);
        return id is null ? Results.Created($"/api/v1/fee-schedules/{schedule.Id}", response) : Results.Ok(response);
    }

    private static async Task<IResult> AssignAsync(
        Guid id, PatientFeeScheduleRequest request, HttpContext context, PmsDbContext database, TimeProvider clock,
        CancellationToken token)
    {
        var patient = await database.Patients.SingleOrDefaultAsync(item => item.Id == id, token);
        if (patient is null)
        {
            return Results.NotFound();
        }

        if (request.FeeScheduleId is Guid scheduleId &&
            !await database.FeeSchedules.AnyAsync(item => item.Id == scheduleId && item.Active, token))
        {
            return ApiProblem.Invalid(context, "Choose an active fee schedule, or none for office fees.");
        }

        patient.FeeScheduleId = request.FeeScheduleId;
        patient.MarkChanged(ApiProblem.ActorId(context), clock.GetUtcNow());
        await database.SaveChangesAsync(token);
        return Results.Ok(new { feeScheduleId = patient.FeeScheduleId });
    }

    private static FeeScheduleResponse ToResponse(FeeSchedule schedule) =>
        new(schedule.Id, schedule.Name, schedule.Active, schedule.Version,
            schedule.Entries.Select(entry => new FeeScheduleEntryDto(entry.ProcedureId,
                entry.Fee.ToString("0.00", CultureInfo.InvariantCulture))).ToList());
}
