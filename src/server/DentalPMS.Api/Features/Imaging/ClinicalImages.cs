using System.Globalization;
using System.Security.Cryptography;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Imaging;

public enum ClinicalImageKind
{
    Bitewing,
    Periapical,
    Panoramic,
    Photo,
    Other
}

/// <summary>
/// A 2D clinical image: an X-ray (bitewing, periapical, panoramic) or an intraoral photo, tagged with the teeth it
/// shows and when it was taken. The file itself never changes; notes and measurements are stored separately.
/// </summary>
public sealed class ClinicalImage : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public ClinicalImageKind Kind { get; set; }
    public int[] Teeth { get; set; } = [];
    public DateTimeOffset TakenAt { get; set; }
    public required string FileName { get; init; }
    public required string ContentType { get; init; }
    public long SizeBytes { get; init; }
    public required string Sha256 { get; init; }
    public required byte[] Content { get; init; }
    public string? Notes { get; set; }

    /// <summary>Millimetres per pixel, when known, so the ruler can show millimetres. Null shows pixels.</summary>
    public decimal? PixelSpacingMm { get; set; }
    public Guid UploadedById { get; init; }
    public DateTimeOffset UploadedAt { get; init; }
}

/// <summary>A note pinned to a point, or a measurement between two points, in image coordinates from 0 to 1.</summary>
public sealed class ImageAnnotation
{
    public Guid Id { get; init; }
    public Guid ImageId { get; init; }
    public required string Kind { get; init; }
    public double X1 { get; init; }
    public double Y1 { get; init; }
    public double? X2 { get; init; }
    public double? Y2 { get; init; }
    public string? Text { get; init; }
    public Guid AuthorId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

public sealed record ClinicalImageResponse(Guid Id, Guid PatientId, ClinicalImageKind Kind, int[] Teeth, DateTimeOffset TakenAt,
    string FileName, string ContentType, long SizeBytes, string? Notes, decimal? PixelSpacingMm, string UploadedBy,
    DateTimeOffset UploadedAt, int Annotations, Guid Version);

public sealed record UpdateImageRequest(ClinicalImageKind Kind, int[] Teeth, string TakenAt, string? Notes,
    decimal? PixelSpacingMm, Guid ExpectedVersion);

public sealed record AnnotationRequest(string Kind, double X1, double Y1, double? X2, double? Y2, string? Text);

public sealed record AnnotationResponse(Guid Id, string Kind, double X1, double Y1, double? X2, double? Y2, string? Text,
    string Author, DateTimeOffset CreatedAt, bool Mine);

internal static class ClinicalImageEndpoints
{
    public const long MaxBytes = 20 * 1024 * 1024;

    public static void MapClinicalImages(this RouteGroupBuilder api)
    {
        // Front desk uploads and attaches images too (claims, referrals); notes and measurements are clinical.
        var group = api.MapGroup("").RequireAuthorization("ManageAppointments").WithTags("Clinical images");
        group.MapGet("/patients/{id:guid}/images", ListAsync);
        group.MapPost("/patients/{id:guid}/images", UploadAsync);
        group.MapGet("/images/{id:guid}/file", FileAsync);
        group.MapPut("/images/{id:guid}", UpdateAsync);
        group.MapGet("/images/{id:guid}/annotations", AnnotationsAsync);
        var clinical = api.MapGroup("").RequireAuthorization("ClinicalRecords").WithTags("Clinical images");
        clinical.MapPost("/images/{id:guid}/annotations", AnnotateAsync);
        clinical.MapDelete("/image-annotations/{id:guid}", DeleteAnnotationAsync);
    }

    /// <summary>PNG or JPEG, judged by the file's first bytes rather than its name.</summary>
    internal static string? Detect(byte[] content) =>
        content.Length > 8 && content[0] == 0x89 && content[1] == 0x50 && content[2] == 0x4E && content[3] == 0x47 ? "image/png"
        : content.Length > 3 && content[0] == 0xFF && content[1] == 0xD8 && content[2] == 0xFF ? "image/jpeg"
        : null;

