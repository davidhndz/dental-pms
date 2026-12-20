using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Clinical;

internal static class ChartEndpoints
{
    public static void MapChartEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("").RequireAuthorization("ClinicalRecords").WithTags("Dental chart");
        group.MapGet("/patients/{id:guid}/chart", GetAsync);
        group.MapPost("/patients/{id:guid}/examinations", ExamineAsync);
        group.MapPost("/patients/{id:guid}/findings", CreateFindingAsync);
        group.MapPost("/findings/{id:guid}/amend", AmendFindingAsync);
    }

    private static async Task<IResult> GetAsync(
        Guid id, HttpContext context, PmsDbContext database, CancellationToken cancellationToken, int? tooth = null)
    {
        if (!ClinicalAccess.CanRead(context))
        {
            return Denied(context);
        }

        if (tooth is int selected && !ToothNotation.ValidNumber(selected))
        {
            return ApiProblem.Invalid(context, "Select a tooth: 1 through 32, or A through T.");
        }

        if (!await database.Patients.AnyAsync(item => item.Id == id, cancellationToken))
        {
            return Results.NotFound();
        }

        var examined = await database.ToothExaminations.AsNoTracking().Where(item => item.PatientId == id)
            .GroupBy(item => item.ToothNumber)
            .Select(group => new { number = group.Key, examinedAt = group.Max(item => item.ExaminedAt) })
            .ToListAsync(cancellationToken);
        var findings = database.ToothFindings.AsNoTracking().Where(item => item.PatientId == id);
        var current = await Project(database, findings.Where(item => !item.Resolved &&
            !database.ToothFindings.Any(revision => revision.SupersedesId == item.Id)))
            .ToListAsync(cancellationToken);
        var history = tooth is null ? [] : await Project(database, findings.Where(item => item.ToothNumber == tooth)
            .OrderByDescending(item => item.RecordedAt).ThenBy(item => item.Id).Take(100)).ToListAsync(cancellationToken);
        history = history.OrderByDescending(item => item.RecordedAt).ThenBy(item => item.Id).ToList();
        var planned = await database.TreatmentItems.AsNoTracking().Where(item => item.Plan.PatientId == id &&
                item.ToothNumber != null && (item.Status == TreatmentStatus.Proposed ||
                    item.Status == TreatmentStatus.Accepted || item.Status == TreatmentStatus.Scheduled))
            .OrderBy(item => item.CreatedAt)
            .Select(item => new { item.Id, number = item.ToothNumber, item.Status, item.ProcedureName, item.ProcedureCode, item.Surfaces })
            .ToListAsync(cancellationToken);
        var completed = await database.CompletedProcedures.AsNoTracking().Where(item => item.PatientId == id && item.ToothNumber != null)
            .OrderBy(item => item.CompletedAt)
            .Select(item => new { item.Id, number = item.ToothNumber, Status = TreatmentStatus.Completed, item.ProcedureName, item.ProcedureCode, item.Surfaces })
            .ToListAsync(cancellationToken);
        return Results.Ok(new { examined, current, history, treatments = planned.Concat(completed) });
    }

    private static async Task<IResult> ExamineAsync(
        Guid id, ExaminationRequest request, HttpContext context, PmsDbContext database,
        ResourceRegistry resources, TimeProvider clock, CancellationToken cancellationToken)
    {
        var numbers = request.ToothNumbers;
        if (numbers is null || numbers.Length is < 1 or > 52 || numbers.Any(number => !ToothNotation.ValidNumber(number)) ||
            numbers.Distinct().Count() != numbers.Length)
        {
            return ApiProblem.Invalid(context, "Select distinct teeth: permanent 1 through 32 or primary A through T.");
        }

        var provider = await ClinicalAccess.ProviderIdAsync(context, database, cancellationToken);
        if (provider is null)
        {
            return Denied(context);
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var patient = await PatientEndpoints.LockPatientAsync(id, database, resources, cancellationToken);
        if (patient is null)
        {
            return Results.NotFound();
        }

        if (!patient.Active)
        {
            return Inactive(context);
        }

        var now = clock.GetUtcNow();
        database.ToothExaminations.AddRange(numbers.Select(number => new ToothExamination
        {
            Id = Guid.NewGuid(),
            PatientId = id,
            ProviderId = provider.Value,
            ToothNumber = number,
            ExaminedAt = now
        }));
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(new { toothNumbers = numbers, examinedAt = now });
    }

    private static Task<IResult> CreateFindingAsync(
        Guid id, FindingRequest request, HttpContext context, PmsDbContext database,
        ResourceRegistry resources, TimeProvider clock, CancellationToken cancellationToken)
    {
        return SaveFindingAsync(id, null, request, context, database, resources, clock, cancellationToken);
    }

    private static async Task<IResult> AmendFindingAsync(
        Guid id, FindingRequest request, HttpContext context, PmsDbContext database,
        ResourceRegistry resources, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await ClinicalAccess.ProviderIdAsync(context, database, cancellationToken) is null)
        {
            return Denied(context);
        }

        var patientId = await database.ToothFindings.Where(item => item.Id == id).Select(item => (Guid?)item.PatientId)
            .SingleOrDefaultAsync(cancellationToken);
        return patientId is null ? Results.NotFound() :
            await SaveFindingAsync(patientId.Value, id, request, context, database, resources, clock, cancellationToken);
    }

    private static async Task<IResult> SaveFindingAsync(
        Guid id, Guid? findingId, FindingRequest request, HttpContext context, PmsDbContext database,
        ResourceRegistry resources, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await ClinicalAccess.ProviderIdAsync(context, database, cancellationToken) is null)
        {
            return Denied(context);
        }

        var surfaces = request.Surfaces ?? [];
        if (!ToothNotation.ValidNumber(request.ToothNumber) ||
            (request.Condition is ToothCondition condition && !Enum.IsDefined(condition)) ||
            (request.Condition is null && string.IsNullOrWhiteSpace(request.Note)) ||
            !ToothNotation.ValidSurfaces(request.ToothNumber, surfaces) || !FieldValues.Optional(request.Note, 1000) ||
            (surfaces.Length > 0 && ToothNotation.WholeTooth(request.Condition)) ||
            (request.Resolved && findingId is null) ||
            (request.ImageX is null) != (request.ImageY is null) ||
            (request.ImageX is double x && (x is < 0 or > 1 || request.ImageY is < 0 or > 1 || request.ImageId is null)))
        {
            return ApiProblem.Invalid(context, "Enter a valid tooth, a note or condition, and applicable surfaces.");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var patient = await PatientEndpoints.LockPatientAsync(id, database, resources, cancellationToken);
        if (patient is null)
        {
            return Results.NotFound();
        }

        if (!patient.Active)
        {
            return Inactive(context);
        }

        if (findingId is Guid previousId)
        {
            var previous = await database.ToothFindings.AsNoTracking().SingleAsync(item => item.Id == previousId, cancellationToken);
            if (previous.ToothNumber != request.ToothNumber ||
                (request.Resolved && (previous.Condition != request.Condition || !previous.Surfaces.ToHashSet().SetEquals(surfaces))))
            {
                return ApiProblem.Invalid(context, "A revision must stay on the same tooth. Resolving a finding retains its condition and surfaces.");
            }

            if (previous.Resolved || await database.ToothFindings.AnyAsync(item => item.SupersedesId == previousId, cancellationToken))
            {
                return ApiProblem.Stale(context);
            }
        }

        // An amendment keeps the image and spot it was read from unless the request names a new one.
        if (findingId is Guid source && request.ImageId is null)
        {
            var origin = await database.ToothFindings.AsNoTracking().Where(item => item.Id == source)
                .Select(item => new { item.ImageId, item.ImageX, item.ImageY }).SingleAsync(cancellationToken);
            request = request with { ImageId = origin.ImageId, ImageX = origin.ImageX, ImageY = origin.ImageY };
        }

        if (request.ImageId is Guid imageId &&
            !await database.ClinicalImages.AnyAsync(image => image.Id == imageId && image.PatientId == id, cancellationToken))
        {
            return ApiProblem.Invalid(context, "That image does not belong to this patient.");
        }

        var finding = new ToothFinding
        {
            Id = Guid.NewGuid(),
            PatientId = id,
            ToothNumber = request.ToothNumber,
            Condition = request.Condition,
            Surfaces = surfaces,
            Note = FieldValues.TrimmedOrNull(request.Note),
            AuthorId = ApiProblem.ActorId(context),
            RecordedAt = clock.GetUtcNow(),
            SupersedesId = findingId,
            Resolved = request.Resolved,
            ImageId = request.ImageId,
            ImageX = request.ImageX,
            ImageY = request.ImageY
        };
        database.ToothFindings.Add(finding);
        await database.SaveChangesAsync(cancellationToken);
        var result = await Project(database, database.ToothFindings.Where(item => item.Id == finding.Id)).SingleAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return findingId is null ? Results.Created($"/api/v1/patients/{id}/chart?tooth={finding.ToothNumber}", result) : Results.Ok(result);
    }

    private static IQueryable<FindingResponse> Project(PmsDbContext database, IQueryable<ToothFinding> findings)
    {
        return findings.Select(item => new FindingResponse(item.Id, item.ToothNumber, item.Condition, item.Surfaces, item.Note,
            item.Author.Name, item.RecordedAt, item.SupersedesId, item.Resolved,
            !item.Resolved && !database.ToothFindings.Any(revision => revision.SupersedesId == item.Id), item.ImageId, item.ImageX,
            item.ImageY));
    }

    private static IResult Denied(HttpContext context)
    {
        return ApiProblem.Result(context, 403, "An active clinical provider is required to access the dental chart.", "ACCESS_DENIED");
    }

    private static IResult Inactive(HttpContext context)
    {
        return ApiProblem.Result(context, 409, "The patient is inactive.", "PATIENT_INACTIVE");
    }

    private sealed record ExaminationRequest(int[]? ToothNumbers);
    private sealed record FindingRequest(int ToothNumber, ToothCondition? Condition, ToothSurface[]? Surfaces, string? Note, bool Resolved,
        Guid? ImageId = null, double? ImageX = null, double? ImageY = null);
    private sealed record FindingResponse(Guid Id, int ToothNumber, ToothCondition? Condition, ToothSurface[] Surfaces,
        string? Note, string Author, DateTimeOffset RecordedAt, Guid? SupersedesId, bool Resolved, bool Current, Guid? ImageId = null,
        double? ImageX = null, double? ImageY = null);
}
