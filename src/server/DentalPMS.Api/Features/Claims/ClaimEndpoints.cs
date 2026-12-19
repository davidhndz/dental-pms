using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Claims;

public sealed record ClaimLineResponse(Guid Id, string Code, string Description, int? Tooth, string Surfaces, DateOnly? ServiceDate,
    string Fee, string Estimate, string? Paid, string? PayerNote);
public sealed record ClaimResponse(Guid Id, string Number, Guid PatientId, string PatientName, string Carrier, string Plan,
    string MemberId, string Rank, bool Predetermination, string Status, DateTimeOffset CreatedAt, DateTimeOffset? SentAt,
    string? PayerReference, string? AttachmentNote, string Fee, string Estimate, string? Paid, IReadOnlyList<ClaimIssue> Issues,
    IReadOnlyList<ClaimLineResponse> Lines);
public sealed record ClaimSummary(int Drafts, int Ready, int Sent, int NeedsReview, string OutstandingEstimate);
public sealed record ClaimsPage(ClaimSummary Summary, IReadOnlyList<ClaimResponse> Claims, string Clearinghouse);
public sealed record SendClaimsRequest(IReadOnlyList<Guid>? Ids);
public sealed record AttachmentRequest(string? Note);
public sealed record PredeterminationRequest(IReadOnlyList<Guid> TreatmentItemIds);
public sealed record EligibilityRow(Guid PatientId, string PatientName, string Carrier, DateOnly ForDate, bool Active, string Summary,
    string? MaximumLeft, DateTimeOffset CheckedAt);