    internal static string? ValidTeeth(int[]? teeth) =>
        teeth is null || teeth.Length > 32 || teeth.Any(tooth => tooth is < 1 or > 32) || teeth.Distinct().Count() != teeth.Length
            ? "Teeth are Universal numbers 1 to 32, each listed once."
            : null;

    private static async Task<IResult> ListAsync(Guid id, PmsDbContext database, CancellationToken token, int? tooth = null)
    {
        if (!await database.Patients.AnyAsync(item => item.Id == id, token)) return Results.NotFound();
        var images = database.ClinicalImages.AsNoTracking().Where(item => item.PatientId == id);
        if (tooth is int wanted) images = images.Where(item => item.Teeth.Contains(wanted));
        var rows = await (from image in images
                          join staff in database.Staff on image.UploadedById equals staff.Id
                          orderby image.TakenAt descending, image.UploadedAt descending
                          select new ClinicalImageResponse(image.Id, image.PatientId, image.Kind, image.Teeth, image.TakenAt,
                              image.FileName, image.ContentType, image.SizeBytes, image.Notes, image.PixelSpacingMm, staff.Name,
                              image.UploadedAt, database.ImageAnnotations.Count(note => note.ImageId == image.Id), image.Version))
            .Take(200).ToListAsync(token);
        return Results.Ok(rows);
    }

    private static async Task<IResult> UploadAsync(Guid id, string? fileName, string? kind, string? teeth, string? takenAt,
        decimal? pixelSpacingMm, HttpContext context, PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var name = Path.GetFileName(fileName?.Trim() ?? "");
        if (string.IsNullOrEmpty(name) || name.Length > 200) return ApiProblem.Invalid(context, "Provide the image file name.");
        if (!Enum.TryParse<ClinicalImageKind>(kind, true, out var parsedKind) || !Enum.IsDefined(parsedKind))
            return ApiProblem.Invalid(context, "Choose the image type: bitewing, periapical, panoramic, photo or other.");
        var toothList = new List<int>();
        foreach (var part in (teeth ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, CultureInfo.InvariantCulture, out var number)) return ApiProblem.Invalid(context, "Teeth are numbers.");
            toothList.Add(number);
        }

