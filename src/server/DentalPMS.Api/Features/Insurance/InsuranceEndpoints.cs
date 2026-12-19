using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Insurance;

public sealed record CarrierRequest(string Name, string? PayerId, string? Phone, bool Active, Guid? ExpectedVersion);
public sealed record CarrierResponse(Guid Id, string Name, string? PayerId, string? Phone, bool Active, Guid Version);
public sealed record LimitDto(string Label, string Codes, int Count, int Months);
public sealed record PlanRequest(Guid CarrierId, string Name, string? GroupNumber, decimal AnnualMaximum, decimal Deductible,
    int PreventivePercent, int BasicPercent, int MajorPercent, Guid? FeeScheduleId, LimitDto[]? Limits, bool Active,
    Guid? ExpectedVersion);
public sealed record PlanResponse(Guid Id, Guid CarrierId, string CarrierName, string Name, string? GroupNumber,
    decimal AnnualMaximum, decimal Deductible, int PreventivePercent, int BasicPercent, int MajorPercent, Guid? FeeScheduleId,
    IReadOnlyList<LimitDto> Limits, bool Active, Guid Version);
public sealed record CoverageRequest(Guid PlanId, CoverageRank Rank, SubscriberRelationship Relationship,
    string? SubscriberName, DateOnly? SubscriberBirthDate, string MemberId, DateOnly? EffectiveFrom, decimal UsedThisYear,
    decimal DeductibleMet, Guid? ExpectedVersion);
public sealed record CoverageResponse(Guid Id, CoverageRank Rank, PlanResponse Plan, SubscriberRelationship Relationship,
    string SubscriberName, DateOnly? SubscriberBirthDate, string MemberId, DateOnly? EffectiveFrom, decimal UsedThisYear,
    decimal MaximumLeft, decimal DeductibleMet, decimal DeductibleLeft, Guid Version);

internal static class InsuranceEndpoints
{
    public static void MapInsuranceEndpoints(this RouteGroupBuilder api)
    {
        var read = api.MapGroup("").RequireAuthorization("ManagePatientDemographics").WithTags("Insurance");
        read.MapGet("/insurance/carriers", ListCarriersAsync);
        read.MapGet("/insurance/plans", ListPlansAsync);
        read.MapGet("/patients/{id:guid}/coverage", ListCoverageAsync);
        read.MapGet("/patients/{id:guid}/treatment-estimates", TreatmentEstimateEndpoint.EstimateAsync);

        // Front desk and administrators keep insurance up to date.
        var write = api.MapGroup("").RequireAuthorization("RecordPayments").WithTags("Insurance");
        write.MapPost("/insurance/carriers", (CarrierRequest request, HttpContext context, PmsDbContext database, TimeProvider clock,
            CancellationToken token) => SaveCarrierAsync(null, request, context, database, clock, token));
        write.MapPut("/insurance/carriers/{id:guid}", (Guid id, CarrierRequest request, HttpContext context, PmsDbContext database,
            TimeProvider clock, CancellationToken token) => SaveCarrierAsync(id, request, context, database, clock, token));
        write.MapPost("/insurance/plans", (PlanRequest request, HttpContext context, PmsDbContext database, TimeProvider clock,
            CancellationToken token) => SavePlanAsync(null, request, context, database, clock, token));
        write.MapPut("/insurance/plans/{id:guid}", (Guid id, PlanRequest request, HttpContext context, PmsDbContext database,
            TimeProvider clock, CancellationToken token) => SavePlanAsync(id, request, context, database, clock, token));
        write.MapPost("/patients/{id:guid}/coverage", AddCoverageAsync);
        write.MapPut("/coverage/{id:guid}", UpdateCoverageAsync);
        write.MapPost("/coverage/{id:guid}/end", EndCoverageAsync);
    }

    // ---- Carriers ------------------------------------------------------------------------------------------------------

    private static async Task<IResult> ListCarriersAsync(PmsDbContext database, CancellationToken token)
    {
        var carriers = await database.InsuranceCarriers.AsNoTracking().OrderBy(item => item.Name).ToListAsync(token);
        return Results.Ok(carriers.Select(Carrier));
    }

