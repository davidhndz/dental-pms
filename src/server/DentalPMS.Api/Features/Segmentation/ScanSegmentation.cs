using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using DentalPMS.Api.Features.Appliances;
using DentalPMS.Api.Features.ScanInbox;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Segmentation;

// Demo branch only: tooth segmentation by a machine-learning model (iMeshSegNet, trained on Teeth3DS) running in the
// separate `segmenter` service. Off unless Segmenter:Url is set.
//
// The flow: a scan arrives in the scan inbox without tooth labels, as a real scanner sends it. A background worker has
// the model label every triangle. When the scan is filed to a patient (automatically or by a person), the labels go
// with it, so clicking a tooth on the 3D scan lines up with the tooth chart, the X-rays and the notes. Demo scans also
// carry the expert's labels from Teeth3DS; those are kept only as the reference the model is scored against.

/// <summary>The model's labels for one scan (an inbox item or a patient scan), so a scan is only segmented once.</summary>
public sealed class ScanSegmentationResult
{
    /// <summary>The inbox item or patient scan the labels belong to.</summary>
    public Guid SubjectId { get; init; }
    /// <summary>Same layout as PatientScan.ToothMap: one byte per triangle in file order, a Universal number or 0 for gum.</summary>
    public required byte[] ToothMap { get; set; }
    /// <summary>Expert labels of the same scan, when known (Teeth3DS demo scans), to score the model against.</summary>
    public byte[]? ReferenceToothMap { get; set; }
    public required string Model { get; set; }
    public double Seconds { get; set; }
    public double InferenceSeconds { get; set; }
    public int SimplifiedTriangles { get; set; }
    /// <summary>True: a Teeth3DS test scan the model never trained on. False: training data. Null: not a Teeth3DS scan.</summary>
    public bool? HeldOut { get; set; }
    public Guid? CreatedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>How closely the model's labels match the expert labels of a labelled scan.</summary>
public sealed record SegmentationScore(
    double MeanToothDice, double TeethVsGumDice, double TrianglesCorrect, int ExpertTeeth, int ModelTeeth,
    IReadOnlyList<ToothScore> Teeth);

public sealed record ToothScore(int Tooth, double Dice, int? ModelCalledIt);

internal static class SegmentationScoring
{
    /// <summary>
    /// Dice per tooth (2 × overlap ÷ both sizes), averaged over every tooth either side labelled; the same Dice for
    /// "tooth or gum" alone; and the share of triangles given the same number. ModelCalledIt is the number the model
    /// gave most of that tooth, which shows a tooth found but numbered one place off.
    /// </summary>
    public static SegmentationScore? Score(byte[] expert, byte[] model)
    {
        if (expert.Length != model.Length || expert.Length == 0) return null;
        var teeth = expert.Concat(model).Where(value => value != 0).Distinct().Order().ToArray();
        if (teeth.Length == 0) return null;
        var scores = new List<ToothScore>();
        foreach (var tooth in teeth)
        {
            int both = 0, inExpert = 0, inModel = 0;
            var called = new Dictionary<int, int>();
            for (var index = 0; index < expert.Length; index++)
            {
                var isExpert = expert[index] == tooth;
                var isModel = model[index] == tooth;
                if (isExpert) { inExpert++; called[model[index]] = called.GetValueOrDefault(model[index]) + 1; }
                if (isModel) inModel++;
                if (isExpert && isModel) both++;
            }

            var mostly = called.Count == 0 ? (int?)null : called.MaxBy(pair => pair.Value).Key;
            scores.Add(new ToothScore(tooth, Math.Round(2.0 * both / (inExpert + inModel), 3), mostly));
        }

        int toothBoth = 0, toothExpert = 0, toothModel = 0, same = 0;
        for (var index = 0; index < expert.Length; index++)
        {
            if (expert[index] != 0) toothExpert++;
            if (model[index] != 0) toothModel++;
            if (expert[index] != 0 && model[index] != 0) toothBoth++;
            if (expert[index] == model[index]) same++;
        }

        return new SegmentationScore(
            Math.Round(scores.Average(item => item.Dice), 3),
            Math.Round(2.0 * toothBoth / Math.Max(1, toothExpert + toothModel), 3),
            Math.Round((double)same / expert.Length, 3),
            expert.Where(value => value != 0).Distinct().Count(),
            model.Where(value => value != 0).Distinct().Count(),
            scores);
    }
}

/// <summary>Calls the segmentation service.</summary>
public sealed class SegmenterClient(HttpClient http)
{
    public sealed record Answer(
        string Model, int Triangles, int SimplifiedTriangles, double Seconds, double InferenceSeconds, bool? HeldOut,
        [property: JsonPropertyName("fdi")] int[] Fdi);