internal static class ClaimEndpoints
{
    public static void MapClaimEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("").RequireAuthorization(Permissions.RecordPayments).WithTags("Claims");
        group.MapGet("/claims", ListAsync);
        group.MapPost("/claims/build", BuildAsync);
        group.MapPost("/claims/send", SendAsync);
        group.MapPost("/claims/receive", ReceiveAsync);
        group.MapPut("/claims/{id:guid}/attachment", AttachAsync);
        group.MapPost("/claims/{id:guid}/accept", AcceptAsync);
        group.MapPost("/claims/{id:guid}/void", VoidAsync);
        group.MapPost("/patients/{id:guid}/predeterminations", PredetermineAsync);
        group.MapGet("/eligibility", EligibilityAsync);
        group.MapPost("/eligibility/run", RunEligibilityAsync);
    }

    private static async Task<IResult> ListAsync(PmsDbContext database, ClaimService claims, IClearinghouse clearinghouse,
        CancellationToken token, string? status = null, Guid? patientId = null)
    {
        var query = database.InsuranceClaims.AsNoTracking().Include(item => item.Lines).AsQueryable();
        if (patientId is Guid patient) query = query.Where(item => item.PatientId == patient);
        var all = await query.Where(item => item.Status != ClaimStatus.Void).OrderByDescending(item => item.CreatedAt).Take(300)
            .ToListAsync(token);
        var coverages = await claims.CoveragesAsync(all, token);
        var ids = all.Select(item => item.PatientId).Distinct().ToArray();
        var names = await database.Patients.AsNoTracking().Where(item => ids.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, item => item.FirstName + " " + item.LastName, token);
        var rows = all.Select(claim => Response(claim, coverages[claim.CoverageId], names[claim.PatientId])).ToList();
        var summary = new ClaimSummary(
            rows.Count(item => item.Status == ClaimStatus.Draft),
            rows.Count(item => item.Status == ClaimStatus.Draft && !item.Issues.Any(issue => issue.Blocking)),
            rows.Count(item => item.Status == ClaimStatus.Sent),
            rows.Count(item => item.Status == ClaimStatus.NeedsReview),
            ClaimService.Money(all.Where(item => !item.Predetermination && item.Status is ClaimStatus.Draft or ClaimStatus.Sent or ClaimStatus.NeedsReview)
                .Sum(item => item.Lines.Sum(line => line.Estimate))));
        if (!string.IsNullOrEmpty(status)) rows = rows.Where(item => item.Status == status).ToList();
        return Results.Ok(new ClaimsPage(summary, rows, clearinghouse.Name));
    }

    internal static ClaimResponse Response(InsuranceClaim claim, Insurance.PatientCoverage coverage, string patient) =>
        new(claim.Id, claim.Number, claim.PatientId, patient, coverage.Plan.Carrier.Name, coverage.Plan.Name, coverage.MemberId,
            claim.Rank.ToString(), claim.Predetermination, claim.Status, claim.CreatedAt, claim.SentAt, claim.PayerReference,
            claim.AttachmentNote, ClaimService.Money(claim.Lines.Sum(line => line.Fee)),
            ClaimService.Money(claim.Lines.Sum(line => line.Estimate)),
            claim.Lines.Any(line => line.Paid is not null) ? ClaimService.Money(claim.Lines.Sum(line => line.Paid ?? 0)) : null,
            claim.Status == ClaimStatus.Draft ? ClaimService.Scrub(claim, coverage) : [],
            claim.Lines.OrderBy(line => line.ServiceDate).ThenBy(line => line.Code).Select(line => new ClaimLineResponse(line.Id, line.Code,
                line.Description, line.Tooth, line.Surfaces, line.ServiceDate, ClaimService.Money(line.Fee),
                ClaimService.Money(line.Estimate), line.Paid is decimal paid ? ClaimService.Money(paid) : null, line.PayerNote)).ToList());

    private static async Task<IResult> BuildAsync(ClaimService claims, CancellationToken token) =>
        Results.Ok(new { created = await claims.BuildAsync(null, token) });

    private static async Task<IResult> SendAsync(SendClaimsRequest request, ClaimService claims, CancellationToken token)
    {
        var (sent, skipped) = await claims.SendAsync(request.Ids, token);
        return Results.Ok(new { sent, skipped });
    }

    private static async Task<IResult> ReceiveAsync(HttpContext context, ClaimService claims, CancellationToken token)
    {
        var (posted, review) = await claims.ReceiveAsync(ApiProblem.ActorId(context), token);
        return Results.Ok(new { posted, review });
    }

    private static async Task<IResult> AttachAsync(Guid id, AttachmentRequest request, HttpContext context, PmsDbContext database,
        CancellationToken token)
    {
        if (!FieldValues.Optional(request.Note, 200)) return ApiProblem.Invalid(context, "Keep the attachment note under 200 characters.");
        var claim = await database.InsuranceClaims.SingleOrDefaultAsync(item => item.Id == id, token);
        if (claim is null) return Results.NotFound();
        if (claim.Status != ClaimStatus.Draft) return ApiProblem.Result(context, 409, "Only a draft claim can change.", "CLAIM_SENT");
        claim.AttachmentNote = FieldValues.TrimmedOrNull(request.Note);
        await database.SaveChangesAsync(token);
        return Results.NoContent();
    }

    /// <summary>Accepts what the payer paid on a claim in review: posts it, and the rest moves to the patient or the secondary plan.</summary>
    private static async Task<IResult> AcceptAsync(Guid id, HttpContext context, PmsDbContext database, ClaimService claims,
        TimeProvider clock, CancellationToken token)
    {
        var claim = await database.InsuranceClaims.Include(item => item.Lines).SingleOrDefaultAsync(item => item.Id == id, token);
        if (claim is null) return Results.NotFound();
        if (claim.Status != ClaimStatus.NeedsReview)
            return ApiProblem.Result(context, 409, "Only a claim in review can be accepted.", "INVALID_CLAIM_STATE");
        await claims.CloseAsync(claim, ApiProblem.ActorId(context), clock.GetUtcNow(), token);
        return Results.NoContent();
    }

    private static async Task<IResult> VoidAsync(Guid id, HttpContext context, PmsDbContext database, CancellationToken token)
    {
        var claim = await database.InsuranceClaims.SingleOrDefaultAsync(item => item.Id == id, token);
        if (claim is null) return Results.NotFound();
        if (claim.Status is not (ClaimStatus.Draft or ClaimStatus.Approved))
            return ApiProblem.Result(context, 409, "Only a draft or a predetermination can be voided.", "INVALID_CLAIM_STATE");
        claim.Status = ClaimStatus.Void;
        await database.SaveChangesAsync(token);
        // Lines of a voided claim no longer count as billed, so the charge can go on a new claim.
        await database.ClaimLines.Where(line => line.ClaimId == id).ExecuteDeleteAsync(token);
        return Results.NoContent();
    }

    private static async Task<IResult> PredetermineAsync(Guid id, PredeterminationRequest request, HttpContext context,
        ClaimService claims, CancellationToken token)
    {
        if (request.TreatmentItemIds is not { Count: > 0 and <= 20 })
            return ApiProblem.Invalid(context, "Choose up to 20 planned procedures.");
        var claim = await claims.PredeterminationAsync(id, request.TreatmentItemIds, token);
        return claim is null
            ? ApiProblem.Result(context, 409, "The patient needs active primary coverage and open treatment.", "NO_COVERAGE")
            : Results.Ok(new { claim.Id, claim.Number });
    }

    private static async Task<IResult> EligibilityAsync(PmsDbContext database, TimeProvider clock, CancellationToken token,
        bool exceptionsOnly = true)
    {
        var since = clock.GetUtcNow().AddDays(-3);
        var latest = await database.EligibilityChecks.AsNoTracking().Where(item => item.CheckedAt >= since)
            .GroupBy(item => item.CoverageId).Select(group => group.OrderByDescending(item => item.CheckedAt).First())
            .ToListAsync(token);
        if (exceptionsOnly) latest = latest.Where(item => !item.Active).ToList();
        var coverages = latest.Select(item => item.CoverageId).ToArray();
        var carriers = await database.PatientCoverages.AsNoTracking().Where(item => coverages.Contains(item.Id))
            .Select(item => new { item.Id, Carrier = item.Plan.Carrier.Name, item.PatientId, Name = "" })
            .ToDictionaryAsync(item => item.Id, token);
        var patients = latest.Select(item => item.PatientId).Distinct().ToArray();
        var names = await database.Patients.AsNoTracking().Where(item => patients.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, item => item.FirstName + " " + item.LastName, token);
        return Results.Ok(latest.OrderBy(item => item.ForDate).Select(item => new EligibilityRow(item.PatientId, names[item.PatientId],
            carriers[item.CoverageId].Carrier, item.ForDate, item.Active, item.Summary,
            item.MaximumLeft is decimal left ? ClaimService.Money(left) : null, item.CheckedAt)).ToList());
    }

    private static async Task<IResult> RunEligibilityAsync(ClaimService claims, CancellationToken token, int days = 2) =>
        Results.Ok(new { checkedCoverages = await claims.CheckEligibilityAsync(Math.Clamp(days, 1, 14), token) });
}
