using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Features.Messaging;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Intake;

/// <summary>
/// A link for one visit that the patient opens on their phone without an account. Only a hash of the token is
/// stored, it expires two days after the visit, and staff can revoke it.
/// </summary>
public sealed class VisitLink
{
    public Guid Id { get; init; }
    public required string TokenHash { get; init; }
    public Guid AppointmentId { get; init; }
    public Guid PatientId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid CreatedById { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset? LastOpenedAt { get; set; }
}

/// <summary>What the patient sent from the intake form. Nothing in it changes the record until staff accept it.</summary>
public sealed class IntakeSubmission
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public Guid? VisitLinkId { get; init; }
    public DateTimeOffset SubmittedAt { get; set; }
    public required string Payload { get; set; }
    public required string SignatureName { get; set; }
    /// <summary>Pending, Applied or Dismissed.</summary>
    public string Status { get; set; } = "Pending";
    public DateTimeOffset? ReviewedAt { get; set; }
    public Guid? ReviewedById { get; set; }
}

public sealed record IntakeForm(string? Phone, string? Email, IReadOnlyList<string>? Allergies, IReadOnlyList<string>? Medications,
    IReadOnlyList<string>? Conditions, string? Notes, bool? TextConsent, string SignatureName);

internal static class IntakeMapping
{
    public static void MapIntake(this ModelBuilder builder)
    {
        builder.Entity<VisitLink>(entity =>
        {
            entity.ToTable("visit_link");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.TokenHash).HasColumnName("token_hash").HasMaxLength(64);
            entity.Property(item => item.AppointmentId).HasColumnName("appointment_id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.CreatedAt).HasColumnName("created_at");
            entity.Property(item => item.CreatedById).HasColumnName("created_by_id");
            entity.Property(item => item.ExpiresAt).HasColumnName("expires_at");
            entity.Property(item => item.RevokedAt).HasColumnName("revoked_at");
            entity.Property(item => item.LastOpenedAt).HasColumnName("last_opened_at");
            entity.HasIndex(item => item.TokenHash).IsUnique();
            entity.HasOne<Appointment>().WithMany().HasForeignKey(item => item.AppointmentId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<IntakeSubmission>(entity =>
        {
            entity.ToTable("intake_submission");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.VisitLinkId).HasColumnName("visit_link_id");
            entity.Property(item => item.SubmittedAt).HasColumnName("submitted_at");
            entity.Property(item => item.Payload).HasColumnName("payload").HasColumnType("jsonb");
            entity.Property(item => item.SignatureName).HasColumnName("signature_name").HasMaxLength(120);
            entity.Property(item => item.Status).HasColumnName("status").HasMaxLength(12);
            entity.Property(item => item.ReviewedAt).HasColumnName("reviewed_at");
            entity.Property(item => item.ReviewedById).HasColumnName("reviewed_by_id");
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(item => new { item.PatientId, item.Status });
        });
    }
}

public sealed record VisitPageResponse(string Practice, string? PracticePhone, string FirstName, DateTimeOffset Start, string Type,
    string Provider, bool Confirmed, bool CanConfirm, bool IntakeSent, string PatientOwes,
    IReadOnlyList<VisitTreatment> Treatment);
public sealed record VisitTreatment(string Procedure, string? Tooth, string Fee, string Status);
public sealed record IntakeItem(string Kind, string Text, bool New);
public sealed record IntakeReview(Guid Id, DateTimeOffset SubmittedAt, string SignatureName, string? Phone, string? Email,
    bool PhoneChanged, bool EmailChanged, bool? TextConsent, IReadOnlyList<IntakeItem> History, string? Notes);
/// <summary>SubmittedAt is the version of the form the reviewer saw; a newer resend from the patient is refused.</summary>
public sealed record ApplyIntakeRequest(bool Contact, IReadOnlyList<int>? HistoryItems, DateTimeOffset? SubmittedAt);

internal static class VisitPageEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapVisitPageEndpoints(this RouteGroupBuilder api)
    {
        var staff = api.MapGroup("").RequireAuthorization(Permissions.ManageAppointments).WithTags("Visit page");
        staff.MapPost("/appointments/{id:guid}/visit-link", CreateLinkAsync);
        staff.MapPost("/appointments/{id:guid}/visit-link/revoke", RevokeAsync);
        var review = api.MapGroup("").RequireAuthorization(Permissions.ManagePatientDemographics).WithTags("Intake");
        review.MapGet("/patients/{id:guid}/intake", PendingAsync);
        review.MapPost("/intake/{id:guid}/apply", ApplyAsync);
        review.MapPost("/intake/{id:guid}/dismiss", DismissAsync);

        // The patient's own page: no staff account, only the link's token.
        var visit = api.MapGroup("/visit/{token}").AllowAnonymous().RequireRateLimiting("visit-page").WithTags("Visit page");
        visit.MapGet("", ReadAsync);
        visit.MapPost("/confirm", ConfirmAsync);
        visit.MapPost("/intake", SubmitAsync);
    }

    internal static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static async Task<IResult> CreateLinkAsync(Guid id, bool? text, HttpContext context, PmsDbContext database,
        MessagingService messaging, TimeProvider clock, CancellationToken token)
    {
        var visit = await database.Appointments.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (visit is null) return Results.NotFound();
        if (visit.Status is AppointmentStatus.Cancelled or AppointmentStatus.NoShow or AppointmentStatus.CheckedOut)
            return ApiProblem.Result(context, 409, "This visit is over or cancelled.", "INVALID_APPOINTMENT_STATE");
        var now = clock.GetUtcNow();
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var link = new VisitLink
        {
            Id = Guid.NewGuid(),
            TokenHash = Hash(secret),
            AppointmentId = visit.Id,
            PatientId = visit.PatientId,
            CreatedAt = now,
            CreatedById = ApiProblem.ActorId(context),
            ExpiresAt = visit.ScheduledEnd.AddDays(2)
        };
        database.VisitLinks.Add(link);
        var path = $"/visit/{secret}";
        string? sent = null;
        if (text == true)
        {
            var patient = await database.Patients.AsNoTracking().SingleAsync(item => item.Id == visit.PatientId, token);
            var practice = await database.Practice.AsNoTracking().Select(item => item.Name).SingleAsync(token);
            var url = $"{context.Request.Scheme}://{context.Request.Host}{path}";
            var (message, error) = await messaging.SendAsync(patient, MessageChannel.Text, "VisitLink",
                $"Hi {patient.FirstName}, {practice} here. Before your visit, please check your details and health history: {url}",
                visit.Id, link.CreatedById, token);
            sent = message is null ? error : "Sent";
        }

        await database.SaveChangesAsync(token);
        return Results.Ok(new { path, expiresAt = link.ExpiresAt, text = sent });
    }

    private static async Task<IResult> RevokeAsync(Guid id, PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var now = clock.GetUtcNow();
        await database.VisitLinks.Where(item => item.AppointmentId == id && item.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.RevokedAt, now), token);
        return Results.NoContent();
    }