    public async Task<Answer> SegmentAsync(byte[] content, string format, string arch, string fileName, CancellationToken token)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        form.Add(new StringContent(format), "format");
        form.Add(new StringContent(arch), "arch");
        form.Add(new StringContent(fileName), "name");
        using var response = await http.PostAsync("/segment", form, token);
        if (!response.IsSuccessStatusCode)
            throw new SegmenterException($"The segmentation service answered {(int)response.StatusCode}: " +
                                         $"{await response.Content.ReadAsStringAsync(token)}");
        return await response.Content.ReadFromJsonAsync<Answer>(token) ?? throw new SegmenterException("Empty answer.");
    }
}

public sealed class SegmenterException(string message) : Exception(message);

/// <summary>Runs the model on a scan once, keeps the result, and puts the labels on a patient's scan.</summary>
public sealed class SegmentationService(PmsDbContext database, SegmenterClient segmenter, TimeProvider clock)
{
    public async Task<ScanSegmentationResult> SegmentAsync(Guid subjectId, byte[] content, string format, string arch, string fileName,
        byte[]? reference, Guid? actor, CancellationToken token)
    {
        var saved = await database.ScanSegmentations.SingleOrDefaultAsync(item => item.SubjectId == subjectId, token);
        if (saved is not null) return saved;

        var answer = await segmenter.SegmentAsync(content, format, arch, fileName, token);
        if (reference is not null && reference.Length != answer.Fdi.Length)
            throw new SegmenterException("The model read a different number of triangles than the viewer.");
        var result = new ScanSegmentationResult
        {
            SubjectId = subjectId,
            ToothMap = answer.Fdi.Select(ShowcaseScanLibrary.Universal).ToArray(),
            ReferenceToothMap = reference,
            Model = answer.Model,
            Seconds = answer.Seconds,
            InferenceSeconds = answer.InferenceSeconds,
            SimplifiedTriangles = answer.SimplifiedTriangles,
            HeldOut = answer.HeldOut,
            CreatedById = actor,
            CreatedAt = clock.GetUtcNow()
        };
        database.ScanSegmentations.Add(result);
        try
        {
            await database.SaveChangesAsync(token);
            return result;
        }
        catch (DbUpdateException)
        {
            // Segmented by someone else at the same moment; use theirs.
            database.ChangeTracker.Clear();
            return await database.ScanSegmentations.SingleAsync(item => item.SubjectId == subjectId, token);
        }
    }

    /// <summary>
    /// When an inbox scan with AI labels is on a patient's record, the patient's scan takes the AI labels (so a click
    /// picks a tooth) and gets its own copy of the result, with the expert's labels kept only as the reference.
    /// </summary>
    public async Task ApplyToFiledScanAsync(Guid inboxItemId, CancellationToken token)
    {
        var item = await database.ScanInboxItems.AsNoTracking().Where(row => row.Id == inboxItemId)
            .Select(row => new { row.FiledScanId }).SingleOrDefaultAsync(token);
        if (item?.FiledScanId is not Guid scanId) return;
        var result = await database.ScanSegmentations.AsNoTracking().SingleOrDefaultAsync(row => row.SubjectId == inboxItemId, token);
        if (result is null || await database.ScanSegmentations.AnyAsync(row => row.SubjectId == scanId, token)) return;

        database.ScanSegmentations.Add(new ScanSegmentationResult
        {
            SubjectId = scanId,
            ToothMap = result.ToothMap,
            ReferenceToothMap = result.ReferenceToothMap,
            Model = result.Model,
            Seconds = result.Seconds,
            InferenceSeconds = result.InferenceSeconds,
            SimplifiedTriangles = result.SimplifiedTriangles,
            HeldOut = result.HeldOut,
            CreatedById = result.CreatedById,
            CreatedAt = result.CreatedAt
        });
        await database.SaveChangesAsync(token);
        await database.PatientScans.Where(row => row.Id == scanId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.ToothMap, result.ToothMap), token);
    }
}

