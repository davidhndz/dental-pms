using System.Security.Cryptography;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Appliances;

internal static class ApplianceEndpoints
{
    internal static void MapApplianceEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("").RequireAuthorization("ManageAppointments");
        group.MapGet("/appliances", ListAsync);
        group.MapPost("/patients/{patientId:guid}/scans", UploadScanAsync);
        group.MapGet("/scans/{id:guid}", DownloadScanAsync);
        group.MapGet("/patients/{patientId:guid}/scans", ListScansAsync);
        group.MapPost("/appliance-orders/plan", PlanAsync);
        group.MapPost("/appliance-orders/{id:guid}/confirm", (Guid id, ConfirmOrderRequest request,
            ApplianceOrderConfirmation confirmation, HttpContext context, CancellationToken token) =>
            confirmation.ConfirmAsync(id, request, context, token));
    }

    private static async Task<IResult> ListAsync(PmsDbContext database, CancellationToken token)
    {
        var rows = await (from profile in database.ApplianceProfiles.AsNoTracking()
                          join procedure in database.Procedures on profile.Id equals procedure.Id
                          where procedure.Active
                          orderby profile.Category, procedure.Name
                          select new
                          {
                              profile.Id,
                              procedure.Name,
                              profile.Category,
                              profile.Material,
                              profile.NeedsDesign,
                              totalMinutes = profile.SetupMinutes + profile.PrintMinutes + profile.UnloadMinutes + profile.PostProcessMinutes
                          }).ToListAsync(token);
        return Results.Ok(rows);
    }

    private static async Task<IResult> UploadScanAsync(Guid patientId, string? fileName, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var name = Path.GetFileName(fileName?.Trim() ?? "");
        if (string.IsNullOrEmpty(name) || name.Length > 200)
            return ApiProblem.Invalid(context, "Provide the scan file name.");

        if (!await database.Patients.AnyAsync(item => item.Id == patientId && item.Active, token))
            return Results.NotFound();

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = ScanFormat.MaxBytes + 1;

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await context.Request.Body.ReadAsync(chunk, token)) > 0)
        {
            if (buffer.Length + read > ScanFormat.MaxBytes)
                return ApiProblem.Result(context, 413, "Scans can be at most 50 MB.", "SCAN_TOO_LARGE");
            buffer.Write(chunk, 0, read);
        }

        var content = buffer.ToArray();
        var format = ScanFormat.Detect(name, content);
        if (content.Length == 0 || format is null)
            return ApiProblem.Invalid(context, "Upload a valid .stl, .ply or .obj scan file.");

        var scan = new PatientScan
        {
            Id = Guid.NewGuid(),
            PatientId = patientId,
            FileName = name,
            Format = format,
            SizeBytes = content.Length,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(content)),
            Content = content,
            UploadedById = ApiProblem.ActorId(context),
            UploadedAt = clock.GetUtcNow()
        };
        database.PatientScans.Add(scan);
        await database.SaveChangesAsync(token);
        return Results.Ok(Summary(scan.Id, scan.FileName, scan.Format, scan.SizeBytes, scan.UploadedAt));
    }

    private static async Task<IResult> ListScansAsync(Guid patientId, PmsDbContext database, CancellationToken token)
    {
        var scans = await database.PatientScans.AsNoTracking().Where(item => item.PatientId == patientId)
            .OrderByDescending(item => item.UploadedAt)
            .Select(item => new { item.Id, item.FileName, item.Format, item.SizeBytes, item.UploadedAt }).ToListAsync(token);
        return Results.Ok(scans);
    }

    private static async Task<IResult> DownloadScanAsync(Guid id, PmsDbContext database, CancellationToken token)
    {
        var scan = await database.PatientScans.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        return scan is null ? Results.NotFound() : Results.File(scan.Content, "application/octet-stream", scan.FileName);
    }

    private static async Task<IResult> PlanAsync(OrderPlanRequest request, ApplianceOrderPlanner planner, HttpContext context,
        CancellationToken token)
    {
        var (plan, error) = await planner.PlanAsync(request, ApiProblem.ActorId(context), token);
        return plan is null ? ApiProblem.Invalid(context, error ?? "The order could not be planned.") : Results.Ok(plan);
    }

    private static object Summary(Guid id, string fileName, string format, long size, DateTimeOffset uploadedAt) =>
        new { id, fileName, format, sizeBytes = size, uploadedAt };
}