    private static async Task<IResult> SaveCarrierAsync(Guid? id, CarrierRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        if (!FieldValues.Required(request.Name, 100) || !FieldValues.Optional(request.PayerId, 20) ||
            !FieldValues.Optional(request.Phone, 30))
            return ApiProblem.Invalid(context, "Enter a carrier name; the payer ID and phone are optional.");

        var name = request.Name.Trim();
        if (await database.InsuranceCarriers.AnyAsync(item => item.Name == name && item.Id != id, token))
            return ApiProblem.Result(context, 409, "Another carrier already has this name.", "DUPLICATE_NAME");

        var carrier = id is null
            ? new InsuranceCarrier { Id = Guid.NewGuid(), Name = name }
            : await database.InsuranceCarriers.SingleOrDefaultAsync(item => item.Id == id, token);
        if (carrier is null) return Results.NotFound();
        if (Stamp(carrier, id is null, request.ExpectedVersion, context, clock) is { } stale) return stale;
        if (id is null) database.InsuranceCarriers.Add(carrier);

        carrier.Name = name;
        carrier.PayerId = FieldValues.TrimmedOrNull(request.PayerId)?.ToUpperInvariant();
        carrier.Phone = FieldValues.TrimmedOrNull(request.Phone);
        carrier.Active = request.Active;
        await database.SaveChangesAsync(token);
        return id is null ? Results.Created($"/api/v1/insurance/carriers/{carrier.Id}", Carrier(carrier)) : Results.Ok(Carrier(carrier));
    }

    // ---- Plans ---------------------------------------------------------------------------------------------------------

    private static async Task<IResult> ListPlansAsync(PmsDbContext database, CancellationToken token)
    {
        var plans = await database.InsurancePlans.AsNoTracking().Include(item => item.Carrier)
            .OrderBy(item => item.Carrier.Name).ThenBy(item => item.Name).ToListAsync(token);
        return Results.Ok(plans.Select(Plan));
    }

    private static async Task<IResult> SavePlanAsync(Guid? id, PlanRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var limits = request.Limits ?? [];
        int[] percents = [request.PreventivePercent, request.BasicPercent, request.MajorPercent];
        if (!FieldValues.Required(request.Name, 100) || !FieldValues.Optional(request.GroupNumber, 40) ||
            request.AnnualMaximum is < 0 or > 100000 || request.Deductible is < 0 or > 10000 ||
            percents.Any(value => value is < 0 or > 100) || limits.Length > 20 ||
            limits.Any(limit => !FieldValues.Required(limit.Label, 60) || !FieldValues.Required(limit.Codes, 200) ||
                limit.Count is < 1 or > 50 || limit.Months is < 1 or > 120 ||
                limit.Codes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Any(code => !Treatments.CdtCodes.Valid(code.ToUpperInvariant()))))
        {
            return ApiProblem.Invalid(context,
                "Enter a plan name, amounts up to 100,000, percentages from 0 to 100, and limits with valid procedure codes.");
        }

        if (!await database.InsuranceCarriers.AnyAsync(item => item.Id == request.CarrierId, token) ||
            (request.FeeScheduleId is Guid schedule && !await database.FeeSchedules.AnyAsync(item => item.Id == schedule, token)))
            return ApiProblem.Invalid(context, "Choose an existing carrier and fee schedule.");

        var name = request.Name.Trim();
        if (await database.InsurancePlans.AnyAsync(item => item.CarrierId == request.CarrierId && item.Name == name && item.Id != id, token))
            return ApiProblem.Result(context, 409, "This carrier already has a plan with this name.", "DUPLICATE_NAME");

        var plan = id is null
            ? new InsurancePlan { Id = Guid.NewGuid(), Name = name }
            : await database.InsurancePlans.SingleOrDefaultAsync(item => item.Id == id, token);
        if (plan is null) return Results.NotFound();
        if (Stamp(plan, id is null, request.ExpectedVersion, context, clock) is { } stale) return stale;
        if (id is null) database.InsurancePlans.Add(plan);

        plan.CarrierId = request.CarrierId;
        plan.Name = name;
        plan.GroupNumber = FieldValues.TrimmedOrNull(request.GroupNumber);
        plan.AnnualMaximum = request.AnnualMaximum;
        plan.Deductible = request.Deductible;
        plan.PreventivePercent = request.PreventivePercent;
        plan.BasicPercent = request.BasicPercent;
        plan.MajorPercent = request.MajorPercent;
        plan.FeeScheduleId = request.FeeScheduleId;
        plan.Active = request.Active;
        plan.Limits = limits.Select(limit => new FrequencyLimit
        {
            Label = limit.Label.Trim(),
            Codes = string.Join(",", limit.Codes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(code => code.ToUpperInvariant())),
            Count = limit.Count,
            Months = limit.Months
        }).ToList();
        await database.SaveChangesAsync(token);
        await database.Entry(plan).Reference(item => item.Carrier).LoadAsync(token);
        return id is null ? Results.Created($"/api/v1/insurance/plans/{plan.Id}", Plan(plan)) : Results.Ok(Plan(plan));
    }