        if (ValidTeeth([.. toothList]) is { } teethProblem) return ApiProblem.Invalid(context, teethProblem);
        var now = clock.GetUtcNow();
        var taken = now;
        if (!string.IsNullOrWhiteSpace(takenAt) && (!Scheduling.ScheduleTime.TryInstant(takenAt, out taken) || taken > now.AddMinutes(5)))
            return ApiProblem.Invalid(context, "Enter when the image was taken, not in the future, with a UTC offset.");
        if (pixelSpacingMm is <= 0 or > 1) return ApiProblem.Invalid(context, "Pixel spacing is a small number of millimetres, above 0 and at most 1.");
        if (!await database.Patients.AnyAsync(item => item.Id == id && item.Active, token)) return Results.NotFound();

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = MaxBytes + 1;
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await context.Request.Body.ReadAsync(chunk, token)) > 0)
        {
            if (buffer.Length + read > MaxBytes) return ApiProblem.Result(context, 413, "Images can be at most 20 MB.", "IMAGE_TOO_LARGE");
            buffer.Write(chunk, 0, read);
        }

        var content = buffer.ToArray();
        var type = Detect(content);
        if (type is null) return ApiProblem.Invalid(context, "Upload a PNG or JPEG image.");

        var actor = ApiProblem.ActorId(context);
        var image = new ClinicalImage
        {
            Id = Guid.NewGuid(),
            PatientId = id,
            Kind = parsedKind,
            Teeth = [.. toothList.Order()],
            TakenAt = taken.ToUniversalTime(),
            FileName = name,
            ContentType = type,
            SizeBytes = content.Length,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(content)),
            Content = content,
            PixelSpacingMm = pixelSpacingMm,
            UploadedById = actor,
            UploadedAt = now
        };
        image.Initialize(actor, now);
        database.ClinicalImages.Add(image);
        await database.SaveChangesAsync(token);
        return Results.Created($"/api/v1/images/{image.Id}/file", await ResponseAsync(database, image.Id, token));
    }

    private static async Task<ClinicalImageResponse> ResponseAsync(PmsDbContext database, Guid id, CancellationToken token) =>
        await (from image in database.ClinicalImages.AsNoTracking()
               join staff in database.Staff on image.UploadedById equals staff.Id
               where image.Id == id
               select new ClinicalImageResponse(image.Id, image.PatientId, image.Kind, image.Teeth, image.TakenAt, image.FileName,
                   image.ContentType, image.SizeBytes, image.Notes, image.PixelSpacingMm, staff.Name, image.UploadedAt,
                   database.ImageAnnotations.Count(note => note.ImageId == image.Id), image.Version)).SingleAsync(token);

    private static async Task<IResult> FileAsync(Guid id, HttpContext context, PmsDbContext database, CancellationToken token)
    {
        var file = await database.ClinicalImages.AsNoTracking().Where(item => item.Id == id)
            .Select(item => new { item.Content, item.ContentType, item.Sha256 }).SingleOrDefaultAsync(token);
        if (file is null) return Results.NotFound();
        // The bytes never change, so the browser may keep them; it is still a private, signed-in response.
        context.Response.Headers.CacheControl = "private, max-age=86400, immutable";
        return Results.File(file.Content, file.ContentType, entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{file.Sha256}\""));
    }

    private static async Task<IResult> UpdateAsync(Guid id, UpdateImageRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token)
    {
        if (!Enum.IsDefined(request.Kind)) return ApiProblem.Invalid(context, "Choose a valid image type.");
        if (ValidTeeth(request.Teeth) is { } teethProblem) return ApiProblem.Invalid(context, teethProblem);
        var now = clock.GetUtcNow();
        if (!Scheduling.ScheduleTime.TryInstant(request.TakenAt, out var taken) || taken > now.AddMinutes(5))
            return ApiProblem.Invalid(context, "Enter when the image was taken, not in the future, with a UTC offset.");
        if (request.PixelSpacingMm is <= 0 or > 1) return ApiProblem.Invalid(context, "Pixel spacing must be above 0 and at most 1 mm.");
        if (request.Notes is { Length: > 1000 }) return ApiProblem.Invalid(context, "Keep notes under 1,000 characters.");
        var image = await database.ClinicalImages.SingleOrDefaultAsync(item => item.Id == id, token);
        if (image is null) return Results.NotFound();
        if (image.Version != request.ExpectedVersion) return ApiProblem.Stale(context);
        image.Kind = request.Kind;
        image.Teeth = [.. request.Teeth.Order()];
        image.TakenAt = taken.ToUniversalTime();
        image.Notes = FieldValues.TrimmedOrNull(request.Notes);
        image.PixelSpacingMm = request.PixelSpacingMm;
        image.MarkChanged(ApiProblem.ActorId(context), now);
        try
        {
            await database.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblem.Stale(context);
        }

        return Results.Ok(await ResponseAsync(database, id, token));
    }

    private static async Task<IResult> AnnotationsAsync(Guid id, HttpContext context, PmsDbContext database, CancellationToken token)
    {
        if (!await database.ClinicalImages.AnyAsync(item => item.Id == id, token)) return Results.NotFound();
        var actor = ApiProblem.ActorId(context);
        var rows = await (from note in database.ImageAnnotations.AsNoTracking()
                          join staff in database.Staff on note.AuthorId equals staff.Id
                          where note.ImageId == id
                          orderby note.CreatedAt
                          select new AnnotationResponse(note.Id, note.Kind, note.X1, note.Y1, note.X2, note.Y2, note.Text,
                              staff.Name, note.CreatedAt, note.AuthorId == actor)).ToListAsync(token);
        return Results.Ok(rows);
    }

    private static async Task<IResult> AnnotateAsync(Guid id, AnnotationRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token)
    {
        static bool Unit(double? value) => value is null || (value >= 0 && value <= 1 && double.IsFinite(value.Value));
        var text = FieldValues.TrimmedOrNull(request.Text);
        var measure = request.Kind == "measure";
        if (request.Kind is not ("note" or "measure") || !Unit(request.X1) || !Unit(request.Y1) || !Unit(request.X2) ||
            !Unit(request.Y2) || (measure && (request.X2 is null || request.Y2 is null)) || (!measure && text is null) ||
            text is { Length: > 500 })
            return ApiProblem.Invalid(context, "A note needs a point and text; a measurement needs two points, all inside the image.");
        if (!await database.ClinicalImages.AnyAsync(item => item.Id == id, token)) return Results.NotFound();
        var note = new ImageAnnotation
        {
            Id = Guid.NewGuid(),
            ImageId = id,
            Kind = request.Kind,
            X1 = request.X1,
            Y1 = request.Y1,
            X2 = measure ? request.X2 : null,
            Y2 = measure ? request.Y2 : null,
            Text = text,
            AuthorId = ApiProblem.ActorId(context),
            CreatedAt = clock.GetUtcNow()
        };
        database.ImageAnnotations.Add(note);
        await database.SaveChangesAsync(token);
        var author = await database.Staff.Where(staff => staff.Id == note.AuthorId).Select(staff => staff.Name).SingleAsync(token);
        return Results.Ok(new AnnotationResponse(note.Id, note.Kind, note.X1, note.Y1, note.X2, note.Y2, note.Text, author,
            note.CreatedAt, true));
    }

    private static async Task<IResult> DeleteAnnotationAsync(Guid id, HttpContext context, PmsDbContext database, CancellationToken token)
    {
        var note = await database.ImageAnnotations.SingleOrDefaultAsync(item => item.Id == id, token);
        if (note is null) return Results.NotFound();
        // Only the author removes their own mark; others add their own instead of editing someone else's reading.
        if (note.AuthorId != ApiProblem.ActorId(context))
            return ApiProblem.Result(context, 403, "Only the person who added a mark can remove it.", "ACCESS_DENIED");
        database.ImageAnnotations.Remove(note);
        await database.SaveChangesAsync(token);
        return Results.NoContent();
    }
}