/// <summary>Labels each new inbox scan in the background, one at a time, and passes the labels on once it is filed.</summary>
internal sealed class InboxSegmentationWorker(IServiceScopeFactory scopes, ILogger<InboxSegmentationWorker> log) : BackgroundService
{
    private const int MaxTimeouts = 3;
    private readonly HashSet<Guid> failed = [];
    private readonly Dictionary<Guid, int> timeouts = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await RunOnceAsync(scope.ServiceProvider, stoppingToken);
            }
            // A request that times out also throws OperationCanceledException. Only shutting down may end this loop:
            // an error that escapes a background service stops the whole app.
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning(error, "Inbox segmentation failed; trying again shortly.");
            }
        }
    }

    internal async Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken token)
    {
        var database = services.GetRequiredService<PmsDbContext>();
        var segmentation = services.GetRequiredService<SegmentationService>();
        var next = await database.ScanInboxItems.AsNoTracking()
            .Where(item => item.Arch != null && item.Status != InboxStatus.Discarded &&
                           !database.ScanSegmentations.Any(result => result.SubjectId == item.Id) && !failed.Contains(item.Id))
            .OrderBy(item => item.ReceivedAt)
            .Select(item => new { item.Id, item.Content, item.Compressed, item.Format, item.Arch, item.FileName, item.ToothMap })
            .FirstOrDefaultAsync(token);
        if (next is null)
        {
            // Filed after the labels were ready: pass them on.
            var filed = await database.ScanInboxItems.AsNoTracking()
                .Where(item => item.FiledScanId != null && database.ScanSegmentations.Any(result => result.SubjectId == item.Id) &&
                               !database.ScanSegmentations.Any(result => result.SubjectId == item.FiledScanId))
                .Select(item => item.Id).ToListAsync(token);
            foreach (var id in filed) await segmentation.ApplyToFiledScanAsync(id, token);
            return filed.Count > 0;
        }

        try
        {
            await segmentation.SegmentAsync(next.Id, ScanStorage.Unpack(next.Content, next.Compressed), next.Format, next.Arch!,
                next.FileName, next.ToothMap, null, token);
        }
        catch (SegmenterException error)
        {
            // A scan the model can't read is left unlabelled rather than retried forever.
            failed.Add(next.Id);
            log.LogWarning(error, "Inbox scan {Id} could not be segmented.", next.Id);
            return false;
        }

        catch (OperationCanceledException error) when (!token.IsCancellationRequested)
        {
            // The service took too long. Try a few times, then leave the scan unlabelled so it can't hold up the others.
            timeouts[next.Id] = timeouts.GetValueOrDefault(next.Id) + 1;
            if (timeouts[next.Id] >= MaxTimeouts) failed.Add(next.Id);
            log.LogWarning(error, "Labelling inbox scan {Id} timed out (try {Try} of {Max}).", next.Id, timeouts[next.Id], MaxTimeouts);
            return false;
        }

        await segmentation.ApplyToFiledScanAsync(next.Id, token);
        return true;
    }
}

internal static class SegmentationEndpoints
{
    public static void MapScanSegmentation(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("").RequireAuthorization("ManageAppointments");
        group.MapGet("/segmentation", (IConfiguration configuration) => Results.Ok(new { enabled = Enabled(configuration) }));
        group.MapGet("/scans/{id:guid}/segmentation", (Guid id, PmsDbContext database, CancellationToken token) =>
            GetAsync(id, database, token));
        group.MapGet("/scan-inbox/{id:guid}/segmentation", (Guid id, PmsDbContext database, CancellationToken token) =>
            GetAsync(id, database, token));
        group.MapGet("/scans/{id:guid}/segmentation/teeth", (Guid id, PmsDbContext database, CancellationToken token) =>
            MapAsync(id, reference: false, database, token));
        group.MapGet("/scan-inbox/{id:guid}/segmentation/teeth", (Guid id, PmsDbContext database, CancellationToken token) =>
            MapAsync(id, reference: false, database, token));
        group.MapGet("/scans/{id:guid}/segmentation/reference", (Guid id, PmsDbContext database, CancellationToken token) =>
            MapAsync(id, reference: true, database, token));
        group.MapGet("/scan-inbox/{id:guid}/segmentation/reference", (Guid id, PmsDbContext database, CancellationToken token) =>
            MapAsync(id, reference: true, database, token));
        group.MapPost("/scans/{id:guid}/segmentation", RunAsync);
    }

    internal static bool Enabled(IConfiguration configuration) => !string.IsNullOrWhiteSpace(configuration["Segmenter:Url"]);

