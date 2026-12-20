using System.Security.Cryptography;
using DentalPMS.Api.Features.Appliances;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.ScanInbox;

public enum InboxStatus
{
    Waiting,
    Filed,
    Discarded
}

/// <summary>
/// A scan sent by an intraoral scanner (a simulated ScanOS feed), with the patient details typed on the scanner.
/// Clear matches are filed straight to the patient; doubtful or duplicate ones wait here for a person.
/// </summary>
public sealed class ScanInboxItem : VersionedRecord
{
    public Guid Id { get; init; }
    public required string Source { get; init; }
    public required string ExternalId { get; init; }
    public required string ScannerName { get; init; }
    public required string TypedName { get; init; }
    public DateOnly? TypedBirthDate { get; init; }
    public string? Arch { get; init; }
    public required string FileName { get; init; }
    public required string Format { get; init; }
    public long SizeBytes { get; init; }
    public required string Sha256 { get; init; }
    public required byte[] Content { get; init; }
    public bool Compressed { get; init; }
    public byte[]? ToothMap { get; init; }
    public DateTimeOffset ScannedAt { get; init; }
    public DateTimeOffset ReceivedAt { get; init; }
    public InboxStatus Status { get; set; }
    /// <summary>Why it is waiting, in words the front desk understands.</summary>
    public string? Reason { get; set; }
    public Guid? SuggestedPatientId { get; set; }
    public Guid? SuggestedAppointmentId { get; set; }
    public int Confidence { get; set; }
    public Guid? DuplicateOfScanId { get; set; }
    public Guid? FiledScanId { get; set; }
    public Guid? FiledPatientId { get; set; }
    public Guid? FiledById { get; set; }
    public DateTimeOffset? FiledAt { get; set; }
    public bool AutoFiled { get; set; }
}

public sealed record MatchCandidate(Guid PatientId, string FirstName, string LastName, DateOnly BirthDate);
public sealed record MatchResult(Guid PatientId, int Score, string Why);

/// <summary>Scores how well the name and birth date typed on the scanner fit each patient. Pure, so it can be tested.</summary>
public static class ScanMatcher
{
    public const int AutoFileScore = 100;

    public static List<MatchResult> Rank(string typedName, DateOnly? birthDate, IEnumerable<MatchCandidate> patients)
    {
        var (first, last) = Split(typedName);
        var results = new List<MatchResult>();
        foreach (var patient in patients)
        {
            var pFirst = Normalize(patient.FirstName);
            var pLast = Normalize(patient.LastName);
            var (score, why) = (first, last) switch
            {
                _ when last == pLast && first == pFirst => (100, "Name matches"),
                _ when last == pLast && first.Length > 0 && pFirst.StartsWith(first, StringComparison.Ordinal) => (85, "Last name matches, first name shortened"),
                _ when first == pFirst && Distance(last, pLast) <= 1 => (75, "First name matches, last name one letter off"),
                _ when last == pLast => (60, "Last name matches"),
                _ when first.Length > 0 && pFirst[0] == first[0] && Distance(last, pLast) <= 2 => (55, "Similar name"),
                _ => (0, "")
            };
            if (score == 0) continue;
            if (birthDate is DateOnly typed)
            {
                if (typed == patient.BirthDate)
                    (score, why) = (score == 100 ? 100 : Math.Max(score, 90), why + ", birth date matches");
                else
                    (score, why) = (Math.Min(score, 30), why + ", but the birth date doesn't");
            }
            else if (score == 100)
                (score, why) = (95, why + ", no birth date on the scan");

            results.Add(new MatchResult(patient.PatientId, score, why));
        }

        return results.OrderByDescending(item => item.Score).ThenBy(item => item.PatientId).ToList();
    }

    /// <summary>"Takahashi, Owen" or "Owen Takahashi" into first and last, lower case, letters only.</summary>
    public static (string First, string Last) Split(string typed)
    {
        if (typed.Contains(','))
        {
            var parts = typed.Split(',', 2);
            return (Normalize(parts[1].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? ""), Normalize(parts[0]));
        }

        var words = typed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length switch
        {
            0 => ("", ""),
            1 => ("", Normalize(words[0])),
            _ => (Normalize(words[0]), Normalize(words[^1]))
        };
    }

