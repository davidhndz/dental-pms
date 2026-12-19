using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Patients;

internal static class PatientEndpoints
{
    public static void MapPatientEndpoints(this RouteGroupBuilder api)
    {
        var patients = api.MapGroup("/patients").RequireAuthorization("ManagePatientDemographics").WithTags("Patients");
        patients.MapGet("", SearchAsync);
        patients.MapPost("", CreateAsync);
        patients.MapGet("/{id:guid}", GetAsync);
        patients.MapPut("/{id:guid}", UpdateAsync);
        patients.MapPost("/{id:guid}/deactivate", DeactivateAsync);
        patients.MapGet("/{id:guid}/medical-history", MedicalHistoryEndpoints.ListAsync);
        patients.MapPost("/{id:guid}/medical-history", MedicalHistoryEndpoints.CreateAsync);
        patients.MapPut("/{id:guid}/medical-history/{entryId:guid}", MedicalHistoryEndpoints.AmendAsync);
    }

    private static async Task<IResult> SearchAsync(
        PmsDbContext database, HttpContext context, CancellationToken cancellationToken,
        string? search = null, bool includeInactive = false, int page = 1, int pageSize = 25)
    {
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100 || !FieldValues.Optional(search, 100))
        {
            return ApiProblem.Invalid(context, "Enter a search up to 100 characters and a valid page.");
        }

        var patients = database.Patients.AsNoTracking().Where(patient => includeInactive || patient.Active);
        if (!string.IsNullOrWhiteSpace(search))
        {
            foreach (var term in PatientSearch.Normalize(search).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                patients = patients.Where(patient => patient.SearchName.Contains(term) || patient.PatientNumber.Contains(term));
            }
        }

        var total = await patients.CountAsync(cancellationToken);
        var items = await patients.OrderBy(patient => patient.LastName).ThenBy(patient => patient.FirstName)
            .ThenBy(patient => patient.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(patient => new PatientSummary(patient.Id, patient.PatientNumber, patient.FirstName, patient.LastName,
                patient.BirthDate, patient.Phone, patient.PrimaryProvider == null ? null : patient.PrimaryProvider.DisplayName,
                patient.Active))
            .ToListAsync(cancellationToken);
        return Results.Ok(new PatientSearchResponse(items, page, pageSize, total));
    }

    private static async Task<IResult> GetAsync(Guid id, PmsDbContext database, CancellationToken cancellationToken)
    {
        var patient = await database.Patients.AsNoTracking().Include(item => item.PrimaryProvider)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        return patient is null ? Results.NotFound() : Results.Ok(ToResponse(patient));
    }

