using System.Globalization;
using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Treatments;

internal static class TreatmentEndpoints
{
    public static void MapTreatmentEndpoints(this RouteGroupBuilder api)
    {
        var read = api.MapGroup("").RequireAuthorization("ManagePatientDemographics").WithTags("Treatment planning");
        read.MapGet("/patients/{id:guid}/treatment-plans", ListPlansAsync);
        read.MapGet("/treatment-items/unscheduled", WorklistAsync);
        MapDecision(read, "accept", TreatmentStatus.Accepted);
        MapDecision(read, "decline", TreatmentStatus.Declined);
        MapDecision(read, "cancel", TreatmentStatus.Cancelled);

        var clinical = api.MapGroup("").RequireAuthorization("ClinicalRecords").WithTags("Treatment planning");
        clinical.MapGet("/treatment-catalog", ListCatalogAsync);
        clinical.MapPost("/treatment-plans", CreatePlanAsync);
        clinical.MapPost("/treatment-plans/{id:guid}/items", CreateItemAsync);
    }

    private static void MapDecision(RouteGroupBuilder group, string action, TreatmentStatus next)
    {
        group.MapPost($"/treatment-items/{{id:guid}}/{action}",
            (Guid id, TreatmentDecisionRequest request, HttpContext context, TreatmentDecisions decisions,
                CancellationToken cancellationToken) => decisions.RecordAsync(id, next, request, context, cancellationToken));
    }

    private static async Task<IResult> ListPlansAsync(
        Guid id, HttpContext context, PmsDbContext database, CancellationToken cancellationToken)
    {
        if (!await database.Patients.AnyAsync(item => item.Id == id, cancellationToken))
        {
            return Results.NotFound();
        }

        var clinical = await ClinicalAccess.ProviderIdAsync(context, database, cancellationToken) is not null;
        var plans = await database.TreatmentPlans.AsNoTracking().Where(item => item.PatientId == id)
            .OrderByDescending(item => item.CreatedAt).ThenBy(item => item.Id).ToListAsync(cancellationToken);
        var items = await database.TreatmentItems.AsNoTracking().Where(item => item.Plan.PatientId == id)
            .OrderBy(item => item.CreatedAt).ThenBy(item => item.Id).ToListAsync(cancellationToken);
        var links = await database.AppointmentTreatments.AsNoTracking()
            .Where(item => item.Item.Plan.PatientId == id && item.ReleasedAt == null)
            .ToDictionaryAsync(item => item.TreatmentItemId, item => (Guid?)item.AppointmentId, cancellationToken);
        var byPlan = items.ToLookup(item => item.PlanId);
        return Results.Ok(plans.Select(plan => new TreatmentPlanResponse(plan.Id, clinical ? plan.Name : "Treatment plan",
            byPlan[plan.Id].Select(item => ToResponse(item, clinical, links.GetValueOrDefault(item.Id))).ToList())));
    }

    private static async Task<IResult> WorklistAsync(
        PmsDbContext database, CancellationToken cancellationToken, Guid? patientId = null, int page = 1)
    {
        if (page is < 1 or > 10000)
        {
            return Results.BadRequest();
        }

        const int pageSize = 50;
        var rows = await TreatmentWorklist.Query(database, patientId)
            .Skip((page - 1) * pageSize).Take(pageSize + 1).ToListAsync(cancellationToken);
        return Results.Ok(new { items = rows.Take(pageSize), hasMore = rows.Count > pageSize });
    }

    private static async Task<IResult> ListCatalogAsync(
        HttpContext context, PmsDbContext database, CancellationToken cancellationToken, Guid? patientId = null)
    {
        if (await ClinicalAccess.ProviderIdAsync(context, database, cancellationToken) is null)
        {
            return Denied(context);
        }

        var catalog = await database.Procedures.AsNoTracking().Where(item => item.Active)
            .OrderBy(item => item.Name).Take(100).ToListAsync(cancellationToken);
        // With a patient, each fee is the one that patient is charged: their fee schedule's, or the office fee.
        Func<ProcedureCatalogItem, decimal> fee = patientId is Guid id
            ? await FeeLookup.ForPatientAsync(database, id, cancellationToken)
            : procedure => procedure.Fee;
        return Results.Ok(catalog.Select(item => new TreatmentCatalogOption(item.Id, item.Code, item.Name,
            fee(item).ToString("0.00", CultureInfo.InvariantCulture), item.DurationMinutes, item.RequiresTooth, item.RequiresSurface,
            item.Fee.ToString("0.00", CultureInfo.InvariantCulture))));
    }