    private static async Task<(VisitLink? Link, Appointment? Visit)> FindAsync(string token, PmsDbContext database, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (token.Length is < 20 or > 64) return (null, null);
        var hash = Hash(token);
        var link = await database.VisitLinks.SingleOrDefaultAsync(item => item.TokenHash == hash, cancellationToken);
        if (link is null || link.RevokedAt is not null || link.ExpiresAt < now) return (null, null);
        var visit = await database.Appointments.SingleOrDefaultAsync(item => item.Id == link.AppointmentId, cancellationToken);
        return visit is null || visit.Status is AppointmentStatus.Cancelled or AppointmentStatus.NoShow ? (null, null) : (link, visit);
    }

    // One message for every unknown, expired or revoked link, so the page reveals nothing about which it was.
    private static IResult Gone(HttpContext context) =>
        ApiProblem.Result(context, 404, "This link has expired. Please call the office for a new one.", "LINK_EXPIRED");

    private static async Task<IResult> ReadAsync(string token, HttpContext context, PmsDbContext database, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var (link, visit) = await FindAsync(token, database, now, cancellationToken);
        if (link is null || visit is null) return Gone(context);
        link.LastOpenedAt = now;
        await database.SaveChangesAsync(cancellationToken);
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";

        var patient = await database.Patients.AsNoTracking().SingleAsync(item => item.Id == visit.PatientId, cancellationToken);
        var practice = await database.Practice.AsNoTracking().SingleAsync(cancellationToken);
        var type = await database.AppointmentTypes.Where(item => item.Id == visit.AppointmentTypeId).Select(item => item.Name)
            .SingleAsync(cancellationToken);
        var provider = await database.Providers.Where(item => item.Id == visit.ProviderId).Select(item => item.DisplayName)
            .SingleAsync(cancellationToken);
        var (today, zone) = await AccountEndpoints.TodayAsync(database, clock, cancellationToken);
        var entries = await database.LedgerTransactions.AsNoTracking().Where(item => item.PatientId == patient.Id)
            .Select(item => new AccountEntry(item.Id, item.Type, item.Amount, database.ChargeSettlements.Where(settled => settled.ChargeId == item.Id).Select(settled => (decimal?)settled.Amount).FirstOrDefault() ?? item.InsuranceEstimate, item.PaymentMethod,
                item.ReferenceTransactionId, item.TransactionAt)).ToListAsync(cancellationToken);
        var owes = AccountMath.Summarize(entries, today, zone).PatientPortion;
        var treatment = await database.TreatmentItems.AsNoTracking()
            .Where(item => item.Plan.PatientId == patient.Id &&
                (item.Status == TreatmentStatus.Proposed || item.Status == TreatmentStatus.Accepted || item.Status == TreatmentStatus.Scheduled))
            .OrderBy(item => item.CreatedAt)
            .Select(item => new { item.ProcedureName, item.ToothNumber, item.QuotedFee, item.Status }).ToListAsync(cancellationToken);
        var sent = await database.IntakeSubmissions.AnyAsync(item => item.VisitLinkId == link.Id, cancellationToken);
        return Results.Ok(new VisitPageResponse(practice.Name, practice.Phone, patient.FirstName, visit.ScheduledStart, type, provider,
            visit.ConfirmedAt is not null, visit.Status == AppointmentStatus.Scheduled && visit.ScheduledStart > now, sent,
            owes.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
            treatment.Select(item => new VisitTreatment(item.ProcedureName,
                item.ToothNumber is int tooth ? ToothNotation.Label(tooth) : null,
                item.QuotedFee.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                item.Status == TreatmentStatus.Proposed ? "Recommended" : "Planned")).ToList()));
    }

