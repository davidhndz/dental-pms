using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Treatments;

internal static class TreatmentMapping
{
    public static void MapTreatmentPlans(this ModelBuilder builder)
    {
        builder.Entity<TreatmentPlan>(entity =>
        {
            entity.ToTable("treatment_plan");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.ProviderId).HasColumnName("provider_id");
            entity.Property(item => item.Name).HasColumnName("name").HasMaxLength(100);
            entity.MapVersion();
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Provider>().WithMany().HasForeignKey(item => item.ProviderId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<TreatmentItem>(entity =>
        {
            entity.ToTable("treatment_item", table =>
            {
                table.HasCheckConstraint("ck_treatment_tooth", ToothNotation.ColumnCheck);
                table.HasCheckConstraint("ck_treatment_status", "status IN ('Proposed','Accepted','Scheduled','Completed','Declined','Cancelled')");
                table.HasCheckConstraint("ck_treatment_quote", "quoted_fee >= 0 AND duration_minutes > 0");
            });
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PlanId).HasColumnName("plan_id");
            entity.Property(item => item.CatalogId).HasColumnName("catalog_id");
            entity.Property(item => item.ProcedureName).HasColumnName("procedure_name").HasMaxLength(200);
            entity.Property(item => item.ProcedureCode).HasColumnName("procedure_code").HasMaxLength(20);
            entity.Property(item => item.ToothNumber).HasColumnName("tooth_number");
            entity.PrimitiveCollection(item => item.Surfaces).HasColumnName("surfaces").ElementType().HasConversion<string>();
            entity.Property(item => item.FindingId).HasColumnName("finding_id");
            entity.Property(item => item.QuotedFee).HasColumnName("quoted_fee").HasPrecision(12, 2);
            entity.Property(item => item.DurationMinutes).HasColumnName("duration_minutes");
            entity.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
            entity.MapVersion();
            entity.HasIndex(item => item.Status);
            entity.HasOne(item => item.Plan).WithMany().HasForeignKey(item => item.PlanId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ProcedureCatalogItem>().WithMany().HasForeignKey(item => item.CatalogId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ToothFinding>().WithMany().HasForeignKey(item => item.FindingId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<TreatmentDecision>(entity =>
        {
            entity.ToTable("treatment_decision");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.TreatmentItemId).HasColumnName("treatment_item_id");
            entity.Property(item => item.Decision).HasColumnName("decision").HasConversion<string>().HasMaxLength(16);
            entity.Property(item => item.RecordedById).HasColumnName("recorded_by_id");
            entity.Property(item => item.RecordedAt).HasColumnName("recorded_at");
            entity.Property(item => item.QuotedFee).HasColumnName("quoted_fee_at_decision").HasPrecision(12, 2);
            entity.HasOne<TreatmentItem>().WithMany().HasForeignKey(item => item.TreatmentItemId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.RecordedById).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<AppointmentTreatment>(entity =>
        {
            entity.ToTable("appointment_treatment");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.AppointmentId).HasColumnName("appointment_id");
            entity.Property(item => item.TreatmentItemId).HasColumnName("treatment_item_id");
            entity.Property(item => item.AssignedAt).HasColumnName("assigned_at");
            entity.Property(item => item.AssignedById).HasColumnName("assigned_by_id");
            entity.Property(item => item.ReleasedAt).HasColumnName("released_at");
            entity.Property(item => item.ReleasedById).HasColumnName("released_by_id");
            entity.HasIndex(item => item.TreatmentItemId).IsUnique().HasFilter("released_at IS NULL")
                .HasDatabaseName("ux_active_appointment_treatment");
            entity.HasOne<Appointment>().WithMany().HasForeignKey(item => item.AppointmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.Item).WithMany().HasForeignKey(item => item.TreatmentItemId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.AssignedById).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.ReleasedById).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
