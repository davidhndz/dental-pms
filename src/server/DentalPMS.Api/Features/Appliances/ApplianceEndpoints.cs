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
        group.MapGet("/scans/{id:guid}/teeth", ToothMapAsync);
        group.MapGet("/patients/{patientId:guid}/scans", ListScansAsync);
        group.MapPost("/appliance-orders/plan", PlanAsync);
        group.MapGet("/patients/{patientId:guid}/appliance-orders", OrdersAsync);
        group.MapPut("/appliances/{id:guid}", UpdateAsync).RequireAuthorization("ManagePractice");
        group.MapPost("/production/jobs/{id:guid}/reprint", (Guid id, ReprintRequest request, ApplianceReprint reprint,
            HttpContext context, CancellationToken token) => reprint.ReprintAsync(id, request, context, token));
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
                              profile.Version,
                              profile.CompatibilityTag,
                              profile.SetupMinutes,
                              profile.PrintMinutes,
                              profile.UnloadMinutes,
                              profile.PostProcessMinutes,
                              profile.DeliveryBufferMinutes,
                              totalMinutes = profile.SetupMinutes + profile.PrintMinutes + profile.UnloadMinutes + profile.PostProcessMinutes
                          }).ToListAsync(token);
        return Results.Ok(rows);
    }

    private static async Task<IResult> UploadScanAsync(Guid patientId, string? fileName, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token, string? arch = null)
    {
        var name = Path.GetFileName(fileName?.Trim() ?? "");
        if (string.IsNullOrEmpty(name) || name.Length > 200)
            return ApiProblem.Invalid(context, "Provide the scan file name.");

        arch = string.IsNullOrWhiteSpace(arch) ? null : arch.Trim().ToLowerInvariant();
        if (arch is not (null or "upper" or "lower"))
            return ApiProblem.Invalid(context, "Arch must be upper or lower.");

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

        var (stored, compressed) = ScanStorage.Pack(content);
        var scan = new PatientScan
        {
            Id = Guid.NewGuid(),
            PatientId = patientId,
            FileName = name,
            Format = format,
            SizeBytes = content.Length,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(content)),
            Content = stored,
            Compressed = compressed,
            Arch = arch,
            UploadedById = ApiProblem.ActorId(context),
            UploadedAt = clock.GetUtcNow()
        };
        database.PatientScans.Add(scan);
        await database.SaveChangesAsync(token);
        return Results.Ok(Summary(scan.Id, scan.FileName, scan.Format, scan.SizeBytes, scan.UploadedAt, scan.Arch));
    }

    private static async Task<IResult> ListScansAsync(Guid patientId, PmsDbContext database, CancellationToken token)
    {
        var scans = await database.PatientScans.AsNoTracking().Where(item => item.PatientId == patientId)
            .OrderByDescending(item => item.UploadedAt)
            .Select(item => new { item.Id, item.FileName, item.Format, item.SizeBytes, item.UploadedAt, item.Arch, HasToothMap = item.ToothMap != null })
            .ToListAsync(token);
        return Results.Ok(scans);
    }

    private static async Task<IResult> DownloadScanAsync(Guid id, HttpContext context, PmsDbContext database, CancellationToken token)
    {
        var scan = await database.PatientScans.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (scan is null) return Results.NotFound();
        context.Response.Headers.Vary = "Accept-Encoding";
        // A browser that takes gzip gets the stored bytes as they are and unpacks them itself.
        if (scan.Compressed && context.Request.Headers.AcceptEncoding.ToString().Contains("gzip", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Headers.ContentEncoding = "gzip";
            return Results.File(scan.Content, "application/octet-stream", scan.FileName);
        }

        return Results.File(ScanStorage.Unpack(scan.Content, scan.Compressed), "application/octet-stream", scan.FileName);
    }

    /// <summary>One byte per triangle: the Universal tooth number, or 0 for gum. Not found when the scan has no labels.</summary>
    private static async Task<IResult> ToothMapAsync(Guid id, PmsDbContext database, CancellationToken token)
    {
        var map = await database.PatientScans.AsNoTracking().Where(item => item.Id == id).Select(item => item.ToothMap)
            .SingleOrDefaultAsync(token);
        return map is null ? Results.NotFound() : Results.File(map, "application/octet-stream");
    }

    private static async Task<IResult> PlanAsync(OrderPlanRequest request, ApplianceOrderPlanner planner, HttpContext context,
        CancellationToken token)
    {
        var (plan, error) = await planner.PlanAsync(request, ApiProblem.ActorId(context), token);
        return plan is null ? ApiProblem.Invalid(context, error ?? "The order could not be planned.") : Results.Ok(plan);
    }

    private static async Task<IResult> UpdateAsync(Guid id, UpdateApplianceRequest request, PmsDbContext database,
        HttpContext context, TimeProvider clock, CancellationToken token)
    {
        var tag = request.CompatibilityTag?.Trim().ToLowerInvariant();
        var material = request.Material?.Trim();
        if (string.IsNullOrEmpty(tag) || tag.Length > 60 || string.IsNullOrEmpty(material) || material.Length > 120 ||
            new[] { request.SetupMinutes, request.PrintMinutes, request.UnloadMinutes, request.PostProcessMinutes }
                .Any(value => value is < 1 or > 1440) || request.DeliveryBufferMinutes is < 0 or > 1440)
            return ApiProblem.Invalid(context, "Enter a material, a workflow tag and durations between 1 and 1440 minutes.");

        var profile = await database.ApplianceProfiles.SingleOrDefaultAsync(item => item.Id == id, token);
        if (profile is null) return Results.NotFound();
        if (profile.Version != request.Version) return ApiProblem.Stale(context);

        profile.Material = material;
        profile.CompatibilityTag = tag;
        profile.SetupMinutes = request.SetupMinutes;
        profile.PrintMinutes = request.PrintMinutes;
        profile.UnloadMinutes = request.UnloadMinutes;
        profile.PostProcessMinutes = request.PostProcessMinutes;
        profile.DeliveryBufferMinutes = request.DeliveryBufferMinutes;
        profile.MarkChanged(ApiProblem.ActorId(context), clock.GetUtcNow());
        await database.SaveChangesAsync(token);
        return Results.Ok(new { profile.Id, profile.Version });
    }

    private static async Task<IResult> OrdersAsync(Guid patientId, PmsDbContext database, CancellationToken token)
    {
        var rows = await (from requirement in database.FabricationRequirements.AsNoTracking()
                          join item in database.TreatmentItems on requirement.TreatmentItemId equals item.Id
                          join plan in database.TreatmentPlans on item.PlanId equals plan.Id
                          where plan.PatientId == patientId
                          select new
                          {
                              requirementId = requirement.Id,
                              item.ProcedureName,
                              item.Status,
                              requirement.DeliveryAppointmentId,
                              requirement.RequiredBy,
                              job = database.PrintJobs.Where(job => job.FabricationRequirementId == requirement.Id)
                                  .OrderByDescending(job => job.AttemptNumber)
                                  .Select(job => new { job.Id, job.Version, job.Status, job.PredictedReadyAt, job.ActualReadyAt, job.OutcomeReason })
                                  .FirstOrDefault(),
                              fitting = database.Appointments.Where(visit => visit.Id == requirement.DeliveryAppointmentId)
                                  .Select(visit => new { visit.ScheduledStart, visit.Status }).FirstOrDefault()
                          }).ToListAsync(token);
        return Results.Ok(rows.Select(row => new
        {
            row.requirementId,
            procedureName = row.ProcedureName,
            stage = Stage(row.job?.Status.ToString()),
            jobId = row.job?.Id,
            jobVersion = row.job?.Version,
            needsReprint = row.job?.Status.ToString() is "Failed" or "Cancelled",
            problem = row.job?.OutcomeReason,
            readyAt = row.job?.ActualReadyAt ?? row.job?.PredictedReadyAt,
            neededBy = row.RequiredBy,
            fittingStart = row.fitting?.ScheduledStart,
            fittingStatus = row.fitting?.Status.ToString()
        }).OrderBy(row => row.needsReprint ? 0 : 1));
    }

    private static string Stage(string? status) => status switch
    {
        "Queued" => "Waiting to be planned",
        "Scheduled" => "Planned",
        "Setup" or "Printing" or "AwaitingUnload" => "Printing",
        "PostProcessing" => "Finishing",
        "Ready" => "Ready for fitting",
        "Failed" => "Print failed",
        "Cancelled" => "Cancelled",
        _ => "Ordered"
    };

    private static object Summary(Guid id, string fileName, string format, long size, DateTimeOffset uploadedAt,
        string? arch) => new { id, fileName, format, sizeBytes = size, uploadedAt, arch };
}

internal sealed record UpdateApplianceRequest(Guid Version, string? Material, string? CompatibilityTag, int SetupMinutes,
    int PrintMinutes, int UnloadMinutes, int PostProcessMinutes, int DeliveryBufferMinutes);

internal sealed record ReprintRequest(Guid Version);
