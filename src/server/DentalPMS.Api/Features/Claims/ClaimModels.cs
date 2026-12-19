using DentalPMS.Api.Features.Insurance;
using DentalPMS.Api.Features.Patients;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Claims;

public static class ClaimStatus
{
    public const string Draft = "Draft";
    public const string Sent = "Sent";
    public const string NeedsReview = "Needs review";
    public const string Paid = "Paid";
    public const string Approved = "Approved";
    public const string Closed = "Closed";
    public const string Void = "Void";
}

/// <summary>A claim or predetermination to one coverage, built from completed (or planned) procedures.</summary>
public sealed class InsuranceClaim
{
    public Guid Id { get; init; }
    public required string Number { get; init; }
    public Guid PatientId { get; init; }
    public Guid CoverageId { get; init; }
    public CoverageRank Rank { get; init; }
    public bool Predetermination { get; init; }
    public Guid? PrimaryClaimId { get; init; }
    public string Status { get; set; } = ClaimStatus.Draft;
    public string? AttachmentNote { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? SentAt { get; set; }
    public Guid? BatchId { get; set; }
    public string? PayerReference { get; set; }
    public DateTimeOffset? RespondedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public Guid? ClosedById { get; set; }
    public List<ClaimLine> Lines { get; init; } = [];
}

public sealed class ClaimLine
{
    public Guid Id { get; init; }
    public Guid ClaimId { get; init; }
    /// <summary>The procedure charge this line bills, or null for a predetermination of planned treatment.</summary>
    public Guid? ChargeId { get; init; }
    public Guid? TreatmentItemId { get; init; }
    public required string Code { get; init; }
    public required string Description { get; init; }
    public int? Tooth { get; init; }
    public string Surfaces { get; init; } = "";
    public DateOnly? ServiceDate { get; init; }
    public decimal Fee { get; init; }
    public decimal Estimate { get; set; }
    public decimal? Paid { get; set; }
    public string? PayerNote { get; set; }
}

/// <summary>
/// What insurance actually settled on a charge once its claims closed: paid amounts plus the estimates of claims
/// still open. The posted charge never changes; balances read this instead of the charge's estimate when it exists,
/// so any shortfall becomes the patient's to pay.
/// </summary>
public sealed class ChargeSettlement
{
    public Guid ChargeId { get; init; }
    public decimal Amount { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>One eligibility answer for one coverage, kept so exceptions can be shown before the visit.</summary>
public sealed class EligibilityCheck
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public Guid CoverageId { get; init; }
    public DateTimeOffset CheckedAt { get; init; }
    public DateOnly ForDate { get; init; }
    public bool Active { get; init; }
    public required string Summary { get; init; }
    public decimal? MaximumLeft { get; init; }
    public decimal? DeductibleLeft { get; init; }
}

internal static class ClaimMapping
{
    public static void MapClaims(this ModelBuilder builder)
    {
        builder.Entity<InsuranceClaim>(entity =>
        {
            entity.ToTable("insurance_claim");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.Number).HasColumnName("number").HasMaxLength(24);
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.CoverageId).HasColumnName("coverage_id");
            entity.Property(item => item.Rank).HasColumnName("rank").HasConversion<string>().HasMaxLength(12);
            entity.Property(item => item.Predetermination).HasColumnName("predetermination");
            entity.Property(item => item.PrimaryClaimId).HasColumnName("primary_claim_id");
            entity.Property(item => item.Status).HasColumnName("status").HasMaxLength(20);
            entity.Property(item => item.AttachmentNote).HasColumnName("attachment_note").HasMaxLength(200);
            entity.Property(item => item.CreatedAt).HasColumnName("created_at");
            entity.Property(item => item.SentAt).HasColumnName("sent_at");
            entity.Property(item => item.BatchId).HasColumnName("batch_id");
            entity.Property(item => item.PayerReference).HasColumnName("payer_reference").HasMaxLength(40);
            entity.Property(item => item.RespondedAt).HasColumnName("responded_at");
            entity.Property(item => item.ClosedAt).HasColumnName("closed_at");
            entity.Property(item => item.ClosedById).HasColumnName("closed_by_id");
            entity.HasIndex(item => item.Number).IsUnique();
            entity.HasIndex(item => new { item.Status, item.CreatedAt });
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<PatientCoverage>().WithMany().HasForeignKey(item => item.CoverageId).OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(item => item.Lines).WithOne().HasForeignKey(item => item.ClaimId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<ClaimLine>(entity =>
        {
            entity.ToTable("claim_line");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.ClaimId).HasColumnName("claim_id");
            entity.Property(item => item.ChargeId).HasColumnName("charge_id");
            entity.Property(item => item.TreatmentItemId).HasColumnName("treatment_item_id");
            entity.Property(item => item.Code).HasColumnName("code").HasMaxLength(10);
            entity.Property(item => item.Description).HasColumnName("description").HasMaxLength(200);
            entity.Property(item => item.Tooth).HasColumnName("tooth");
            entity.Property(item => item.Surfaces).HasColumnName("surfaces").HasMaxLength(20);
            entity.Property(item => item.ServiceDate).HasColumnName("service_date");
            entity.Property(item => item.Fee).HasColumnName("fee").HasPrecision(12, 2);
            entity.Property(item => item.Estimate).HasColumnName("estimate").HasPrecision(12, 2);
            entity.Property(item => item.Paid).HasColumnName("paid").HasPrecision(12, 2);
            entity.Property(item => item.PayerNote).HasColumnName("payer_note").HasMaxLength(200);
            entity.HasIndex(item => item.ChargeId);
        });
        builder.Entity<ChargeSettlement>(entity =>
        {
            entity.ToTable("charge_settlement");
            entity.HasKey(item => item.ChargeId);
            entity.Property(item => item.ChargeId).HasColumnName("charge_id");
            entity.Property(item => item.Amount).HasColumnName("amount").HasPrecision(12, 2);
            entity.Property(item => item.UpdatedAt).HasColumnName("updated_at");
            entity.HasOne<Billing.LedgerTransaction>().WithOne().HasForeignKey<ChargeSettlement>(item => item.ChargeId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<EligibilityCheck>(entity =>
        {
            entity.ToTable("eligibility_check");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.CoverageId).HasColumnName("coverage_id");
            entity.Property(item => item.CheckedAt).HasColumnName("checked_at");
            entity.Property(item => item.ForDate).HasColumnName("for_date");
            entity.Property(item => item.Active).HasColumnName("active");
            entity.Property(item => item.Summary).HasColumnName("summary").HasMaxLength(200);
            entity.Property(item => item.MaximumLeft).HasColumnName("maximum_left").HasPrecision(12, 2);
            entity.Property(item => item.DeductibleLeft).HasColumnName("deductible_left").HasPrecision(12, 2);
            entity.HasIndex(item => new { item.PatientId, item.CheckedAt });
            entity.HasOne<PatientCoverage>().WithMany().HasForeignKey(item => item.CoverageId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>
/// The clearinghouse: eligibility questions out, claims out, remittances back. Only a simulated one exists, with
/// fixed, documented rules so the demo shows every path.
/// </summary>
public interface IClearinghouse
{
    string Name { get; }
    (bool Active, string Summary) Eligibility(PatientCoverage coverage, DateOnly date);
    /// <summary>What the payer pays on each line, and why when it is less than the estimate.</summary>
    (decimal Paid, string? Note) Adjudicate(InsuranceClaim claim, ClaimLine line);
}

internal sealed class SimulatedClearinghouse : IClearinghouse
{
    public string Name => "Simulated clearinghouse (nothing is sent)";

    public (bool Active, string Summary) Eligibility(PatientCoverage coverage, DateOnly date)
    {
        if (coverage.EndedAt is not null) return (false, "Coverage ended");
        if (coverage.EffectiveFrom is DateOnly from && from > date) return (false, $"Coverage starts {from:MMM d, yyyy}");
        // Simulation rule: a member ID ending in 0 is not found by the payer, so the demo has an exception to show.
        if (coverage.MemberId.EndsWith('0')) return (false, "Member not found. Check the member ID with the patient.");
        return (true, "Active");
    }

    public (decimal Paid, string? Note) Adjudicate(InsuranceClaim claim, ClaimLine line)
    {
        if (claim.Predetermination) return (line.Estimate, "Approved as estimated");
        // Simulation rules: crowns need an X-ray attached, and lines of $1,000 or more are paid at 90% of estimate.
        if (line.Code.StartsWith("D27", StringComparison.Ordinal) && string.IsNullOrWhiteSpace(claim.AttachmentNote))
            return (0, "Denied: pre-operative X-ray required");
        if (line.Fee >= 1000) return (Math.Round(line.Estimate * 0.9m, 2), "Paid at 90%: allowed amount lower than estimated");
        return (line.Estimate, null);
    }
}