    // ---- Patient coverage ----------------------------------------------------------------------------------------------

    private static async Task<IResult> ListCoverageAsync(Guid id, PmsDbContext database, CancellationToken token)
    {
        if (!await database.Patients.AnyAsync(item => item.Id == id, token)) return Results.NotFound();
        var coverages = await Current(database, id).ToListAsync(token);
        return Results.Ok(coverages.OrderBy(item => item.Rank).Select(Coverage));
    }

    private static async Task<IResult> AddCoverageAsync(Guid id, CoverageRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var patient = await database.Patients.SingleOrDefaultAsync(item => item.Id == id, token);
        if (patient is null) return Results.NotFound();
        var plan = await database.InsurancePlans.Include(item => item.Carrier)
            .SingleOrDefaultAsync(item => item.Id == request.PlanId && item.Active, token);
        if (plan is null || Problem(request, plan) is { } problem)
            return ApiProblem.Invalid(context, plan is null ? "Choose an active insurance plan." : Problem(request, plan)!);

        // Adding coverage at a rank replaces the coverage that held it; the old one is kept as ended.
        var now = clock.GetUtcNow();
        var actor = ApiProblem.ActorId(context);
        foreach (var old in await database.PatientCoverages
                     .Where(item => item.PatientId == id && item.Rank == request.Rank && item.EndedAt == null).ToListAsync(token))
        {
            old.EndedAt = now;
            old.MarkChanged(actor, now);
        }

        await database.SaveChangesAsync(token);
        var coverage = new PatientCoverage
        {
            Id = Guid.NewGuid(),
            PatientId = id,
            PlanId = plan.Id,
            SubscriberName = "",
            MemberId = ""
        };
        coverage.Initialize(actor, now);
        Apply(coverage, request, $"{patient.FirstName} {patient.LastName}", patient.BirthDate);
        database.PatientCoverages.Add(coverage);
        await database.SaveChangesAsync(token);
        var saved = await Current(database, id).SingleAsync(item => item.Id == coverage.Id, token);
        return Results.Created($"/api/v1/coverage/{coverage.Id}", Coverage(saved));
    }

    private static async Task<IResult> UpdateCoverageAsync(Guid id, CoverageRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var coverage = await database.PatientCoverages.SingleOrDefaultAsync(item => item.Id == id && item.EndedAt == null, token);
        if (coverage is null) return Results.NotFound();
        var plan = await database.InsurancePlans.SingleOrDefaultAsync(item => item.Id == request.PlanId, token);
        if (plan is null || Problem(request, plan) is not null)
            return ApiProblem.Invalid(context, plan is null ? "Choose an insurance plan." : Problem(request, plan)!);
        if (request.ExpectedVersion != coverage.Version) return ApiProblem.Stale(context);
        if (request.Rank != coverage.Rank && await database.PatientCoverages.AnyAsync(item =>
                item.PatientId == coverage.PatientId && item.Rank == request.Rank && item.EndedAt == null, token))
            return ApiProblem.Result(context, 409, "The patient already has coverage at that rank.", "RANK_TAKEN");

        var patient = await database.Patients.AsNoTracking().SingleAsync(item => item.Id == coverage.PatientId, token);
        coverage.PlanId = plan.Id;
        Apply(coverage, request, $"{patient.FirstName} {patient.LastName}", patient.BirthDate);
        coverage.MarkChanged(ApiProblem.ActorId(context), clock.GetUtcNow());
        await database.SaveChangesAsync(token);
        var saved = await Current(database, coverage.PatientId).SingleAsync(item => item.Id == coverage.Id, token);
        return Results.Ok(Coverage(saved));
    }