    public static string Normalize(string value) => new(value.ToLowerInvariant().Where(char.IsLetter).ToArray());

    public static int Distance(string a, string b)
    {
        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var current = new int[b.Length + 1];
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            previous = current;
        }

        return previous[b.Length];
    }
}

public sealed record InboxSuggestion(Guid PatientId, string Name, string PatientNumber, DateOnly BirthDate, int Score, string Why,
    Guid? AppointmentId, string? AppointmentLabel);

public sealed record InboxItemResponse(Guid Id, string Source, string ScannerName, string TypedName, DateOnly? TypedBirthDate,
    string? Arch, string FileName, string Format, long SizeBytes, DateTimeOffset ScannedAt, DateTimeOffset ReceivedAt,
    InboxStatus Status, string? Reason, int Confidence, bool AutoFiled, Guid? DuplicateOfScanId, Guid? FiledPatientId,
    string? FiledPatientName, string? FiledBy, DateTimeOffset? FiledAt, IReadOnlyList<InboxSuggestion> Suggestions, Guid Version);

public sealed record FileInboxRequest(Guid ExpectedVersion, Guid PatientId, Guid? AppointmentId);
public sealed record DiscardInboxRequest(Guid ExpectedVersion);

internal static class ScanInboxEndpoints
{
    public static void MapScanInbox(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("").RequireAuthorization("ManageAppointments").WithTags("Scan inbox");
        group.MapGet("/scan-inbox", ListAsync);
        group.MapGet("/scan-inbox/summary", async (PmsDbContext database, CancellationToken token) =>
            Results.Ok(new { waiting = await database.ScanInboxItems.CountAsync(item => item.Status == InboxStatus.Waiting, token) }));
        group.MapGet("/scan-inbox/{id:guid}/file", DownloadAsync);
        group.MapPost("/scan-inbox/scanos", ReceiveAsync);
        group.MapPost("/scan-inbox/{id:guid}/file", FileAsync);
        group.MapPost("/scan-inbox/{id:guid}/discard", DiscardAsync);
        // Demo only: pretend a scanner just sent a scan.
        api.MapPost("/scan-inbox/simulate", async (HttpContext context, PmsDbContext database, TimeProvider clock, IConfiguration configuration,
                CancellationToken token) =>
            await ScanInboxDemo.SimulateAsync(database, clock.GetUtcNow(), configuration["Demo:ScanLibrary"], ApiProblem.ActorId(context), token)
                is Guid id ? Results.Ok(await ProjectAsync(database, id, token)) : Results.NotFound())
            .RequireAuthorization("ManagePractice").WithTags("Scan inbox");
    }