    private static async Task<IResult> CreatePlanAsync(
        TreatmentPlanRequest request, HttpContext context, PmsDbContext database, ResourceRegistry resources,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!FieldValues.Required(request.Name, 100))
        {
            return ApiProblem.Invalid(context, "Enter a name of up to 100 characters.");
        }

        var provider = await ClinicalAccess.ProviderIdAsync(context, database, cancellationToken);
        if (provider is null)
        {
            return Denied(context);
        }

        await using var transaction = await database.BeginSchedulingWriteAsync(cancellationToken);
        var patient = await PatientEndpoints.LockPatientAsync(request.PatientId, database, resources, cancellationToken);
        if (patient is null)
        {
            return Results.NotFound();
        }

        if (!patient.Active)
        {
            return Inactive(context);
        }

        var plan = new TreatmentPlan { Id = Guid.NewGuid(), PatientId = patient.Id, ProviderId = provider.Value, Name = request.Name.Trim() };
        plan.Initialize(ApiProblem.ActorId(context), clock.GetUtcNow());
        database.TreatmentPlans.Add(plan);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Results.Created($"/api/v1/patients/{patient.Id}/treatment-plans", new TreatmentPlanResponse(plan.Id, plan.Name, []));
    }

    private static async Task<IResult> CreateItemAsync(
        Guid id, TreatmentItemRequest request, HttpContext context, PmsDbContext database, ResourceRegistry resources,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await ClinicalAccess.ProviderIdAsync(context, database, cancellationToken) is null)
        {
            return Denied(context);
        }

        var plan = await database.TreatmentPlans.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (plan is null)
        {
            return Results.NotFound();
        }

        await using var transaction = await database.BeginSchedulingWriteAsync(cancellationToken);
        var patient = await PatientEndpoints.LockPatientAsync(plan.PatientId, database, resources, cancellationToken);
        if (patient is null || !patient.Active)
        {
            return Inactive(context);
        }

        var surfaces = request.Surfaces ?? [];
        var procedure = await database.Procedures.AsNoTracking().SingleOrDefaultAsync(
            item => item.Id == request.CatalogId && item.Active, cancellationToken);
        if (procedure is null || (request.ToothNumber is int tooth && !ToothNotation.ValidNumber(tooth)) ||
            (procedure.RequiresTooth && request.ToothNumber is null) || (procedure.RequiresSurface && surfaces.Length == 0) ||
            !ToothNotation.ValidSurfaces(request.ToothNumber, surfaces))
        {
            return ApiProblem.Invalid(context, "Select an active procedure and supply its required tooth and applicable surfaces.");
        }

        if (request.FindingId is Guid findingId && !await database.ToothFindings.AnyAsync(finding =>
            finding.Id == findingId && finding.PatientId == plan.PatientId && finding.ToothNumber == request.ToothNumber &&
            !finding.Resolved && !database.ToothFindings.Any(revision => revision.SupersedesId == finding.Id), cancellationToken))
        {
            return ApiProblem.Invalid(context, "The finding must be current and belong to this patient and tooth.");
        }

        var row = new TreatmentItem
        {
            Id = Guid.NewGuid(),
            PlanId = plan.Id,
            CatalogId = procedure.Id,
            ProcedureName = procedure.Name,
            ProcedureCode = CdtCodes.Resolve(procedure.Code, request.ToothNumber, surfaces),
            ToothNumber = request.ToothNumber,
            Surfaces = surfaces,
            FindingId = request.FindingId,
            QuotedFee = (await FeeLookup.ForPatientAsync(database, plan.PatientId, cancellationToken))(procedure),
            DurationMinutes = procedure.DurationMinutes
        };
        row.Initialize(ApiProblem.ActorId(context), clock.GetUtcNow());
        database.TreatmentItems.Add(row);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Results.Created($"/api/v1/patients/{patient.Id}/treatment-plans", ToResponse(row, true, null));
    }

    internal static TreatmentItemResponse ToResponse(TreatmentItem item, bool clinical, Guid? appointmentId)
    {
        return new TreatmentItemResponse(item.Id, item.ProcedureName, item.DurationMinutes, item.Status, item.Version,
            clinical ? item.ToothNumber : null, clinical ? item.Surfaces : [], clinical ? item.FindingId : null,
            clinical ? item.QuotedFee.ToString("0.00", CultureInfo.InvariantCulture) : null, appointmentId, item.CatalogId,
            item.ProcedureCode);
    }

    private static IResult Denied(HttpContext context)
    {
        return ApiProblem.Result(context, 403, "An active clinical provider is required to propose treatment.", "ACCESS_DENIED");
    }

    internal static IResult Inactive(HttpContext context)
    {
        return ApiProblem.Result(context, 409, "The patient is inactive.", "PATIENT_INACTIVE");
    }
}