    private static async Task<IResult> EndCoverageAsync(Guid id, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token)
    {
        var coverage = await database.PatientCoverages.SingleOrDefaultAsync(item => item.Id == id && item.EndedAt == null, token);
        if (coverage is null) return Results.NotFound();
        var now = clock.GetUtcNow();
        coverage.EndedAt = now;
        coverage.MarkChanged(ApiProblem.ActorId(context), now);
        // When the primary ends, a current secondary moves up so the patient keeps the coverage they still have.
        if (coverage.Rank == CoverageRank.Primary)
        {
            await database.SaveChangesAsync(token);
            var secondary = await database.PatientCoverages.SingleOrDefaultAsync(item =>
                item.PatientId == coverage.PatientId && item.Rank == CoverageRank.Secondary && item.EndedAt == null, token);
            if (secondary is not null)
            {
                secondary.Rank = CoverageRank.Primary;
                secondary.MarkChanged(ApiProblem.ActorId(context), now);
            }
        }

        await database.SaveChangesAsync(token);
        return Results.NoContent();
    }

    private static string? Problem(CoverageRequest request, InsurancePlan plan)
    {
        if (!Enum.IsDefined(request.Rank) || !Enum.IsDefined(request.Relationship))
            return "Choose primary or secondary and the patient's relationship to the subscriber.";
        if (!FieldValues.Required(request.MemberId, 40))
            return "Enter the member ID from the insurance card.";
        if (request.Relationship != SubscriberRelationship.Self && !FieldValues.Required(request.SubscriberName, 200))
            return "Enter the subscriber's name when the patient is not the subscriber.";
        if (request.UsedThisYear < 0 || request.DeductibleMet < 0 || request.UsedThisYear > plan.AnnualMaximum ||
            request.DeductibleMet > plan.Deductible)
            return "Benefits used cannot be negative or more than the plan's annual maximum and deductible.";
        return null;
    }

    private static void Apply(PatientCoverage coverage, CoverageRequest request, string patientName, DateOnly patientBirth)
    {
        var self = request.Relationship == SubscriberRelationship.Self;
        coverage.Rank = request.Rank;
        coverage.Relationship = request.Relationship;
        coverage.SubscriberName = self ? patientName : request.SubscriberName!.Trim();
        coverage.SubscriberBirthDate = self ? patientBirth : request.SubscriberBirthDate;
        coverage.MemberId = request.MemberId.Trim().ToUpperInvariant();
        coverage.EffectiveFrom = request.EffectiveFrom;
        coverage.UsedThisYear = request.UsedThisYear;
        coverage.DeductibleMet = request.DeductibleMet;
    }

    // ---- Helpers -------------------------------------------------------------------------------------------------------

    private static IQueryable<PatientCoverage> Current(PmsDbContext database, Guid patientId) =>
        database.PatientCoverages.AsNoTracking().Include(item => item.Plan).ThenInclude(plan => plan.Carrier)
            .Where(item => item.PatientId == patientId && item.EndedAt == null);

    private static IResult? Stamp(Shared.VersionedRecord record, bool created, Guid? expected, HttpContext context, TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        if (created)
        {
            record.Initialize(ApiProblem.ActorId(context), now);
            return null;
        }

        if (expected != record.Version) return ApiProblem.Stale(context);
        record.MarkChanged(ApiProblem.ActorId(context), now);
        return null;
    }

    private static CarrierResponse Carrier(InsuranceCarrier item) =>
        new(item.Id, item.Name, item.PayerId, item.Phone, item.Active, item.Version);

    internal static PlanResponse Plan(InsurancePlan item) =>
        new(item.Id, item.CarrierId, item.Carrier.Name, item.Name, item.GroupNumber, item.AnnualMaximum, item.Deductible,
            item.PreventivePercent, item.BasicPercent, item.MajorPercent, item.FeeScheduleId,
            item.Limits.Select(limit => new LimitDto(limit.Label, limit.Codes, limit.Count, limit.Months)).ToList(),
            item.Active, item.Version);

    private static CoverageResponse Coverage(PatientCoverage item) =>
        new(item.Id, item.Rank, Plan(item.Plan), item.Relationship, item.SubscriberName, item.SubscriberBirthDate, item.MemberId,
            item.EffectiveFrom, item.UsedThisYear, Math.Max(0, item.Plan.AnnualMaximum - item.UsedThisYear), item.DeductibleMet,
            Math.Max(0, item.Plan.Deductible - item.DeductibleMet), item.Version);
}