    /// <summary>The simulated ScanOS push: the raw file in the body, the scanner's details in the query.</summary>
    private static async Task<IResult> ReceiveAsync(HttpContext context, PmsDbContext database, TimeProvider clock, CancellationToken token,
        string externalId, string fileName, string patientName, string? birthDate = null, string? arch = null, string? scanner = null,
        DateTimeOffset? scannedAt = null)
    {
        if (string.IsNullOrWhiteSpace(externalId) || externalId.Length > 80 || string.IsNullOrWhiteSpace(patientName) || patientName.Length > 120)
            return ApiProblem.Invalid(context, "Send the scanner's scan id and the patient name typed on the scanner.");
        DateOnly? dob = null;
        if (!string.IsNullOrWhiteSpace(birthDate))
        {
            if (!DateOnly.TryParseExact(birthDate, "yyyy-MM-dd", out var parsed)) return ApiProblem.Invalid(context, "Birth date must be YYYY-MM-DD.");
            dob = parsed;
        }

        arch = string.IsNullOrWhiteSpace(arch) ? null : arch.Trim().ToLowerInvariant();
        if (arch is not (null or "upper" or "lower")) return ApiProblem.Invalid(context, "Arch must be upper or lower.");

        // The scanner may resend after a dropped connection; the same scan id is the same scan.
        var existing = await database.ScanInboxItems.AsNoTracking().Where(item => item.ExternalId == externalId).Select(item => item.Id)
            .FirstOrDefaultAsync(token);
        if (existing != Guid.Empty) return Results.Ok(await ProjectAsync(database, existing, token));

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = ScanFormat.MaxBytes + 1;
        using var buffer = new MemoryStream();
        await context.Request.Body.CopyToAsync(buffer, token);
        if (buffer.Length > ScanFormat.MaxBytes) return ApiProblem.Result(context, 413, "Scans can be at most 50 MB.", "SCAN_TOO_LARGE");
        var content = buffer.ToArray();
        var name = Path.GetFileName(fileName.Trim());
        var format = ScanFormat.Detect(name, content);
        if (content.Length == 0 || format is null) return ApiProblem.Invalid(context, "Send a valid .stl, .ply or .obj scan file.");

        var item = await ReceiveCoreAsync(database, clock.GetUtcNow(), "ScanOS", externalId, scanner ?? "Intraoral scanner", patientName.Trim(),
            dob, arch, name, format, content, null, scannedAt ?? clock.GetUtcNow(), ApiProblem.ActorId(context), token);
        return Results.Ok(await ProjectAsync(database, item.Id, token));
    }

    /// <summary>Stores the scan and decides: filed straight away when the match is certain, otherwise waiting with a reason.</summary>
    internal static async Task<ScanInboxItem> ReceiveCoreAsync(PmsDbContext database, DateTimeOffset now, string source, string externalId,
        string scanner, string typedName, DateOnly? birthDate, string? arch, string fileName, string format, byte[] content, byte[]? toothMap,
        DateTimeOffset scannedAt, Guid receivedBy, CancellationToken token)
    {
        var sha = Convert.ToHexStringLower(SHA256.HashData(content));
        var (stored, compressed) = ScanStorage.Pack(content);
        var item = new ScanInboxItem
        {
            Id = Guid.NewGuid(),
            Source = source,
            ExternalId = externalId,
            ScannerName = scanner,
            TypedName = typedName,
            TypedBirthDate = birthDate,
            Arch = arch,
            FileName = fileName,
            Format = format,
            SizeBytes = content.Length,
            Sha256 = sha,
            Content = stored,
            Compressed = compressed,
            ToothMap = toothMap,
            ScannedAt = scannedAt,
            ReceivedAt = now,
            Status = InboxStatus.Waiting
        };
        item.Initialize(null, now);

        var ranked = await RankAsync(database, typedName, birthDate, token);
        var best = ranked.FirstOrDefault();
        var runnerUp = ranked.Skip(1).FirstOrDefault();
        item.SuggestedPatientId = best?.PatientId;
        item.Confidence = best?.Score ?? 0;
        if (best is not null) item.SuggestedAppointmentId = await VisitNearAsync(database, best.PatientId, scannedAt, token);

        var duplicate = await database.PatientScans.Where(scan => scan.Sha256 == sha).Select(scan => (Guid?)scan.Id).FirstOrDefaultAsync(token);
        var duplicateInInbox = await database.ScanInboxItems.AnyAsync(other => other.Sha256 == sha && other.Status == InboxStatus.Waiting, token);
        if (duplicate is not null || duplicateInInbox)
        {
            item.DuplicateOfScanId = duplicate;
            item.Reason = duplicate is not null
                ? "This exact file is already on a patient's record. File it again only if it's meant to be there twice."
                : "The same file is already waiting in the inbox.";
        }
        else if (best is null)
            item.Reason = $"No patient matches \"{typedName}\". Find the patient and file it, or discard it.";
        else if (best.Score >= ScanMatcher.AutoFileScore && (runnerUp is null || runnerUp.Score < 60))
        {
            database.ScanInboxItems.Add(item);
            File(database, item, best.PatientId, item.SuggestedAppointmentId, receivedBy, now, auto: true);
            await database.SaveChangesAsync(token);
            return item;
        }
        else if (runnerUp is not null && runnerUp.Score >= 60)
            item.Reason = "More than one patient could match. Choose the right one.";
        else
            item.Reason = best.Why.Contains("birth date doesn't", StringComparison.Ordinal)
                ? "The name is close, but the birth date doesn't match. Check before filing."
                : best.Why.Contains("no birth date", StringComparison.Ordinal)
                    ? "The scanner sent no birth date, so the match needs a person to confirm."
                    : "The name typed on the scanner isn't an exact match. Check before filing.";

        database.ScanInboxItems.Add(item);
        await database.SaveChangesAsync(token);
        return item;
    }