internal static class ClinicalImageMapping
{
    public static void MapClinicalImages(this ModelBuilder builder)
    {
        builder.Entity<ClinicalImage>(entity =>
        {
            entity.ToTable("clinical_image");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.Teeth).HasColumnName("teeth");
            entity.Property(item => item.TakenAt).HasColumnName("taken_at");
            entity.Property(item => item.FileName).HasColumnName("file_name").HasMaxLength(200);
            entity.Property(item => item.ContentType).HasColumnName("content_type").HasMaxLength(40);
            entity.Property(item => item.SizeBytes).HasColumnName("size_bytes");
            entity.Property(item => item.Sha256).HasColumnName("sha256").HasMaxLength(64);
            entity.Property(item => item.Content).HasColumnName("content");
            entity.Property(item => item.Notes).HasColumnName("notes").HasMaxLength(1000);
            entity.Property(item => item.PixelSpacingMm).HasColumnName("pixel_spacing_mm").HasPrecision(8, 5);
            entity.Property(item => item.UploadedById).HasColumnName("uploaded_by_id");
            entity.Property(item => item.UploadedAt).HasColumnName("uploaded_at");
            entity.MapVersion();
            entity.HasIndex(item => new { item.PatientId, item.TakenAt });
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.UploadedById).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<ImageAnnotation>(entity =>
        {
            entity.ToTable("clinical_image_annotation");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.ImageId).HasColumnName("image_id");
            entity.Property(item => item.Kind).HasColumnName("kind").HasMaxLength(10);
            entity.Property(item => item.X1).HasColumnName("x1");
            entity.Property(item => item.Y1).HasColumnName("y1");
            entity.Property(item => item.X2).HasColumnName("x2");
            entity.Property(item => item.Y2).HasColumnName("y2");
            entity.Property(item => item.Text).HasColumnName("text").HasMaxLength(500);
            entity.Property(item => item.AuthorId).HasColumnName("author_id");
            entity.Property(item => item.CreatedAt).HasColumnName("created_at");
            entity.HasIndex(item => item.ImageId);
            entity.HasOne<ClinicalImage>().WithMany().HasForeignKey(item => item.ImageId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.AuthorId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
