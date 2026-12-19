using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Insurance;

/// <summary>An insurance company. The payer ID is the one a clearinghouse uses for electronic claims.</summary>
public sealed class InsuranceCarrier : VersionedRecord
{
    public Guid Id { get; init; }
    public required string Name { get; set; }
    public string? PayerId { get; set; }
    public string? Phone { get; set; }
    public bool Active { get; set; } = true;
}

/// <summary>
/// One employer or group plan from a carrier, with its coverage rules. Many patients share a plan; what each has used
/// this year lives on their own <see cref="PatientCoverage"/>.
/// </summary>
public sealed class InsurancePlan : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid CarrierId { get; set; }
    public InsuranceCarrier Carrier { get; init; } = null!;
    public required string Name { get; set; }
    public string? GroupNumber { get; set; }
    public decimal AnnualMaximum { get; set; }
    public decimal Deductible { get; set; }
    public int PreventivePercent { get; set; } = 100;
    public int BasicPercent { get; set; } = 80;
    public int MajorPercent { get; set; } = 50;
    /// <summary>The plan's contracted fees, used for its members unless the patient has a fee schedule of their own.</summary>
    public Guid? FeeScheduleId { get; set; }
    public List<FrequencyLimit> Limits { get; set; } = [];
    public bool Active { get; set; } = true;
}

/// <summary>A rule such as "two cleanings per 12 months". Codes are a comma-separated list of procedure codes.</summary>
public sealed class FrequencyLimit
{
    public required string Label { get; set; }
    public required string Codes { get; set; }
    public int Count { get; set; }
    public int Months { get; set; }

    public IReadOnlyList<string> CodeList() =>
        Codes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public enum CoverageRank
{
    Primary,
    Secondary
}

public enum SubscriberRelationship
{
    Self,
    Spouse,
    Child,
    Other
}

/// <summary>A patient's enrolment in a plan as primary or secondary, with what they have used this benefit year.</summary>
public sealed class PatientCoverage : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public Guid PlanId { get; set; }
    public InsurancePlan Plan { get; init; } = null!;
    public CoverageRank Rank { get; set; }
    public SubscriberRelationship Relationship { get; set; }
    public required string SubscriberName { get; set; }
    public DateOnly? SubscriberBirthDate { get; set; }
    public required string MemberId { get; set; }
    public DateOnly? EffectiveFrom { get; set; }
    public decimal UsedThisYear { get; set; }
    public decimal DeductibleMet { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
}

internal static class InsuranceMapping
{
    public static void MapInsurance(this ModelBuilder builder)
    {
        builder.Entity<InsuranceCarrier>(entity =>
        {
            entity.ToTable("insurance_carrier");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.Name).HasColumnName("name").HasMaxLength(100);
            entity.Property(item => item.PayerId).HasColumnName("payer_id").HasMaxLength(20);
            entity.Property(item => item.Phone).HasColumnName("phone").HasMaxLength(30);
            entity.Property(item => item.Active).HasColumnName("active");
            entity.HasIndex(item => item.Name).IsUnique().HasDatabaseName("ux_insurance_carrier_name");
            entity.MapVersion();
        });

        builder.Entity<InsurancePlan>(entity =>
        {
            entity.ToTable("insurance_plan", table =>
            {
                table.HasCheckConstraint("ck_insurance_plan_percent",
                    "preventive_percent BETWEEN 0 AND 100 AND basic_percent BETWEEN 0 AND 100 AND major_percent BETWEEN 0 AND 100");
                table.HasCheckConstraint("ck_insurance_plan_amounts", "annual_maximum >= 0 AND deductible >= 0");
            });
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.CarrierId).HasColumnName("carrier_id");
            entity.Property(item => item.Name).HasColumnName("name").HasMaxLength(100);
            entity.Property(item => item.GroupNumber).HasColumnName("group_number").HasMaxLength(40);
            entity.Property(item => item.AnnualMaximum).HasColumnName("annual_maximum").HasPrecision(10, 2);
            entity.Property(item => item.Deductible).HasColumnName("deductible").HasPrecision(10, 2);
            entity.Property(item => item.PreventivePercent).HasColumnName("preventive_percent");
            entity.Property(item => item.BasicPercent).HasColumnName("basic_percent");
            entity.Property(item => item.MajorPercent).HasColumnName("major_percent");
            entity.Property(item => item.FeeScheduleId).HasColumnName("fee_schedule_id");
            entity.Property(item => item.Active).HasColumnName("active");
            entity.OwnsMany(item => item.Limits, limits =>
            {
                limits.ToJson("frequency_limits");
                limits.Property(limit => limit.Label).HasJsonPropertyName("label");
                limits.Property(limit => limit.Codes).HasJsonPropertyName("codes");
                limits.Property(limit => limit.Count).HasJsonPropertyName("count");
                limits.Property(limit => limit.Months).HasJsonPropertyName("months");
            });
            entity.HasOne(item => item.Carrier).WithMany().HasForeignKey(item => item.CarrierId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<FeeSchedule>().WithMany().HasForeignKey(item => item.FeeScheduleId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(item => new { item.CarrierId, item.Name }).IsUnique().HasDatabaseName("ux_insurance_plan_name");
            entity.MapVersion();
        });

        builder.Entity<PatientCoverage>(entity =>
        {
            entity.ToTable("patient_coverage", table => table.HasCheckConstraint("ck_patient_coverage_amounts",
                "used_this_year >= 0 AND deductible_met >= 0"));
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.PlanId).HasColumnName("plan_id");
            entity.Property(item => item.Rank).HasColumnName("rank").HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.Relationship).HasColumnName("relationship").HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.SubscriberName).HasColumnName("subscriber_name").HasMaxLength(200);
            entity.Property(item => item.SubscriberBirthDate).HasColumnName("subscriber_birth_date");
            entity.Property(item => item.MemberId).HasColumnName("member_id").HasMaxLength(40);
            entity.Property(item => item.EffectiveFrom).HasColumnName("effective_from");
            entity.Property(item => item.UsedThisYear).HasColumnName("used_this_year").HasPrecision(10, 2);
            entity.Property(item => item.DeductibleMet).HasColumnName("deductible_met").HasPrecision(10, 2);
            entity.Property(item => item.EndedAt).HasColumnName("ended_at");
            entity.HasOne(item => item.Plan).WithMany().HasForeignKey(item => item.PlanId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
            // One current primary and one current secondary per patient; ended coverage stays for the record.
            entity.HasIndex(item => new { item.PatientId, item.Rank }).IsUnique().HasFilter("ended_at IS NULL")
                .HasDatabaseName("ux_patient_coverage_current_rank");
            entity.MapVersion();
        });
    }
}