    private static async Task<List<MatchResult>> RankAsync(PmsDbContext database, string typedName, DateOnly? birthDate, CancellationToken token)
    {
        var patients = await database.Patients.AsNoTracking().Where(item => item.Active)
            .Select(item => new MatchCandidate(item.Id, item.FirstName, item.LastName, item.BirthDate)).ToListAsync(token);
        return ScanMatcher.Rank(typedName, birthDate, patients);
    }

    /// <summary>The patient's visit closest to the scan, within six hours either side, if any.</summary>
    private static async Task<Guid?> VisitNearAsync(PmsDbContext database, Guid patientId, DateTimeOffset scannedAt, CancellationToken token)
    {
        var from = scannedAt.AddHours(-6);
        var until = scannedAt.AddHours(6);
        var visits = await database.Appointments.AsNoTracking()
            .Where(item => item.PatientId == patientId && item.ScheduledStart >= from && item.ScheduledStart <= until &&
                           item.Status != AppointmentStatus.Cancelled && item.Status != AppointmentStatus.NoShow)
            .Select(item => new { item.Id, item.ScheduledStart }).ToListAsync(token);
        return visits.OrderBy(item => Math.Abs((item.ScheduledStart - scannedAt).TotalMinutes)).Select(item => (Guid?)item.Id).FirstOrDefault();
    }

    private static void File(PmsDbContext database, ScanInboxItem item, Guid patientId, Guid? appointmentId, Guid actor, DateTimeOffset now,
        bool auto)
    {
        var scan = new PatientScan
        {
            Id = Guid.NewGuid(),
            PatientId = patientId,
            FileName = item.FileName,
            Format = item.Format,
            SizeBytes = item.SizeBytes,
            Sha256 = item.Sha256,
            Content = item.Content,
            Compressed = item.Compressed,
            Arch = item.Arch,
            ToothMap = item.ToothMap,
            AppointmentId = appointmentId,
            UploadedById = actor,
            UploadedAt = now
        };
        database.PatientScans.Add(scan);
        item.Status = InboxStatus.Filed;
        item.FiledScanId = scan.Id;
        item.FiledPatientId = patientId;
        item.FiledById = auto ? null : actor;
        item.FiledAt = now;
        item.AutoFiled = auto;
        item.Reason = null;
        item.MarkChanged(actor, now);
    }

    private static async Task<IResult> FileAsync(Guid id, FileInboxRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, Segmentation.SegmentationService segmentation, CancellationToken token)
    {
        var item = await database.ScanInboxItems.SingleOrDefaultAsync(row => row.Id == id, token);
        if (item is null) return Results.NotFound();
        if (item.Version != request.ExpectedVersion || item.Status != InboxStatus.Waiting) return ApiProblem.Stale(context);
        if (!await database.Patients.AnyAsync(row => row.Id == request.PatientId && row.Active, token))
            return ApiProblem.Invalid(context, "Choose an active patient.");
        if (request.AppointmentId is Guid visit &&
            !await database.Appointments.AnyAsync(row => row.Id == visit && row.PatientId == request.PatientId, token))
            return ApiProblem.Invalid(context, "That visit belongs to another patient.");

        File(database, item, request.PatientId, request.AppointmentId, ApiProblem.ActorId(context), clock.GetUtcNow(), auto: false);
        try
        {
            await database.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblem.Stale(context);
        }

        // Demo branch: AI tooth labels made while it waited go with it onto the patient's record.
        await segmentation.ApplyToFiledScanAsync(id, token);
        return Results.Ok(await ProjectAsync(database, id, token));
    }