    private static async Task<IResult> ConfirmAsync(string token, HttpContext context, PmsDbContext database, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var (link, visit) = await FindAsync(token, database, now, cancellationToken);
        if (link is null || visit is null) return Gone(context);
        if (visit.Status != AppointmentStatus.Scheduled || visit.ScheduledStart <= now)
            return ApiProblem.Result(context, 409, "This visit can no longer be confirmed online.", "INVALID_APPOINTMENT_STATE");
        visit.ConfirmedAt ??= now;
        visit.ConfirmedVia ??= "Visit page";
        await database.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> SubmitAsync(string token, IntakeForm form, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var (link, visit) = await FindAsync(token, database, now, cancellationToken);
        if (link is null || visit is null) return Gone(context);
        var lists = new[] { form.Allergies, form.Medications, form.Conditions };
        if (!FieldValues.Required(form.SignatureName, 120) || !FieldValues.Optional(form.Phone, 30) ||
            !FieldValues.Optional(form.Email, 254) || !FieldValues.Optional(form.Notes, 1000) ||
            lists.Any(list => list is { Count: > 30 } || list?.Any(item => string.IsNullOrWhiteSpace(item) || item.Length > 200) == true) ||
            (form.Email is { Length: > 0 } email && !email.Contains('@')))
            return ApiProblem.Invalid(context, "Check the form: type your name to sign, and keep each answer short.");

        var clean = form with
        {
            Phone = FieldValues.TrimmedOrNull(form.Phone),
            Email = FieldValues.TrimmedOrNull(form.Email),
            Allergies = form.Allergies?.Select(item => item.Trim()).Distinct().ToList(),
            Medications = form.Medications?.Select(item => item.Trim()).Distinct().ToList(),
            Conditions = form.Conditions?.Select(item => item.Trim()).Distinct().ToList(),
            Notes = FieldValues.TrimmedOrNull(form.Notes),
            SignatureName = form.SignatureName.Trim()
        };
        // Sending again replaces what is still waiting for review, rather than piling up copies.
        var pending = await database.IntakeSubmissions.SingleOrDefaultAsync(item => item.VisitLinkId == link.Id &&
            item.Status == "Pending", cancellationToken);
        if (pending is null)
        {
            pending = new IntakeSubmission
            {
                Id = Guid.NewGuid(),
                PatientId = visit.PatientId,
                VisitLinkId = link.Id,
                Payload = "{}",
                SignatureName = clean.SignatureName
            };
            database.IntakeSubmissions.Add(pending);
        }

        pending.Payload = JsonSerializer.Serialize(clean, Json);
        pending.SignatureName = clean.SignatureName;
        pending.SubmittedAt = now;
        await database.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }

    private static async Task<List<MedicalHistoryEntry>> CurrentHistoryAsync(PmsDbContext database, Guid patientId,
        CancellationToken token) =>
        await database.MedicalHistory.AsNoTracking().Where(item => item.PatientId == patientId && item.Active &&
            !database.MedicalHistory.Any(next => next.SupersedesId == item.Id)).ToListAsync(token);

    private static IntakeReview Review(IntakeSubmission submission, Patient patient, List<MedicalHistoryEntry> history)
    {
        var form = JsonSerializer.Deserialize<IntakeForm>(submission.Payload, Json)!;
        bool Known(MedicalHistoryType type, string text) => history.Any(item => item.Type == type &&
            string.Equals(item.Text.Trim(), text, StringComparison.OrdinalIgnoreCase));
        var items = (form.Allergies ?? []).Select(text => new IntakeItem("Allergy", text, !Known(MedicalHistoryType.Allergy, text)))
            .Concat((form.Medications ?? []).Select(text => new IntakeItem("Medication", text, !Known(MedicalHistoryType.Medication, text))))
            .Concat((form.Conditions ?? []).Select(text => new IntakeItem("Condition", text, !Known(MedicalHistoryType.Condition, text))))
            .ToList();
        return new IntakeReview(submission.Id, submission.SubmittedAt, submission.SignatureName, form.Phone, form.Email,
            form.Phone is not null && form.Phone != patient.Phone, form.Email is not null &&
            !string.Equals(form.Email, patient.Email, StringComparison.OrdinalIgnoreCase), form.TextConsent, items, form.Notes);
    }

    private static async Task<IResult> PendingAsync(Guid id, PmsDbContext database, CancellationToken token)
    {
        var patient = await database.Patients.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (patient is null) return Results.NotFound();
        var submissions = await database.IntakeSubmissions.AsNoTracking()
            .Where(item => item.PatientId == id && item.Status == "Pending").OrderBy(item => item.SubmittedAt).ToListAsync(token);
        var history = await CurrentHistoryAsync(database, id, token);
        return Results.Ok(submissions.Select(item => Review(item, patient, history)).ToList());
    }

    /// <summary>
    /// Accepts the parts staff tick. Contact details are any staff member's call; health history needs a dentist or
    /// hygienist, because it becomes part of the clinical record under their name.
    /// </summary>
    private static async Task<IResult> ApplyAsync(Guid id, ApplyIntakeRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token)
    {
        var submission = await database.IntakeSubmissions.SingleOrDefaultAsync(item => item.Id == id, token);
        if (submission is null) return Results.NotFound();
        if (submission.Status != "Pending")
            return ApiProblem.Result(context, 409, "This form was already reviewed.", "ALREADY_REVIEWED");
        if (request.SubmittedAt is not { } seen || seen.ToUniversalTime() != submission.SubmittedAt.ToUniversalTime())
            return ApiProblem.Result(context, 409, "The patient sent the form again. Review the new answers.", "INTAKE_CHANGED");
        var patient = await database.Patients.SingleAsync(item => item.Id == submission.PatientId, token);
        var history = await CurrentHistoryAsync(database, patient.Id, token);
        var review = Review(submission, patient, history);
        var chosen = (request.HistoryItems ?? []).Distinct().ToList();
        if (chosen.Any(index => index < 0 || index >= review.History.Count))
            return ApiProblem.Invalid(context, "Choose items from this form.");
        if (chosen.Count > 0 && !StaffRoles.IsTreating(context.User))
            return ApiProblem.Result(context, 403, "A dentist or hygienist must accept health history.", "CLINICAL_REVIEW_REQUIRED");

        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        if (request.Contact)
        {
            if (review.PhoneChanged) patient.Phone = review.Phone;
            if (review.EmailChanged) patient.Email = review.Email;
            patient.MarkChanged(actor, now);
            if (review.TextConsent is bool consent)
            {
                var preference = await database.ContactPreferences.SingleOrDefaultAsync(item => item.PatientId == patient.Id, token);
                if (preference is null)
                {
                    preference = new ContactPreference { PatientId = patient.Id };
                    database.ContactPreferences.Add(preference);
                }

                if (!(consent && preference.TextOptedOutAt is not null))
                {
                    preference.TextConsent = consent;
                    preference.UpdatedAt = now;
                    preference.UpdatedById = actor;
                    preference.Source = "Intake form";
                }
            }
        }

        foreach (var index in chosen)
        {
            var item = review.History[index];
            if (!item.New) continue;
            database.MedicalHistory.Add(new MedicalHistoryEntry
            {
                Id = Guid.NewGuid(),
                PatientId = patient.Id,
                Type = Enum.Parse<MedicalHistoryType>(item.Kind),
                Text = item.Text,
                Active = true,
                AuthorId = actor,
                RecordedAt = now,
                ReviewedById = actor
            });
        }

        submission.Status = "Applied";
        submission.ReviewedAt = now;
        submission.ReviewedById = actor;
        await database.SaveChangesAsync(token);
        return Results.NoContent();
    }

    private static async Task<IResult> DismissAsync(Guid id, HttpContext context, PmsDbContext database, TimeProvider clock,
        CancellationToken token)
    {
        var submission = await database.IntakeSubmissions.SingleOrDefaultAsync(item => item.Id == id, token);
        if (submission is null) return Results.NotFound();
        submission.Status = "Dismissed";
        submission.ReviewedAt = clock.GetUtcNow();
        submission.ReviewedById = ApiProblem.ActorId(context);
        await database.SaveChangesAsync(token);
        return Results.NoContent();
    }
}
