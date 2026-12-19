using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Imaging;

internal static class ScanMarkerEndpoints
{
    public static void MapScanMarkerEndpoints(this RouteGroupBuilder api)
    {
        var read = api.MapGroup("").RequireAuthorization("ManageAppointments").WithTags("Imaging");
        read.MapGet("/scans/{id:guid}/markers", ListAsync);

        var clinical = api.MapGroup("").RequireAuthorization("ClinicalRecords").WithTags("Imaging");
        clinical.MapPost("/scans/{id:guid}/markers", CreateAsync);
        clinical.MapDelete("/scan-markers/{id:guid}", DeleteAsync);
    }

    private static async Task<IResult> ListAsync(Guid id, PmsDbContext database, CancellationToken token)
    {
        var patientId = await database.PatientScans.Where(item => item.Id == id).Select(item => (Guid?)item.PatientId)
            .SingleOrDefaultAsync(token);
        if (patientId is null) return Results.NotFound();

        var markers = await database.Set<ScanMarker>().AsNoTracking().Where(item => item.ScanId == id)
            .OrderBy(item => item.CreatedAt).ToListAsync(token);
        var findings = await database.ToothFindings.AsNoTracking().Where(item => item.PatientId == patientId)
            .Select(item => new FindingRow(item.Id, item.SupersedesId, item.ToothNumber, item.Condition, item.Surfaces,
                item.Note, item.Resolved)).ToListAsync(token);
        return Results.Ok(markers.Select(marker => ToResponse(marker, Latest(marker.FindingId, findings))));
    }

    private static async Task<IResult> CreateAsync(Guid id, MarkerRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        if (await ClinicalAccess.ProviderIdAsync(context, database, token) is null)
            return ApiProblem.Result(context, 403, "An active clinical provider is required to mark a scan.", "ACCESS_DENIED");

        if (request.Point is not { Length: 3 } point || request.Normal is not { Length: 3 } normal ||
            point.Concat(normal).Any(value => !double.IsFinite(value) || Math.Abs(value) > 100000))
            return ApiProblem.Invalid(context, "Place the marker on the scan surface.");

        var scan = await database.PatientScans.AsNoTracking().Where(item => item.Id == id)
            .Select(item => new { item.PatientId }).SingleOrDefaultAsync(token);
        if (scan is null) return Results.NotFound();

        var finding = await database.ToothFindings.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == request.FindingId && item.PatientId == scan.PatientId, token);
        if (finding is null) return ApiProblem.Invalid(context, "Choose a finding recorded for this patient.");

        var marker = new ScanMarker
        {
            Id = Guid.NewGuid(),
            ScanId = id,
            PatientId = scan.PatientId,
            FindingId = finding.Id,
            ToothNumber = finding.ToothNumber,
            X = point[0],
            Y = point[1],
            Z = point[2],
            NormalX = normal[0],
            NormalY = normal[1],
            NormalZ = normal[2],
            AuthorId = ApiProblem.ActorId(context),
            CreatedAt = clock.GetUtcNow()
        };
        database.Add(marker);
        await database.SaveChangesAsync(token);
        var row = new FindingRow(finding.Id, finding.SupersedesId, finding.ToothNumber, finding.Condition, finding.Surfaces,
            finding.Note, finding.Resolved);
        return Results.Created($"/api/v1/scans/{id}/markers", ToResponse(marker, row));
    }

    private static async Task<IResult> DeleteAsync(Guid id, HttpContext context, PmsDbContext database,
        CancellationToken token)
    {
        if (await ClinicalAccess.ProviderIdAsync(context, database, token) is null)
            return ApiProblem.Result(context, 403, "An active clinical provider is required to change a scan.", "ACCESS_DENIED");

        var marker = await database.Set<ScanMarker>().SingleOrDefaultAsync(item => item.Id == id, token);
        if (marker is null) return Results.NotFound();
        database.Remove(marker);
        await database.SaveChangesAsync(token);
        return Results.NoContent();
    }

    /// <summary>Follows amendments forward so a pin always shows the finding as it reads now.</summary>
    internal static FindingRow? Latest(Guid findingId, IReadOnlyList<FindingRow> findings)
    {
        var byId = findings.ToDictionary(item => item.Id);
        var successor = findings.Where(item => item.SupersedesId is not null)
            .GroupBy(item => item.SupersedesId!.Value).ToDictionary(group => group.Key, group => group.First());
        if (!byId.TryGetValue(findingId, out var current)) return null;
        for (var hops = 0; hops < 100 && successor.TryGetValue(current.Id, out var next); hops++) current = next;
        return current;
    }

    private static object ToResponse(ScanMarker marker, FindingRow? finding) => new
    {
        marker.Id,
        marker.ScanId,
        findingId = finding?.Id ?? marker.FindingId,
        toothNumber = finding?.ToothNumber ?? marker.ToothNumber,
        condition = finding?.Condition?.ToString(),
        surfaces = finding?.Surfaces.Select(surface => surface.ToString()).ToArray() ?? [],
        note = finding?.Note,
        resolved = finding?.Resolved ?? false,
        point = new[] { marker.X, marker.Y, marker.Z },
        normal = new[] { marker.NormalX, marker.NormalY, marker.NormalZ },
        marker.CreatedAt
    };

    internal sealed record FindingRow(Guid Id, Guid? SupersedesId, int ToothNumber, ToothCondition? Condition,
        ToothSurface[] Surfaces, string? Note, bool Resolved);

    private sealed record MarkerRequest(Guid FindingId, double[]? Point, double[]? Normal);
}