    private static async Task<IResult> DiscardAsync(Guid id, DiscardInboxRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token)
    {
        var item = await database.ScanInboxItems.SingleOrDefaultAsync(row => row.Id == id, token);
        if (item is null) return Results.NotFound();
        if (item.Version != request.ExpectedVersion || item.Status != InboxStatus.Waiting) return ApiProblem.Stale(context);
        item.Status = InboxStatus.Discarded;
        item.FiledById = ApiProblem.ActorId(context);
        item.FiledAt = clock.GetUtcNow();
        item.MarkChanged(item.FiledById, item.FiledAt.Value);
        try
        {
            await database.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblem.Stale(context);
        }

        return Results.Ok(await ProjectAsync(database, id, token));
    }

    private static async Task<IResult> DownloadAsync(Guid id, HttpContext context, PmsDbContext database, CancellationToken token)
    {
        var item = await database.ScanInboxItems.AsNoTracking().Where(row => row.Id == id)
            .Select(row => new { row.Content, row.Compressed, row.FileName }).SingleOrDefaultAsync(token);
        if (item is null) return Results.NotFound();
        context.Response.Headers.Vary = "Accept-Encoding";
        if (item.Compressed && context.Request.Headers.AcceptEncoding.ToString().Contains("gzip", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Headers.ContentEncoding = "gzip";
            return Results.File(item.Content, "application/octet-stream", item.FileName);
        }

        return Results.File(ScanStorage.Unpack(item.Content, item.Compressed), "application/octet-stream", item.FileName);
    }

    /// <summary>Waiting scans first, then the last two weeks of filed and discarded ones so auto-filing can be checked.</summary>
    private static async Task<IResult> ListAsync(PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var since = clock.GetUtcNow().AddDays(-14);
        var ids = await database.ScanInboxItems.AsNoTracking()
            .Where(item => item.Status == InboxStatus.Waiting || item.ReceivedAt >= since)
            .OrderBy(item => item.Status == InboxStatus.Waiting ? 0 : 1).ThenByDescending(item => item.ReceivedAt)
            .Select(item => item.Id).Take(100).ToListAsync(token);
        var result = new List<InboxItemResponse>();
        foreach (var id in ids) result.Add(await ProjectAsync(database, id, token));
        return Results.Ok(result);
    }

    private static async Task<InboxItemResponse> ProjectAsync(PmsDbContext database, Guid id, CancellationToken token)
    {
        var item = await database.ScanInboxItems.AsNoTracking().Where(row => row.Id == id).Select(row => new
        {
            row.Id,
            row.Source,
            row.ScannerName,
            row.TypedName,
            row.TypedBirthDate,
            row.Arch,
            row.FileName,
            row.Format,
            row.SizeBytes,
            row.ScannedAt,
            row.ReceivedAt,
            row.Status,
            row.Reason,
            row.Confidence,
            row.AutoFiled,
            row.DuplicateOfScanId,
            row.FiledPatientId,
            row.FiledById,
            row.FiledAt,
            row.SuggestedAppointmentId,
            row.Version
        }).SingleAsync(token);
        var filedName = item.FiledPatientId is null ? null : await database.Patients.Where(row => row.Id == item.FiledPatientId)
            .Select(row => row.FirstName + " " + row.LastName).SingleOrDefaultAsync(token);
        var filedBy = item.FiledById is null ? null : await database.Staff.Where(row => row.Id == item.FiledById)
            .Select(row => row.Name).SingleOrDefaultAsync(token);

        var suggestions = new List<InboxSuggestion>();
        if (item.Status == InboxStatus.Waiting)
        {
            var zone = await Labs.LabCaseEndpoints.ZoneAsync(database, token);
            foreach (var match in (await RankAsync(database, item.TypedName, item.TypedBirthDate, token)).Take(3))
            {
                var patient = await database.Patients.AsNoTracking().Where(row => row.Id == match.PatientId)
                    .Select(row => new { row.FirstName, row.LastName, row.PatientNumber, row.BirthDate }).SingleAsync(token);
                var visitId = await VisitNearAsync(database, match.PatientId, item.ScannedAt, token);
                string? label = null;
                if (visitId is Guid visit)
                {
                    var row = await (from appointment in database.Appointments
                                     join type in database.AppointmentTypes on appointment.AppointmentTypeId equals type.Id
                                     where appointment.Id == visit
                                     select new { appointment.ScheduledStart, type.Name }).SingleAsync(token);
                    label = $"{row.Name}, {TimeZoneInfo.ConvertTime(row.ScheduledStart, zone):MMM d h:mm tt}";
                }

                suggestions.Add(new InboxSuggestion(match.PatientId, $"{patient.FirstName} {patient.LastName}", patient.PatientNumber,
                    patient.BirthDate, match.Score, match.Why, visitId, label));
            }
        }

        return new InboxItemResponse(item.Id, item.Source, item.ScannerName, item.TypedName, item.TypedBirthDate, item.Arch, item.FileName,
            item.Format, item.SizeBytes, item.ScannedAt, item.ReceivedAt, item.Status, item.Reason, item.Confidence, item.AutoFiled,
            item.DuplicateOfScanId, item.FiledPatientId, filedName, filedBy, item.FiledAt, suggestions, item.Version);
    }
}

internal static class ScanInboxMapping
{
    public static void MapScanInbox(this ModelBuilder builder)
    {
        builder.Entity<ScanInboxItem>(entity =>
        {
            entity.ToTable("scan_inbox_item");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.Source).HasColumnName("source").HasMaxLength(40);
            entity.Property(item => item.ExternalId).HasColumnName("external_id").HasMaxLength(80);
            entity.HasIndex(item => item.ExternalId).IsUnique();
            entity.Property(item => item.ScannerName).HasColumnName("scanner_name").HasMaxLength(120);
            entity.Property(item => item.TypedName).HasColumnName("typed_name").HasMaxLength(120);
            entity.Property(item => item.TypedBirthDate).HasColumnName("typed_birth_date");
            entity.Property(item => item.Arch).HasColumnName("arch").HasMaxLength(8);
            entity.Property(item => item.FileName).HasColumnName("file_name").HasMaxLength(255);
            entity.Property(item => item.Format).HasColumnName("format").HasMaxLength(8);
            entity.Property(item => item.SizeBytes).HasColumnName("size_bytes");
            entity.Property(item => item.Sha256).HasColumnName("sha256").HasMaxLength(64);
            entity.HasIndex(item => item.Sha256);
            entity.Property(item => item.Content).HasColumnName("content");
            entity.Property(item => item.Compressed).HasColumnName("compressed");
            entity.Property(item => item.ToothMap).HasColumnName("tooth_map");
            entity.Property(item => item.ScannedAt).HasColumnName("scanned_at");
            entity.Property(item => item.ReceivedAt).HasColumnName("received_at");
            entity.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
            entity.HasIndex(item => item.Status);
            entity.Property(item => item.Reason).HasColumnName("reason").HasMaxLength(300);
            entity.Property(item => item.SuggestedPatientId).HasColumnName("suggested_patient_id");
            entity.Property(item => item.SuggestedAppointmentId).HasColumnName("suggested_appointment_id");
            entity.Property(item => item.Confidence).HasColumnName("confidence");
            entity.Property(item => item.DuplicateOfScanId).HasColumnName("duplicate_of_scan_id");
            entity.Property(item => item.FiledScanId).HasColumnName("filed_scan_id");
            entity.Property(item => item.FiledPatientId).HasColumnName("filed_patient_id");
            entity.Property(item => item.FiledById).HasColumnName("filed_by_id");
            entity.Property(item => item.FiledAt).HasColumnName("filed_at");
            entity.Property(item => item.AutoFiled).HasColumnName("auto_filed");
            entity.MapVersion();
        });
    }
}
