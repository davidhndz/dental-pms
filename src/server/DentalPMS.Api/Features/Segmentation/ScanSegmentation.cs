using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using DentalPMS.Api.Features.Appliances;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Segmentation;

// Demo branch only: live tooth segmentation of a patient's scan by a machine-learning model (iMeshSegNet, trained on
// Teeth3DS) running in the separate `segmenter` service. Off unless Segmenter:Url is set.

/// <summary>The model's labels for one scan, kept so a scan is only segmented once.</summary>
public sealed class ScanSegmentationResult
{
    public Guid ScanId { get; init; }
    /// <summary>Same layout as PatientScan.ToothMap: one byte per triangle in file order, a Universal number or 0 for gum.</summary>
    public required byte[] ToothMap { get; set; }
    public required string Model { get; set; }
    public double Seconds { get; set; }
    public double InferenceSeconds { get; set; }
    public int SimplifiedTriangles { get; set; }
    /// <summary>True: a Teeth3DS test scan the model never trained on. False: training data. Null: not a Teeth3DS scan.</summary>
    public bool? HeldOut { get; set; }
    public Guid CreatedById { get; set; }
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

internal static class SegmentationEndpoints
{
    public static void MapScanSegmentation(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("").RequireAuthorization("ManageAppointments");
        group.MapGet("/segmentation", (IConfiguration configuration) => Results.Ok(new { enabled = Enabled(configuration) }));
        group.MapGet("/scans/{id:guid}/segmentation", GetAsync);
        group.MapGet("/scans/{id:guid}/segmentation/teeth", TeethAsync);
        group.MapPost("/scans/{id:guid}/segmentation", RunAsync);
    }

    internal static bool Enabled(IConfiguration configuration) => !string.IsNullOrWhiteSpace(configuration["Segmenter:Url"]);

    private static async Task<IResult> GetAsync(Guid id, PmsDbContext database, CancellationToken token)
    {
        var result = await database.ScanSegmentations.AsNoTracking().SingleOrDefaultAsync(item => item.ScanId == id, token);
        if (result is null) return Results.NotFound();
        var expert = await database.PatientScans.AsNoTracking().Where(item => item.Id == id).Select(item => item.ToothMap)
            .SingleOrDefaultAsync(token);
        return Results.Ok(Response(result, expert));
    }

    private static async Task<IResult> TeethAsync(Guid id, PmsDbContext database, CancellationToken token)
    {
        var map = await database.ScanSegmentations.AsNoTracking().Where(item => item.ScanId == id).Select(item => item.ToothMap)
            .SingleOrDefaultAsync(token);
        return map is null ? Results.NotFound() : Results.File(map, "application/octet-stream");
    }

    private static async Task<IResult> RunAsync(Guid id, HttpContext context, PmsDbContext database, IConfiguration configuration,
        SegmenterClient segmenter, TimeProvider clock, ILoggerFactory logs, CancellationToken token)
    {
        if (!Enabled(configuration))
            return ApiProblem.Invalid(context, "Tooth segmentation is not set up on this server.");
        var scan = await database.PatientScans.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (scan is null) return Results.NotFound();
        if (scan.Arch is not ("upper" or "lower"))
            return ApiProblem.Invalid(context, "Say whether the scan is the upper or lower jaw before segmenting it.");

        // A scan is segmented once; pressing the button again shows the saved result.
        var saved = await database.ScanSegmentations.SingleOrDefaultAsync(item => item.ScanId == id, token);
        if (saved is not null) return Results.Ok(Response(saved, scan.ToothMap));

        SegmenterClient.Answer answer;
        try
        {
            answer = await segmenter.SegmentAsync(ScanStorage.Unpack(scan.Content, scan.Compressed), scan.Format, scan.Arch,
                scan.FileName, token);
        }
        catch (Exception error) when (error is SegmenterException or HttpRequestException or TaskCanceledException && !token.IsCancellationRequested)
        {
            logs.CreateLogger("Segmentation").LogWarning(error, "Segmentation failed for scan {ScanId}.", id);
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "The segmentation service is not available.",
                detail: "Try again in a moment.", extensions: new Dictionary<string, object?> { ["code"] = "SEGMENTER_UNAVAILABLE" });
        }

        if (scan.ToothMap is not null && scan.ToothMap.Length != answer.Fdi.Length)
            return ApiProblem.Invalid(context, "The model read a different number of triangles than the viewer; the result was not saved.");

        var result = new ScanSegmentationResult
        {
            ScanId = id,
            ToothMap = answer.Fdi.Select(ShowcaseScanLibrary.Universal).ToArray(),
            Model = answer.Model,
            Seconds = answer.Seconds,
            InferenceSeconds = answer.InferenceSeconds,
            SimplifiedTriangles = answer.SimplifiedTriangles,
            HeldOut = answer.HeldOut,
            CreatedById = ApiProblem.ActorId(context),
            CreatedAt = clock.GetUtcNow()
        };
        database.ScanSegmentations.Add(result);
        try
        {
            await database.SaveChangesAsync(token);
        }
        catch (DbUpdateException)
        {
            // Someone else segmented the same scan at the same moment; show theirs.
            database.ChangeTracker.Clear();
            result = await database.ScanSegmentations.AsNoTracking().SingleAsync(item => item.ScanId == id, token);
        }

        return Results.Ok(Response(result, scan.ToothMap));
    }

    private static object Response(ScanSegmentationResult result, byte[]? expert) => new
    {
        result.ScanId,
        result.Model,
        result.Seconds,
        result.InferenceSeconds,
        result.SimplifiedTriangles,
        Triangles = result.ToothMap.Length,
        result.HeldOut,
        result.CreatedAt,
        Score = expert is null ? null : SegmentationScoring.Score(expert, result.ToothMap)
    };
}

internal static class SegmentationMapping
{
    public static void MapSegmentation(this ModelBuilder builder) =>
        builder.Entity<ScanSegmentationResult>(entity =>
        {
            entity.ToTable("scan_segmentation");
            entity.HasKey(item => item.ScanId);
            entity.Property(item => item.ScanId).HasColumnName("scan_id").ValueGeneratedNever();
            entity.Property(item => item.ToothMap).HasColumnName("tooth_map");
            entity.Property(item => item.Model).HasColumnName("model").HasMaxLength(120);
            entity.Property(item => item.Seconds).HasColumnName("seconds");
            entity.Property(item => item.InferenceSeconds).HasColumnName("inference_seconds");
            entity.Property(item => item.SimplifiedTriangles).HasColumnName("simplified_triangles");
            entity.Property(item => item.HeldOut).HasColumnName("held_out");
            entity.Property(item => item.CreatedById).HasColumnName("created_by_id");
            entity.Property(item => item.CreatedAt).HasColumnName("created_at");
            entity.HasOne<PatientScan>().WithOne().HasForeignKey<ScanSegmentationResult>(item => item.ScanId)
                .OnDelete(DeleteBehavior.Cascade);
        });
}