    private static async Task<IResult> CreateAsync(
        PatientRequest request, HttpContext context, PmsDbContext database, ResourceRegistry resources,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        var invalid = await ValidateAsync(request, null, context, database, clock, cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        var patientId = Guid.NewGuid();
        var resource = resources.Create("Patient");
        var patient = new Patient
        {
            Id = patientId,
            ResourceId = resource.Id,
            Resource = resource,
            PatientNumber = $"P-{patientId:N}"[..18].ToUpperInvariant(),
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            SearchName = ""
        };
        ApplyFields(patient, request);
        patient.Initialize(ApiProblem.ActorId(context), clock.GetUtcNow());
        database.Patients.Add(patient);
        await database.SaveChangesAsync(cancellationToken);
        await database.Entry(patient).Reference(item => item.PrimaryProvider).LoadAsync(cancellationToken);
        return Results.Created($"/api/v1/patients/{patient.Id}", ToResponse(patient));
    }

    private static async Task<IResult> UpdateAsync(
        Guid id, PatientRequest request, HttpContext context, PmsDbContext database, ResourceRegistry resources,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        await using var transaction = await database.BeginSchedulingWriteAsync(cancellationToken);
        var patient = await LockPatientAsync(id, database, resources, cancellationToken);
        if (patient is null)
        {
            return Results.NotFound();
        }

        if (patient.Version != request.ExpectedVersion)
        {
            return ApiProblem.Stale(context);
        }

        var invalid = await ValidateAsync(request, patient.PrimaryProviderId, context, database, clock, cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        ApplyFields(patient, request);
        patient.MarkChanged(ApiProblem.ActorId(context), clock.GetUtcNow());
        await database.SaveChangesAsync(cancellationToken);
        await database.Entry(patient).Reference(item => item.PrimaryProvider).LoadAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(ToResponse(patient));
    }

    private static async Task<IResult> DeactivateAsync(
        Guid id, PatientDeactivateRequest request, HttpContext context, PmsDbContext database,
        ResourceRegistry resources, TimeProvider clock, CancellationToken cancellationToken)
    {
        await using var transaction = await database.BeginSchedulingWriteAsync(cancellationToken);
        var patient = await LockPatientAsync(id, database, resources, cancellationToken);
        if (patient is null)
        {
            return Results.NotFound();
        }

        if (!patient.Active)
        {
            return Results.NoContent();
        }

        if (patient.Version != request.ExpectedVersion)
        {
            return ApiProblem.Stale(context);
        }

        var now = clock.GetUtcNow();
        if (await BookingConfiguration.UpcomingFor(database, patient.ResourceId, now).AnyAsync(cancellationToken))
        {
            return BookingConfiguration.HasBookings(context);
        }

        patient.Deactivate();
        patient.MarkChanged(ApiProblem.ActorId(context), now);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Results.NoContent();
    }

    internal static async Task<Patient?> LockPatientAsync(
        Guid id, PmsDbContext database, ResourceRegistry resources, CancellationToken cancellationToken)
    {
        var resourceId = await database.Patients.Where(patient => patient.Id == id)
            .Select(patient => (Guid?)patient.ResourceId).SingleOrDefaultAsync(cancellationToken);
        if (resourceId is null)
        {
            return null;
        }

        await resources.LockAsync(resourceId.Value, cancellationToken);
        return await database.Patients.Include(patient => patient.Resource)
            .SingleAsync(patient => patient.Id == id, cancellationToken);
    }

    private static async Task<IResult?> ValidateAsync(
        PatientRequest request, Guid? previousProviderId, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken cancellationToken)
    {
        var timezoneId = await database.Practice.Select(practice => practice.Timezone).SingleOrDefaultAsync(cancellationToken);
        var timezone = timezoneId is not null && TimeZoneInfo.TryFindSystemTimeZoneById(timezoneId, out var practiceZone)
            ? practiceZone : TimeZoneInfo.Utc;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), timezone).DateTime);

        if (!FieldValues.Required(request.FirstName, 100) || !FieldValues.Required(request.LastName, 100) ||
            request.BirthDate == default || request.BirthDate > today || !FieldValues.Optional(request.Phone, 40) ||
            !FieldValues.Email(request.Email) || !FieldValues.Optional(request.ResponsibleParty, 200) ||
            !FieldValues.Optional(request.InsuranceCarrier, 100) || !FieldValues.Optional(request.InsuranceMemberReference, 80))
        {
            return ApiProblem.Invalid(context, "Enter a name, a birth date through today and valid contact or insurance details.");
        }

        if (request.PrimaryProviderId is Guid providerId && providerId != previousProviderId &&
            !await database.Providers.AnyAsync(provider => provider.Id == providerId && provider.Active && provider.Staff.Active,
                cancellationToken))
        {
            return ApiProblem.Invalid(context, "Select an active primary provider.");
        }

        return null;
    }

    private static void ApplyFields(Patient patient, PatientRequest request)
    {
        patient.FirstName = request.FirstName.Trim();
        patient.LastName = request.LastName.Trim();
        patient.SearchName = PatientSearch.Normalize(patient.FirstName + " " + patient.LastName);
        patient.BirthDate = request.BirthDate;
        patient.Phone = FieldValues.TrimmedOrNull(request.Phone);
        patient.Email = FieldValues.TrimmedOrNull(request.Email);
        patient.ResponsibleParty = FieldValues.TrimmedOrNull(request.ResponsibleParty);
        patient.PrimaryProviderId = request.PrimaryProviderId;
        patient.InsuranceCarrier = FieldValues.TrimmedOrNull(request.InsuranceCarrier);
        patient.InsuranceMemberReference = FieldValues.TrimmedOrNull(request.InsuranceMemberReference);
    }

    private static PatientResponse ToResponse(Patient patient)
    {
        return new PatientResponse(patient.Id, patient.PatientNumber, patient.FirstName, patient.LastName,
            patient.BirthDate, patient.Phone, patient.Email, patient.ResponsibleParty, patient.PrimaryProviderId,
            patient.PrimaryProvider?.DisplayName, patient.InsuranceCarrier, patient.InsuranceMemberReference,
            patient.Active, patient.Version, patient.FeeScheduleId);
    }
}