    private static async Task<IResult> GetAsync(Guid id, PmsDbContext database, CancellationToken token)
    {
        var result = await database.ScanSegmentations.AsNoTracking().SingleOrDefaultAsync(item => item.SubjectId == id, token);
        if (result is null) return Results.NotFound();
        var onRecord = await database.PatientScans.AsNoTracking().Where(item => item.Id == id).Select(item => item.ToothMap)
            .SingleOrDefaultAsync(token);
        return Results.Ok(Response(result, onRecord));
    }

    private static async Task<IResult> MapAsync(Guid id, bool reference, PmsDbContext database, CancellationToken token)
    {
        var map = await database.ScanSegmentations.AsNoTracking().Where(item => item.SubjectId == id)
            .Select(item => reference ? item.ReferenceToothMap : item.ToothMap).SingleOrDefaultAsync(token);
        return map is null ? Results.NotFound() : Results.File(map, "application/octet-stream");
    }

    /// <summary>Segments a scan already on a patient's record (one that didn't come through the inbox).</summary>
    private static async Task<IResult> RunAsync(Guid id, HttpContext context, PmsDbContext database, IConfiguration configuration,
        SegmentationService segmentation, ILoggerFactory logs, CancellationToken token)
    {
        if (!Enabled(configuration))
            return ApiProblem.Invalid(context, "Tooth segmentation is not set up on this server.");
        var scan = await database.PatientScans.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (scan is null) return Results.NotFound();
        if (scan.Arch is not ("upper" or "lower"))
            return ApiProblem.Invalid(context, "Say whether the scan is the upper or lower jaw before segmenting it.");

        ScanSegmentationResult result;
        try
        {
            result = await segmentation.SegmentAsync(id, ScanStorage.Unpack(scan.Content, scan.Compressed), scan.Format, scan.Arch,
                scan.FileName, scan.ToothMap, ApiProblem.ActorId(context), token);
        }
        catch (Exception error) when (error is SegmenterException or HttpRequestException or TaskCanceledException && !token.IsCancellationRequested)
        {
            logs.CreateLogger("Segmentation").LogWarning(error, "Segmentation failed for scan {ScanId}.", id);
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "The segmentation service is not available.",
                detail: "Try again in a moment.", extensions: new Dictionary<string, object?> { ["code"] = "SEGMENTER_UNAVAILABLE" });
        }

        // A scan with no labels takes the model's, so clicks on it pick teeth from now on.
        var onRecord = scan.ToothMap;
        if (onRecord is null)
        {
            await database.PatientScans.Where(item => item.Id == id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ToothMap, result.ToothMap), token);
            onRecord = result.ToothMap;
        }

        return Results.Ok(Response(result, onRecord));
    }

    private static object Response(ScanSegmentationResult result, byte[]? onRecord) => new
    {
        ScanId = result.SubjectId,
        result.Model,
        result.Seconds,
        result.InferenceSeconds,
        result.SimplifiedTriangles,
        Triangles = result.ToothMap.Length,
        result.HeldOut,
        result.CreatedAt,
        HasReference = result.ReferenceToothMap is not null,
        // The labels the record uses for clicks, the chart and notes are the model's.
        LabelsOnRecord = onRecord is not null && onRecord.AsSpan().SequenceEqual(result.ToothMap),
        Score = result.ReferenceToothMap is null ? null : SegmentationScoring.Score(result.ReferenceToothMap, result.ToothMap)
    };
}

internal static class SegmentationMapping
{
    public static void MapSegmentation(this ModelBuilder builder) =>
        builder.Entity<ScanSegmentationResult>(entity =>
        {
            entity.ToTable("scan_segmentation");
            entity.HasKey(item => item.SubjectId);
            entity.Property(item => item.SubjectId).HasColumnName("subject_id").ValueGeneratedNever();
            entity.Property(item => item.ToothMap).HasColumnName("tooth_map");
            entity.Property(item => item.ReferenceToothMap).HasColumnName("reference_tooth_map");
            entity.Property(item => item.Model).HasColumnName("model").HasMaxLength(120);
            entity.Property(item => item.Seconds).HasColumnName("seconds");
            entity.Property(item => item.InferenceSeconds).HasColumnName("inference_seconds");
            entity.Property(item => item.SimplifiedTriangles).HasColumnName("simplified_triangles");
            entity.Property(item => item.HeldOut).HasColumnName("held_out");
            entity.Property(item => item.CreatedById).HasColumnName("created_by_id");
            entity.Property(item => item.CreatedAt).HasColumnName("created_at");
        });
}
